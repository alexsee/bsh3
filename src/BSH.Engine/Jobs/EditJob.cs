// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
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
using Brightbits.BSH.Engine.Storage;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

public class EditJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<EditJob>();
    private readonly IBackupMutationRepository backupMutationRepository;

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

    /// <summary>
    /// Starts the decryption task for all files of all backups that are encrypted.
    /// Cancellation keeps the files that are already decrypted and leaves the others encrypted.
    /// Both stay restorable, and running the job again continues with the remaining files.
    /// </summary>
    /// <exception cref="DeviceNotReadyException"></exception>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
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

        // Every file is committed on its own. The payload on the medium cannot be rolled back,
        // so the metadata of finished files must survive cancellation and later failures.
        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            storage.Open();

            var editableFiles = await GetEditableFilesAsync(dbClient);
            ReportProgress(editableFiles.Count, 0);

            for (var i = 0; i < editableFiles.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    canceled = true;
                    break;
                }

                var file = editableFiles[i];
                var remoteFilePath = file.GetRemoteFilePath();

                ReportFileProgress(remoteFilePath);
                ReportProgress(editableFiles.Count, i);

                try
                {
                    await EditFileFromDeviceAsync(dbClient, remoteFilePath, file.FileType, file.FileVersionId);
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

        // Only clear global encryption metadata after every encrypted file was updated successfully.
        if (!canceled && FileErrorList.Count == 0)
        {
            configurationManager.Encrypt = 0;
            configurationManager.EncryptPassMD5 = "";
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
            editableFiles.Add(new EditableFile(
                reader.GetString("fileName"),
                reader.GetString("filePath"),
                reader.GetString("versionDate"),
                reader.GetString("longfilename"),
                reader.GetInt32("fileType"),
                Convert.ToInt64(reader["fileversionid"])));
        }

        await reader.CloseAsync();
        return editableFiles;
    }

    /// <summary>
    /// Decrypts a single file on the backup device. The encrypted file is deleted only after the
    /// new file type is stored, so the metadata always points to a complete file.
    /// </summary>
    private async Task EditFileFromDeviceAsync(DbClient dbClient, string remoteFile, int fileType, long fileVersionId)
    {
        var decryptedFileType = fileType.ToFileTypeKind() switch
        {
            FileTypeKind.StoredEncrypted => FileTypeKind.StoredCopy,
            FileTypeKind.Encrypted => FileTypeKind.RegularCopy,
            _ => (FileTypeKind?)null
        };

        if (decryptedFileType == null)
        {
            return;
        }

        if (!storage.DecryptOnStorage(remoteFile, Password))
        {
            throw new IOException($"Storage failed to decrypt '{remoteFile}'.");
        }

        await backupMutationRepository.UpdateFileVersionTypeAsync(dbClient, fileVersionId, (int)decryptedFileType.Value);

        try
        {
            storage.DeleteFileFromStorageEncrypted(remoteFile);
        }
        catch (Exception ex)
        {
            // The decrypted file is already in use, so a leftover copy only takes up space.
            _logger.Warning(ex, "Encrypted copy of {FileName} could not be deleted.", remoteFile);
        }
    }

    private sealed record EditableFile(
        string FileName,
        string FilePath,
        string VersionDate,
        string LongFileName,
        int FileType,
        long FileVersionId)
    {
        public string GetRemoteFilePath()
        {
            return StoragePath.BuildRemoteFilePath(VersionDate, FilePath, FileName, LongFileName);
        }
    }
}
