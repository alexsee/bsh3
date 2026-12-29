// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

public sealed class ScheduledBackupRunner
{
    private static readonly ILogger _logger = Log.ForContext<ScheduledBackupRunner>();

    private readonly IConfigurationManager configurationManager;
    private readonly IQueryManager queryManager;
    private readonly Func<string, Task<JobSessionResult>> deleteBackupAsync;
    private readonly Func<JobSessionResult, Task> reportInsufficientDiskSpaceAsync;

    public ScheduledBackupRunner(
        IConfigurationManager configurationManager,
        IQueryManager queryManager,
        Func<string, Task<JobSessionResult>> deleteBackupAsync,
        Func<JobSessionResult, Task> reportInsufficientDiskSpaceAsync)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);
        ArgumentNullException.ThrowIfNull(queryManager);
        ArgumentNullException.ThrowIfNull(deleteBackupAsync);
        ArgumentNullException.ThrowIfNull(reportInsufficientDiskSpaceAsync);

        this.configurationManager = configurationManager;
        this.queryManager = queryManager;
        this.deleteBackupAsync = deleteBackupAsync;
        this.reportInsufficientDiskSpaceAsync = reportInsufficientDiskSpaceAsync;
    }

    public async Task<JobSessionResult> RunAsync(
        Func<bool, Task<JobSessionResult>> createBackupAsync,
        Func<SchedulePolicy> loadPolicy)
    {
        ArgumentNullException.ThrowIfNull(createBackupAsync);
        ArgumentNullException.ThrowIfNull(loadPolicy);

        var result = await createBackupAsync(true);
        if (result.InsufficientDiskSpace)
        {
            if (await DeleteExpiredBackupsForSpaceAsync(loadPolicy, result.RequiredDiskSpaceBytes))
            {
                _logger.Information("Expired backups were deleted because the medium was too full. The backup is retried once.");
                result = await createBackupAsync(false);
            }
            else
            {
                await ReportInsufficientDiskSpaceAsync(result);
            }
        }

        SchedulePolicy policy;

        try
        {
            policy = loadPolicy();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not load the retention settings");
            return result;
        }

        if (policy.AllowsCleanupAfter(result))
        {
            await RemoveOldBackupsAsync(policy);
        }

        return result;
    }

    public async Task RemoveOldBackupsAsync(SchedulePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        IReadOnlyList<VersionDetails> versionsToDelete;

        try
        {
            versionsToDelete = GetVersionsToDelete(policy);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not determine backups for deletion");
            return;
        }

        foreach (var version in versionsToDelete)
        {
            await deleteBackupAsync(version.Id);
        }
    }

    private List<VersionDetails> GetVersionsToDelete(SchedulePolicy policy)
    {
        var now = DateTime.Now;
        var versions = queryManager.GetVersions();
        return
        [
            .. policy.GetVersionsToDelete(versions.Where(version => !version.HasUnusableFiles), now),
            .. policy.GetVersionsToDelete(versions, now).Where(version => version.HasUnusableFiles)
        ];
    }

    private async Task<bool> DeleteExpiredBackupsForSpaceAsync(Func<SchedulePolicy> loadPolicy, long requiredBytes)
    {
        var deletedAny = false;

        try
        {
            var policy = loadPolicy();
            var stopWhenBackupFits = policy.RetentionMode == ScheduleRetentionMode.Interval;
            var expiredVersions = GetVersionsToDelete(policy)
                .OrderBy(version => version.CreationDate)
                .Select(version => version.Id);

            foreach (var versionId in expiredVersions)
            {
                if (deletedAny && stopWhenBackupFits && HasEnoughSpace(requiredBytes))
                {
                    break;
                }

                var deletion = await deleteBackupAsync(versionId);
                if (!deletion.Started || deletion.Canceled)
                {
                    _logger.Warning("The deletion of backup {Version} did not run to the end. The backup is not retried.", versionId);
                    return false;
                }

                if (deletion.HasErrors)
                {
                    _logger.Warning("Backup {Version} could not be deleted completely to free space.", versionId);
                    continue;
                }

                deletedAny = true;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not delete expired backups to free space");
            return false;
        }

        return deletedAny;
    }

    private bool HasEnoughSpace(long requiredBytes)
    {
        return requiredBytes > 0
            && long.TryParse(configurationManager.FreeSpace, NumberStyles.Integer, CultureInfo.InvariantCulture, out var freeBytes)
            && freeBytes >= requiredBytes;
    }

    private async Task ReportInsufficientDiskSpaceAsync(JobSessionResult result)
    {
        try
        {
            await reportInsufficientDiskSpaceAsync(result);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not show the insufficient disk space error.");
        }
    }
}
