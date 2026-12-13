// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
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

        // report status
        _logger.Information("Begin delete backup.");

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_DELETE_PREPARE);
        ReportProgress(0, 0);

        // check medium
        if (!await storage.CheckMedium())
        {
            _logger.Error("Backup storage is not ready. Delete will be cancelled.");

            ReportState(JobState.ERROR);
            throw new DeviceNotReadyException();
        }

        cancellationToken.ThrowIfCancellationRequested();

        bool canceledBeforeMetadataCleanup;

        // connect to database
        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            // begin with transaction
            dbClient.BeginTransaction();

            // open storage
            storage.Open();

            KeepSystemAwake();

            var version = int.TryParse(Version, out var parsedVersion)
                ? parsedVersion
                : throw new ArgumentException("Invalid version ID.");

            // obtain files to delete
            using var files = versionQueryRepository.GetFilesToDeleteForVersion(dbClient, version);
            cancellationToken.ThrowIfCancellationRequested();

            // report progress
            _logger.Information("{NumFiles} files determined for deletion.", files.Tables[0].Rows.Count);

            ReportProgress(files.Tables[0].Rows.Count, 0);
            ReportStatus(Resources.STATUS_DELETE_REMOVE_SHORT, Resources.STATUS_DELETE_REMOVE_TEXT);

            var deletedFileVersionIds = new List<long>();
            var failedFileVersionIds = new List<long>();

            // delete files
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
                    // delete file from storage device
                    DeleteFileFromDevice(
                        file["fileName"].ToString(),
                        file["filePath"].ToString(),
                        file["longfilename"].ToString(),
                        file["versionDate"].ToString(),
                        file["fileType"].ToString());
                }
                catch (Exception ex)
                {
                    // file not deleted
                    var fileExceptionEntry = AddFileErrorToList(new FileTableRow() { FileName = file["fileName"].ToString(), FilePath = file["filePath"].ToString() }, ex);

                    _logger.Error(ex.InnerException, "File {FileName} could not be deleted. {Exception}", file["fileName"].ToString(), fileExceptionEntry);
                    failedFileVersionIds.Add(fileVersionId);
                    continue;
                }

                deletedFileVersionIds.Add(fileVersionId);
            }

            // Once finalization starts, complete it and report the committed outcome.
            canceledBeforeMetadataCleanup = cancellationToken.IsCancellationRequested;
            if (!canceledBeforeMetadataCleanup)
            {
                deletedFileVersionIds.AddRange(failedFileVersionIds);
            }

            await backupMutationRepository.DeleteFileVersionsAsync(dbClient, deletedFileVersionIds);
            if (!canceledBeforeMetadataCleanup)
            {
                await backupMutationRepository.DeleteVersionMetadataAsync(dbClient, version);
            }

            dbClient.CommitTransaction();
        }

        // report exceptions during job
        if (FileErrorList.Count > 0)
        {
            _logger.Error("{NumFiles} could not be deleted to device.", FileErrorList.Count);
        }

        if (storage.Kind == StorageProviderKind.LocalFileSystem && !cancellationToken.IsCancellationRequested)
        {
            await DeleteOrphanedStorageFoldersAsync(cancellationToken);
        }

        // store database version
        BumpStorageVersion();

        // refresh free diskspace
        await UpdateFreeDiskSpaceAsync();

        // close all database connections
        DbClientFactory.ClosePool();

        // store database
        UpdateDatabaseOnStorage();

        // report exceptions during job
        if (FileErrorList.Count > 0)
        {
            ReportExceptions(FileErrorList);
        }

        if (canceledBeforeMetadataCleanup)
        {
            ReportState(JobState.CANCELED);
            return;
        }

        _logger.Information("Deletion of backup {Version} successfully.", Version);
        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);
    }

    private async Task DeleteOrphanedStorageFoldersAsync(CancellationToken cancellationToken)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        using var reader = await versionQueryRepository.GetOrphanedVersionDatesAsync(dbClient);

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
