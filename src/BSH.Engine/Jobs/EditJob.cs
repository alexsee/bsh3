// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Properties;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Storage;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

public class EditJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<EditJob>();

    // A wrong password can still produce valid padding by chance, but only about once in 4 billion
    // files with at least this many padding bytes.
    private const int MinimumProvingPadding = 4;
    private const int EncryptionBlockSize = 16;
    private const string EncryptedExtension = ".enc";
    private const string CompressedExtension = ".zip";

    private readonly IBackupMutationRepository backupMutationRepository;

    private readonly HashSet<string> foldersWithProvenPassword = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> foldersWithFailedDecryption = new(StringComparer.OrdinalIgnoreCase);

    private HashSet<string> requiredPaths = [];

    public string Password
    {
        get; set;
    }

    public EditJob(
        IStorageProvider storage,
        IDbClientFactory dbClientFactory,
        IQueryManager queryManager,
        IConfigurationManager configurationManager,
        IVersionQueryRepository versionQueryRepository,
        IBackupMutationRepository backupMutationRepository) : base(storage, dbClientFactory, queryManager, configurationManager, versionQueryRepository)
    {
        ArgumentNullException.ThrowIfNull(backupMutationRepository);
        this.backupMutationRepository = backupMutationRepository;
    }

    public async Task EditAsync(CancellationToken cancellationToken = default)
    {
        ApplyJobCulture();

        _logger.Information("Begin edit backup.");

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_EDIT_PREPARE);
        ReportProgress(0, 0);

        if (!await storage.CheckMedium())
        {
            _logger.Error("Backup storage is not ready. Edit will be cancelled.");

            ReportState(JobState.ERROR);
            throw new DeviceNotReadyException();
        }

        var canceled = false;

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            dbClient.KeepConnectionOpen();

            storage.Open();

            var editableFiles = await GetEditableFilesAsync(dbClient);
            requiredPaths = await GetRequiredPathsAsync(dbClient, editableFiles);
            var fileCount = editableFiles.Count;
            ReportProgress(fileCount, 0);

            for (var i = 0; i < editableFiles.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    canceled = true;
                    break;
                }

                var isLastAttempt = i >= fileCount;
                var file = editableFiles[i];
                var remoteFilePath = file.GetRemoteFilePath();

                ReportFileProgress(remoteFilePath);
                ReportProgress(fileCount, Math.Min(i, fileCount - 1));

                try
                {
                    if (!await EditFileFromDeviceAsync(dbClient, file, isLastAttempt))
                    {
                        editableFiles.Add(file);
                    }
                }
                catch (Exception ex)
                {
                    var fileExceptionEntry = AddFileErrorToList(new FileTableRow()
                    {
                        FilePath = file.FilePath,
                        FileName = file.FileName
                    }, ex);

                    _logger.Error(ex, "File {FileName} could not be edited. {Exception}", remoteFilePath, fileExceptionEntry);
                }
            }
        }

        if (canceled)
        {
            _logger.Information("Edit job cancelled. The remaining files stay encrypted.");
            ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_TEXT);
        }

        if (!canceled && FileErrorList.Count == 0)
        {
            BackupPassword.DisableEncryption(configurationManager);
        }

        DbClientFactory.ClosePool();

        UpdateDatabaseOnStorage();

        ReportExceptions(FileErrorList);

        if (canceled)
        {
            ReportState(JobState.CANCELED);
            return;
        }

        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);
        ReportStatus(Resources.STATUS_EDIT_FINISHED_SHORT, Resources.STATUS_EDIT_FINISHED_TEXT);

        _logger.Information("Edit job finished.");
    }

    private async Task<List<EditableFile>> GetEditableFilesAsync(DbClient dbClient)
    {
        var editableFiles = new List<EditableFile>();

        using var reader = await versionQueryRepository.GetEditableFilesAsync(dbClient);
        while (await reader.ReadAsync())
        {
            var file = new EditableFile(
                reader.GetString("fileName"),
                reader.GetString("filePath"),
                reader.GetString("fileFolder"),
                reader.GetString("longfilename"),
                reader.GetInt32("fileType"),
                Convert.ToInt64(reader["fileversionid"]),
                reader["fileSize"] is DBNull ? null : Convert.ToInt64(reader["fileSize"]));

            if (reader.GetInt32("fileStatus") == 0 && IsMissingOnMedium(file))
            {
                _logger.Warning("File {FileName} no longer exists on the backup medium and is skipped.", file.GetRemoteFilePath());
                continue;
            }

            editableFiles.Add(file);
        }

        await reader.CloseAsync();

        // "x" is stored as "x.enc", where the decrypted "x.enc" belongs. "x" must be finished first.
        return editableFiles.OrderBy(file => CountEncryptedExtensions(file.GetRemoteFilePath())).ToList();
    }

    private bool IsMissingOnMedium(EditableFile file)
    {
        var remoteFile = file.GetRemoteFilePath();
        try
        {
            return !storage.FileExists(remoteFile + EncryptedExtension) && !storage.FileExists(remoteFile);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not check whether {FileName} exists on the backup medium.", remoteFile);
            return false;
        }
    }

    private static int CountEncryptedExtensions(string path)
    {
        var count = 0;
        while (path.EndsWith(EncryptedExtension, StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^EncryptedExtension.Length];
            count++;
        }

        return count;
    }

    private async Task<HashSet<string>> GetRequiredPathsAsync(DbClient dbClient, List<EditableFile> editableFiles)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = editableFiles
            .Select(file => file.GetRemoteFilePath())
            .Where(path => path.EndsWith(EncryptedExtension, StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(CompressedExtension, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (targets.Count == 0)
        {
            return result;
        }

        result.UnionWith(editableFiles
            .Select(file => file.GetRemoteFilePath() + EncryptedExtension)
            .Where(targets.Contains));

        using var reader = await versionQueryRepository.GetCompressedFilesOfEncryptedVersionsAsync(dbClient);
        while (await reader.ReadAsync())
        {
            var path = StoragePath.BuildRemoteFilePath(reader) + CompressedExtension;
            if (targets.Contains(path))
            {
                result.Add(path);
            }
        }

        await reader.CloseAsync();
        return result;
    }

    private async Task<bool> EditFileFromDeviceAsync(DbClient dbClient, EditableFile file, bool isLastAttempt)
    {
        var remoteFile = file.GetRemoteFilePath();
        var kind = file.FileType.ToFileTypeKind();
        var decryptedFileType = kind switch
        {
            FileTypeKind.StoredEncrypted or FileTypeKind.StoredAuthenticated => FileTypeKind.StoredCopy,
            FileTypeKind.Encrypted or FileTypeKind.Authenticated => FileTypeKind.RegularCopy,
            _ => throw new InvalidOperationException($"File type {file.FileType} is not encrypted.")
        };

        if (requiredPaths.Contains(remoteFile))
        {
            return isLastAttempt
                ? throw new IOException(Resources.ERROR_DECRYPT_TARGET_IN_USE)
                : false;
        }

        var format = kind.GetEncryptionFormat().Value;
        SizeCheck? check = null;
        var isDecrypted = storage.DecryptOnStorage(remoteFile, Password, format, size =>
        {
            check = CheckSize(file, format, size);
            return check == SizeCheck.Confirmed || (check == SizeCheck.Unconfirmed && isLastAttempt);
        });

        if (!isDecrypted)
        {
            if (!isLastAttempt && check is (SizeCheck.Unconfirmed or SizeCheck.Doubtful))
            {
                return false;
            }

            throw CreateDecryptionError(file, format, check);
        }

        await backupMutationRepository.UpdateFileVersionTypeAsync(dbClient, file.FileVersionId, (int)decryptedFileType);

        if (check == SizeCheck.Unconfirmed)
        {
            _logger.Warning("The size of {FileName} differs from the recorded size. Its encrypted copy is kept.", remoteFile);
            return true;
        }

        try
        {
            storage.DeleteFileFromStorageEncrypted(remoteFile);
            requiredPaths.Remove(remoteFile + EncryptedExtension);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Encrypted copy of {FileName} could not be deleted.", remoteFile);
        }

        return true;
    }

    private IOException CreateDecryptionError(EditableFile file, EncryptionFormat format, SizeCheck? check)
    {
        if (check is SizeCheck.Doubtful or SizeCheck.Rejected)
        {
            return new IOException(Resources.ERROR_DECRYPTED_SIZE_MISMATCH);
        }

        if (check == null && format == EncryptionFormat.Legacy)
        {
            foldersWithFailedDecryption.Add(file.Folder);
        }

        return new IOException($"Storage failed to decrypt '{file.GetRemoteFilePath()}'.");
    }

    /// <summary>
    /// Checks whether a decrypted file is complete. The recorded size alone is not enough, because a source
    /// file can change its size between the file listing and the copy. The encrypted file tells the size of
    /// its content up to the padding, and longer padding also proves the password. An encrypted file in
    /// the current format needs none of this, because it is only decrypted if it is complete and the password
    /// is correct.
    /// </summary>
    private SizeCheck CheckSize(EditableFile file, EncryptionFormat format, DecryptedFileSize size)
    {
        if (size.EncryptedSize is not { } encryptedSize)
        {
            return file.FileSize is null || size.Size >= file.FileSize ? SizeCheck.Confirmed : SizeCheck.Rejected;
        }

        if (format == EncryptionFormat.Authenticated)
        {
            return SizeCheck.Confirmed;
        }

        var padding = encryptedSize - size.Size;
        if (padding is < 1 or > EncryptionBlockSize)
        {
            return SizeCheck.Rejected;
        }

        if (padding >= MinimumProvingPadding)
        {
            foldersWithProvenPassword.Add(file.Folder);
        }

        if (foldersWithProvenPassword.Contains(file.Folder))
        {
            return SizeCheck.Confirmed;
        }

        if (foldersWithFailedDecryption.Contains(file.Folder))
        {
            return SizeCheck.Doubtful;
        }

        return size.Size == file.FileSize ? SizeCheck.Confirmed : SizeCheck.Unconfirmed;
    }

    private enum SizeCheck
    {
        Confirmed,

        Unconfirmed,

        Doubtful,

        Rejected
    }

    private sealed record EditableFile(
        string FileName,
        string FilePath,
        string Folder,
        string LongFileName,
        int FileType,
        long FileVersionId,
        long? FileSize)
    {
        public string GetRemoteFilePath()
        {
            return StoragePath.BuildRemoteFilePath(Folder, FilePath, FileName, LongFileName);
        }
    }
}
