// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Providers.Ports;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

internal sealed class UnfinishedBackups(
    DbClient dbClient,
    IStorageProvider storage,
    IVersionQueryRepository versionQueryRepository,
    IBackupMutationRepository backupMutationRepository,
    Action<DataRow> deleteFile)
{
    private static readonly ILogger _logger = Log.ForContext<UnfinishedBackups>();

    public async Task<bool> RemoveAllAsync()
    {
        var removed = true;
        foreach (var (versionId, versionDate) in await versionQueryRepository.GetUnfinishedVersionsAsync(dbClient))
        {
            removed &= await RemoveAsync(versionId, versionDate);
        }

        return removed;
    }

    public async Task<bool> RemoveAsync(long versionId, string versionDate)
    {
        using var data = versionQueryRepository.GetFilesToDeleteForVersion(dbClient, (int)versionId);
        var files = data.Tables[0].Rows.Cast<DataRow>().ToList();
        var fileVersionIds = files.Select(file => Convert.ToInt64(file["fileversionid"])).ToList();
        var directoryInUse = await versionQueryRepository.IsFolderUsedByOtherVersionsAsync(dbClient, versionId, versionDate);

        await backupMutationRepository.SetFileVersionsUsableAsync(dbClient, fileVersionIds, usable: false);

        if (!directoryInUse)
        {
            if (!TryDeleteDirectory(versionDate))
            {
                return false;
            }

            files.RemoveAll(file => file["fileFolder"].ToString() == versionDate);
        }

        var failedFileVersionIds = new HashSet<long>();
        foreach (var file in files)
        {
            try
            {
                deleteFile(file);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "File {FileName} of an unfinished backup could not be deleted.", file["fileName"]);
                failedFileVersionIds.Add(Convert.ToInt64(file["fileversionid"]));
            }
        }

        dbClient.BeginTransaction();
        await backupMutationRepository.DeleteFileVersionsAsync(dbClient, [.. fileVersionIds.Where(id => !failedFileVersionIds.Contains(id))]);
        if (failedFileVersionIds.Count == 0)
        {
            await backupMutationRepository.DeleteUnfinishedVersionAsync(dbClient, versionId);
        }

        dbClient.CommitTransaction();
        return failedFileVersionIds.Count == 0;
    }

    private bool TryDeleteDirectory(string versionDate)
    {
        try
        {
            return storage.DeleteDirectory(versionDate);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Directory {Directory} of an unfinished backup could not be deleted.", versionDate);
            return false;
        }
    }
}
