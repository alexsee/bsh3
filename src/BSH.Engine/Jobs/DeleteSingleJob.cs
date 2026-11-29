// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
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
/// Class for single file deletion
/// </summary>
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
    /// </summary>
    /// <param name="fileFilter">The exact file name, or empty to delete a folder.</param>
    /// <param name="pathFilter">The literal database path of the file parent or selected folder.</param>
    /// <exception cref="DeviceNotReadyException"></exception>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
    public Task DeleteSingleAsync(string fileFilter, string pathFilter)
    {
        return DeleteSingleAsync(fileFilter, pathFilter, null, CancellationToken.None);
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
        IReadOnlyList<int> versionIds,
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
            dbClient.BeginTransaction();
            storage.Open();

            var fileIds = await versionQueryRepository.GetFileIdsForDeleteSingleAsync(dbClient, fileFilter, pathFilter);
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Information("{NumFiles} files determined for deletion.", fileIds.Count);
            ReportProgress(fileIds.Count, 0);

            var deletedFileVersionIds = new List<long>();
            await DeletePhysicalVersionsAsync(dbClient, fileIds, scopedVersions, deletedFileVersionIds, cancellationToken);
            // Once finalization starts, complete it and report the committed outcome.
            canceledBeforeMetadataCleanup = cancellationToken.IsCancellationRequested;
            if (canceledBeforeMetadataCleanup)
            {
                // These payloads had no links outside the delete scope.
                await backupMutationRepository.DeleteFileVersionsAsync(dbClient, deletedFileVersionIds);
            }
            else
            {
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

    private async Task DeletePhysicalVersionsAsync(
        DbClient dbClient,
        IReadOnlyList<int> fileIds,
        IReadOnlyList<int> scopedVersions,
        List<long> deletedFileVersionIds,
        CancellationToken cancellationToken)
    {
        foreach (var fileId in fileIds)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            using var reader = scopedVersions == null
                ? await versionQueryRepository.GetFileVersionsForDeleteSingleAsync(dbClient, fileId)
                : await versionQueryRepository.GetFileVersionsExclusiveToVersionsForDeleteSingleAsync(dbClient, fileId, scopedVersions);

            var i = 0;
            // Return normally on cancellation so the caller can commit completed deletions.
            while (!cancellationToken.IsCancellationRequested && await reader.ReadAsync(CancellationToken.None))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var fileName = reader.GetString("filePath") + reader.GetString("fileName");
                ReportFileProgress(fileName);
                ReportProgress(fileIds.Count, i);
                i++;
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    DeleteFileFromDevice(
                        reader.GetString("fileName"),
                        reader.GetString("filePath"),
                        reader.GetString("longfilename"),
                        reader.GetString("versionDate"),
                        reader.GetInt32("fileType").ToString());
                    deletedFileVersionIds.Add(reader.GetInt64(reader.GetOrdinal("fileversionid")));
                }
                catch (FileNotProcessedException ex)
                {
                    var fileExceptionEntry = AddFileErrorToList(new FileTableRow()
                    {
                        FileName = reader.GetString("fileName"),
                        FilePath = reader.GetString("filePath")
                    },
                        ex);

                    _logger.Error(ex.InnerException, "File {FileName} could not be deleted. {Exception}", reader.GetString("fileName"), fileExceptionEntry);
                }
            }

            await reader.CloseAsync();
        }
    }
}
