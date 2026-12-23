// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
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
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

public class DeleteSingleJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<DeleteSingleJob>();
    private readonly IBackupMutationRepository backupMutationRepository;

    public DeleteSingleJob(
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
    /// Starts the single file deletion from the backup device.
    /// When <paramref name="versionIds"/> is null or empty, the file is removed from all backups.
    /// Otherwise only the specified backup versions are unlinked (storage is deleted only when no
    /// remaining version still references the content).
    /// </summary>
    /// <param name="fileFilter">The exact file name, or empty to delete a folder.</param>
    /// <param name="pathFilter">The literal database path of the file parent or selected folder.</param>
    /// <param name="versionIds">Optional version IDs to scope the delete; null/empty means all versions.</param>
    /// <exception cref="DeviceNotReadyException"></exception>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
    public async Task DeleteSingleAsync(
        string fileFilter,
        string pathFilter,
        IReadOnlyList<int> versionIds = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ApplyJobCulture();

        var scopedVersions = versionIds is { Count: > 0 } ? versionIds : null;
        LogDeleteStart(scopedVersions);

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_DELETE_SINGLE_PREPARE);
        ReportProgress(0, 0);

        if (!await storage.CheckMedium())
        {
            _logger.Error("Backup storage is not ready. Delete will be cancelled.");

            ReportState(JobState.ERROR);
            throw new DeviceNotReadyException();
        }

        cancellationToken.ThrowIfCancellationRequested();

        bool canceledBeforeMetadataCleanup;
        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            storage.Open();

            await RemoveLeftoverFilesAsync(dbClient, backupMutationRepository, cancellationToken);

            var fileIds = await versionQueryRepository.GetFileIdsForDeleteSingleAsync(dbClient, fileFilter, pathFilter);
            cancellationToken.ThrowIfCancellationRequested();
            var storedFiles = await GetStoredFilesAsync(dbClient, fileIds, scopedVersions);
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Information("{NumFiles} files determined for deletion.", storedFiles.Count);
            ReportProgress(storedFiles.Count, 0);

            // Saved before the first file is gone. After a crash, no new backup reuses a deleted file.
            var usableFileVersionIds = storedFiles.Where(file => file.Usable).Select(file => file.FileVersionId).ToList();
            await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, usableFileVersionIds, usable: false);

            var (deletedFileVersionIds, failedFileVersionIds) = DeleteStoredFiles(storedFiles, cancellationToken);
            // Once finalization starts, complete it and report the committed outcome.
            canceledBeforeMetadataCleanup = cancellationToken.IsCancellationRequested;
            dbClient.BeginTransaction();
            // These payloads had no links outside the delete scope.
            await backupMutationRepository.DeleteFileVersionsAsync(dbClient, deletedFileVersionIds);
            if (canceledBeforeMetadataCleanup)
            {
                await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, usableFileVersionIds, usable: true);
            }
            else
            {
                await backupMutationRepository.MarkAsLeftoverAsync(dbClient, failedFileVersionIds);
                await backupMutationRepository.DeleteSingleFileMetadataAsync(dbClient, fileFilter, pathFilter, scopedVersions);
            }

            dbClient.CommitTransaction();
        }

        if (FileErrorList.Count > 0)
        {
            _logger.Error("{NumFiles} could not be deleted to device.", FileErrorList.Count);
        }

        await UpdateFreeDiskSpaceAsync();

        BumpStorageVersion();

        DbClientFactory.ClosePool();
        UpdateDatabaseOnStorage();
        if (FileErrorList.Count > 0)
        {
            ReportExceptions(FileErrorList);
        }

        if (canceledBeforeMetadataCleanup)
        {
            ReportState(JobState.CANCELED);
            return;
        }

        _logger.Information("Deletion of single files successfully.");
        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);
    }

    private static void LogDeleteStart(IReadOnlyList<int> scopedVersions)
    {
        if (scopedVersions == null)
        {
            _logger.Information("Begin delete single file from all versions.");
            return;
        }

        _logger.Information("Begin delete single file from {NumVersions} versions.", scopedVersions.Count);
    }

    private async Task<List<StoredFile>> GetStoredFilesAsync(
        DbClient dbClient,
        IReadOnlyList<int> fileIds,
        IReadOnlyList<int> scopedVersions)
    {
        var storedFiles = new List<StoredFile>();
        foreach (var fileId in fileIds)
        {
            using var reader = scopedVersions == null
                ? await versionQueryRepository.GetFileVersionsForDeleteSingleAsync(dbClient, fileId)
                : await versionQueryRepository.GetFileVersionsExclusiveToVersionsForDeleteSingleAsync(dbClient, fileId, scopedVersions);

            while (await reader.ReadAsync())
            {
                storedFiles.Add(new StoredFile(
                    reader.GetInt64(reader.GetOrdinal("fileversionid")),
                    reader.GetInt32("fileStatus") == 1,
                    reader.GetString("fileName"),
                    reader.GetString("filePath"),
                    reader.GetString("longfilename"),
                    reader.GetString("versionDate"),
                    reader.GetInt32("fileType").ToString()));
            }

            await reader.CloseAsync();
        }

        return storedFiles;
    }

    /// <summary>
    /// Returns the file versions that were deleted and those that could not be deleted. Returns normally
    /// on cancellation, so the caller can commit the completed deletions.
    /// </summary>
    private (List<long> Deleted, List<long> Failed) DeleteStoredFiles(List<StoredFile> storedFiles, CancellationToken cancellationToken)
    {
        var deletedFileVersionIds = new List<long>();
        var failedFileVersionIds = new List<long>();
        for (var i = 0; i < storedFiles.Count && !cancellationToken.IsCancellationRequested; i++)
        {
            var file = storedFiles[i];
            ReportFileProgress(file.FilePath + file.FileName);
            ReportProgress(storedFiles.Count, i);
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                DeleteFileFromDevice(file.FileName, file.FilePath, file.LongFileName, file.VersionDate, file.FileType);
                deletedFileVersionIds.Add(file.FileVersionId);
            }
            catch (FileNotProcessedException ex)
            {
                var fileExceptionEntry = AddFileErrorToList(new FileTableRow() { FileName = file.FileName, FilePath = file.FilePath }, ex);

                _logger.Error(ex.InnerException, "File {FileName} could not be deleted. {Exception}", file.FileName, fileExceptionEntry);
                failedFileVersionIds.Add(file.FileVersionId);
            }
        }

        return (deletedFileVersionIds, failedFileVersionIds);
    }

    private sealed record StoredFile(
        long FileVersionId,
        bool Usable,
        string FileName,
        string FilePath,
        string LongFileName,
        string VersionDate,
        string FileType);
}
