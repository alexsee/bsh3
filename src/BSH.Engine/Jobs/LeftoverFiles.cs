// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Providers.Ports;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

/// <summary>
/// Deletes files that an earlier delete job could not remove from the medium.
/// </summary>
internal sealed class LeftoverFiles(
    DbClient dbClient,
    IStorageProvider storage,
    IVersionQueryRepository versionQueryRepository,
    IBackupMutationRepository backupMutationRepository,
    Action<DataRow> deleteFile)
{
    private static readonly ILogger _logger = Log.ForContext<LeftoverFiles>();

    /// <summary>
    /// Files that still cannot be deleted stay recorded for the next job. The user already saw the error
    /// of the original deletion, so they are only logged. Returns normally on cancellation.
    /// </summary>
    public async Task RemoveAllAsync(CancellationToken cancellationToken)
    {
        if (!await versionQueryRepository.HasLeftoverFilesAsync(dbClient))
        {
            return;
        }

        using var files = versionQueryRepository.GetLeftoverFiles(dbClient);
        var removedFileVersionIds = new List<long>();

        foreach (DataRow file in files.Tables[0].Rows)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                // If a backup has its own file at this path, only the entry of the leftover is obsolete.
                if (Convert.ToInt32(file["pathInUse"]) == 0)
                {
                    deleteFile(file);
                }

                removedFileVersionIds.Add(Convert.ToInt64(file["fileversionid"]));
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Leftover file {FileName} could not be deleted. A later job tries again.", file["fileName"]);
                if (!storage.CanWriteToStorage())
                {
                    // Every further attempt would fail too, and each one can take a long time.
                    break;
                }
            }
        }

        if (removedFileVersionIds.Count > 0)
        {
            _logger.Information("{NumFiles} leftover files of earlier deletions were removed.", removedFileVersionIds.Count);
            dbClient.BeginTransaction();
            await backupMutationRepository.DeleteLeftoverFilesAsync(dbClient, removedFileVersionIds);
            dbClient.CommitTransaction();
        }
    }
}
