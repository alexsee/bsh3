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

/// <summary>
/// Runs scheduled and automatic backups with their retention cleanup. Both shells share these rules
/// and supply how a backup is created and deleted.
/// </summary>
public sealed class ScheduledBackupRunner
{
    private static readonly ILogger _logger = Log.ForContext<ScheduledBackupRunner>();

    private readonly IConfigurationManager configurationManager;
    private readonly IQueryManager queryManager;
    private readonly Func<string, Task<JobSessionResult>> deleteBackupAsync;
    private readonly Func<JobSessionResult, Task> reportInsufficientDiskSpaceAsync;

    /// <param name="deleteBackupAsync">Deletes the version with the given ID.</param>
    /// <param name="reportInsufficientDiskSpaceAsync">Shows the error that the first attempt deferred.</param>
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

    /// <summary>
    /// Runs the backup and removes old backups afterwards. If the medium is too full, expired backups
    /// are deleted first and the backup is retried once.
    /// </summary>
    /// <param name="createBackupAsync">
    /// Creates the backup. The argument tells whether to defer the insufficient-space error, because
    /// a retry can still succeed.
    /// </param>
    /// <param name="loadPolicy">Loads the current retention policy.</param>
    /// <returns>The result of the last attempt.</returns>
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
            // the backup itself is done, so its result still counts
            _logger.Error(ex, "Could not load the retention settings");
            return result;
        }

        if (policy.AllowsCleanupAfter(result))
        {
            await RemoveOldBackupsAsync(policy);
        }

        return result;
    }

    /// <summary>
    /// Deletes every backup that is expired under the given policy.
    /// </summary>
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
            // although this is a major issue, we don't want the backup to fail
            _logger.Error(ex, "Could not determine backups for deletion");
            return;
        }

        foreach (var version in versionsToDelete)
        {
            await deleteBackupAsync(version.Id);
        }
    }

    /// <summary>
    /// Applies the policy so that a partly deleted backup never replaces an older, complete one.
    /// </summary>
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

    /// <summary>
    /// Deletes expired backups, oldest first. Interval retention stops once the backup fits. A backup
    /// that cannot be deleted stays in the list, so it must not keep the others from being deleted.
    /// </summary>
    /// <returns>True when a retry makes sense: a backup was deleted and nothing stopped the cleanup.</returns>
    private async Task<bool> DeleteExpiredBackupsForSpaceAsync(Func<SchedulePolicy> loadPolicy, long requiredBytes)
    {
        var deletedAny = false;

        try
        {
            var policy = loadPolicy();
            var stopWhenBackupFits = policy.RetentionMode == ScheduleRetentionMode.Interval;
            var expiredVersions = GetVersionsToDelete(policy)
                .OrderBy(version => version.CreationDate);

            foreach (var version in expiredVersions)
            {
                if (deletedAny && stopWhenBackupFits && HasEnoughSpace(requiredBytes))
                {
                    break;
                }

                var deletion = await deleteBackupAsync(version.Id);
                if (!deletion.Started || deletion.Canceled)
                {
                    _logger.Warning("The deletion of backup {Version} did not run to the end. The backup is not retried.", version.Id);
                    return false;
                }

                if (deletion.HasErrors)
                {
                    _logger.Warning("Backup {Version} could not be deleted completely to free space.", version.Id);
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

    /// <summary>
    /// Compares the free space, which each deletion updates, with the estimate. Zero means unknown for both.
    /// </summary>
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
