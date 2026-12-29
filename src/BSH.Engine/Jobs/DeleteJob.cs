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

public class DeleteJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<DeleteJob>();
    private readonly IBackupMutationRepository backupMutationRepository;

    private const int NoVersion = 0;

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
                    DeleteFileFromDevice(file);
                }
                catch (Exception ex)
                {
                    AddDeletionErrorToList(file["fileName"].ToString(), file["filePath"].ToString(), ex);
                    failedFileVersionIds.Add(fileVersionId);
                    continue;
                }

                deletedFileVersionIds.Add(fileVersionId);
            }

            var allFilesAttempted = deletedFileVersionIds.Count + failedFileVersionIds.Count == files.Tables[0].Rows.Count;
            canceledBeforeMetadataCleanup = cancellationToken.IsCancellationRequested
                && (deletedFileVersionIds.Count == 0 || !allFilesAttempted);
            dbClient.BeginTransaction();
            await backupMutationRepository.DeleteFileVersionsAsync(dbClient, deletedFileVersionIds);
            if (!canceledBeforeMetadataCleanup)
            {
                await backupMutationRepository.DeleteVersionMetadataAsync(dbClient, version, failedFileVersionIds);
            }
            else if (deletedFileVersionIds.Count == 0)
            {
                await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, usableFileVersionIds, usable: true);
            }

            await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, failedFileVersionIds, usable: false);

            dbClient.CommitTransaction();

            if (!canceledBeforeMetadataCleanup && await queryManager.GetNumberOfVersionsAsync() == 0)
            {
                await new UnfinishedBackups(dbClient, storage, versionQueryRepository, backupMutationRepository, DeleteFileFromDevice)
                    .RemoveAllAsync();
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                // Every check needs several requests on FTP, so only the affected directories are checked there.
                var folders = files.Tables[0].Rows.Cast<DataRow>().Select(file => file["fileFolder"].ToString()).ToHashSet();
                await DeleteOrphanedStorageFoldersAsync(
                    dbClient, storage.Kind == StorageProviderKind.Ftp ? version : null, folders, cancellationToken);
            }
        }

        await FinishDeletionAsync(canceledBeforeMetadataCleanup);

        if (!canceledBeforeMetadataCleanup)
        {
            _logger.Information("Deletion of backup {Version} finished. {NumFiles} files remain.", Version, FileErrorList.Count);
        }
    }

    private async Task DeleteOrphanedStorageFoldersAsync(
        DbClient dbClient, long? deletedVersionId, IReadOnlyCollection<string> folders, CancellationToken cancellationToken)
    {
        using var reader = await versionQueryRepository.GetOrphanedFoldersAsync(dbClient, deletedVersionId, folders);

        while (!cancellationToken.IsCancellationRequested && await reader.ReadAsync(CancellationToken.None))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                storage.DeleteDirectory(reader.GetString("folder"));
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "DeleteJob.DeleteOrphanedStorageFoldersAsync ignored an exception.");
            }
        }

        await reader.CloseAsync();
    }
}
