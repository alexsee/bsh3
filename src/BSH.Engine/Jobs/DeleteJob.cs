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

/// <summary>
/// Deletes an entire backup version from storage and the database.
/// </summary>
public class DeleteJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<DeleteJob>();
    private readonly IBackupMutationRepository backupMutationRepository;

    // Version IDs start at 1.
    private const int NoVersion = 0;

    /// <summary>
    /// The backup to delete. If it is null, only files of unfinished backups are removed, provided that
    /// no finished backup exists.
    /// </summary>
    public string Version
    {
        get; set;
    }

    public DeleteJob(IStorageProvider storage,
        IDbClientFactory dbClientFactory,
        IQueryManager queryManager,
        IConfigurationManager configurationManager,
        IVersionQueryRepository versionQueryRepository,
        IBackupMutationRepository backupMutationRepository,
        bool silent = false) : base(storage, dbClientFactory, queryManager, configurationManager, versionQueryRepository, silent)
    {
        ArgumentNullException.ThrowIfNull(backupMutationRepository);
        this.backupMutationRepository = backupMutationRepository;
    }

    /// <summary>
    /// Starts the delete task and removes files from the backup device that
    /// are only needed to restore the specific backup.
    /// </summary>
    /// <exception cref="DeviceNotReadyException"></exception>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
    public async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ApplyJobCulture();

        _logger.Information("Begin delete backup.");

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_DELETE_PREPARE);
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

            KeepSystemAwake();

            var version = Version == null ? NoVersion
                : int.TryParse(Version, out var parsedVersion) ? parsedVersion
                : throw new ArgumentException("Invalid version ID.");

            using var files = versionQueryRepository.GetFilesToDeleteForVersion(dbClient, version);
            cancellationToken.ThrowIfCancellationRequested();

            _logger.Information("{NumFiles} files determined for deletion.", files.Tables[0].Rows.Count);

            ReportProgress(files.Tables[0].Rows.Count, 0);
            ReportStatus(Resources.STATUS_DELETE_REMOVE_SHORT, Resources.STATUS_DELETE_REMOVE_TEXT);

            var usableFileVersionIds = files.Tables[0].Rows.Cast<DataRow>()
                .Where(file => Convert.ToInt32(file["fileStatus"]) == 1)
                .Select(file => Convert.ToInt64(file["fileversionid"]))
                .ToList();

            // Saved before the first file is gone. After a crash, no new backup reuses a deleted file.
            await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, usableFileVersionIds, usable: false);

            var deletedFileVersionIds = new List<long>();
            var failedFileVersionIds = new List<long>();

            for (var i = 0; i < files.Tables[0].Rows.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var file = files.Tables[0].Rows[i];
                var fileVersionId = Convert.ToInt64(file["fileversionid"]);

                ReportProgress(files.Tables[0].Rows.Count, i);
                ReportFileProgress(file["fileName"]?.ToString());
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    DeleteFileFromDevice(
                        file["fileName"].ToString(),
                        file["filePath"].ToString(),
                        file["longfilename"].ToString(),
                        file["versionDate"].ToString(),
                        file["fileType"].ToString());
                }
                catch (Exception ex)
                {
                    AddDeletionErrorToList(file["fileName"].ToString(), file["filePath"].ToString(), ex);
                    failedFileVersionIds.Add(fileVersionId);
                    continue;
                }

                deletedFileVersionIds.Add(fileVersionId);
            }

            // Once finalization starts, complete it and report the committed outcome.
            canceledBeforeMetadataCleanup = cancellationToken.IsCancellationRequested;
            dbClient.BeginTransaction();
            await backupMutationRepository.DeleteFileVersionsAsync(dbClient, deletedFileVersionIds);
            if (canceledBeforeMetadataCleanup)
            {
                await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, usableFileVersionIds, usable: true);
            }
            else
            {
                // The backup stays in the list until all its files are deleted.
                await backupMutationRepository.DeleteVersionMetadataAsync(dbClient, version, failedFileVersionIds);
            }

            // A file can be damaged after a failed deletion.
            await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, failedFileVersionIds, usable: false);

            dbClient.CommitTransaction();

            if (!canceledBeforeMetadataCleanup && await queryManager.GetNumberOfVersionsAsync() == 0)
            {
                // The user deleted every backup. Hidden files of unfinished backups must not stay behind.
                await new UnfinishedBackups(dbClient, storage, versionQueryRepository, backupMutationRepository, DeleteFileFromDevice)
                    .RemoveAllAsync();
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                // Every check needs several requests on FTP, so only the affected directories are checked there.
                var versionDates = files.Tables[0].Rows.Cast<DataRow>().Select(file => file["versionDate"].ToString()).ToHashSet();
                await DeleteOrphanedStorageFoldersAsync(
                    dbClient, storage.Kind == StorageProviderKind.Ftp ? version : null, versionDates, cancellationToken);
            }
        }

        if (FileErrorList.Count > 0)
        {
            _logger.Error("{NumFiles} could not be deleted to device.", FileErrorList.Count);
        }

        BumpStorageVersion();

        await UpdateFreeDiskSpaceAsync();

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

        _logger.Information("Deletion of backup {Version} finished. {NumFiles} files remain.", Version, FileErrorList.Count);
        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);
    }

    private async Task DeleteOrphanedStorageFoldersAsync(
        DbClient dbClient, long? deletedVersionId, IReadOnlyCollection<string> versionDates, CancellationToken cancellationToken)
    {
        using var reader = await versionQueryRepository.GetOrphanedVersionDatesAsync(dbClient, deletedVersionId, versionDates);

        // Poll between rows so cancellation still reaches the database upload.
        while (!cancellationToken.IsCancellationRequested && await reader.ReadAsync(CancellationToken.None))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                storage.DeleteDirectory(reader.GetString("versiondate"));
            }
            catch (Exception ex)
            {
                // Orphaned directories can be cleaned up by a later job.
                _logger.Warning(ex, "DeleteJob.DeleteOrphanedStorageFoldersAsync ignored an exception.");
            }
        }

        await reader.CloseAsync();
    }
}
