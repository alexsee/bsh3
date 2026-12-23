// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;

namespace Brightbits.BSH.Engine.Services;

public sealed class SchedulePolicy
{
    private readonly ScheduleSettings settings;

    public SchedulePolicy(ScheduleSettings settings)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public ScheduleRetentionMode RetentionMode => settings.RetentionMode;

    public bool ScheduledFullBackupsEnabled => settings.EnableScheduledFullBackups;

    public bool ShouldPerformFullBackup(DateTime? lastFullBackup, DateTime now)
    {
        var intervalDays = Math.Max(1, settings.ScheduledFullBackupDays);
        return settings.EnableScheduledFullBackups
            && lastFullBackup.HasValue
            && now.Subtract(lastFullBackup.Value) >= TimeSpan.FromDays(intervalDays);
    }

    /// <summary>
    /// Returns whether old backups may be removed after a backup with the given result.
    /// </summary>
    public bool AllowsCleanupAfter(JobSessionResult result)
    {
        // Automatic retention keeps the newest backup of each period, so a file that can never be
        // read must not stop the cleanup. Interval retention removes by age and stays strict.
        return result.Succeeded
            || (RetentionMode == ScheduleRetentionMode.Automatic && result.SavedWithFileErrors);
    }

    public IReadOnlyList<VersionDetails> GetVersionsToDelete(
        IEnumerable<VersionDetails> versions,
        DateTime now)
    {
        return settings.RetentionMode switch
        {
            ScheduleRetentionMode.Automatic => GetAutomaticVersionsToDelete(versions, now),
            ScheduleRetentionMode.Interval => GetIntervalVersionsToDelete(versions, now),
            _ => Array.Empty<VersionDetails>(),
        };
    }

    public IReadOnlyList<VersionDetails> GetAutomaticVersionsToDelete(
        IEnumerable<VersionDetails> versions,
        DateTime now)
    {
        var versionList = versions.ToList();
        var hourlyBackupThreshold = TimeSpan.FromHours(Math.Max(1, settings.AutomaticHourlyBackupThreshold));
        var candidates = versionList
            .Where(version => !version.Stable && now.Subtract(version.CreationDate) > hourlyBackupThreshold)
            .ToList();

        var dailyCandidates = candidates
            .Where(version => !UsesWeeklyRetention(version.CreationDate, now));
        var weeklyCandidates = candidates
            .Where(version => UsesWeeklyRetention(version.CreationDate, now));

        return GetSupersededVersions(dailyCandidates, versionList, version => version.CreationDate.Date)
            .Concat(GetSupersededVersions(weeklyCandidates, versionList, version => GetWeekStart(version.CreationDate)))
            .Where(version => !WasNewestAtEndOfAnyPeriod(version, versionList, now))
            .ToList();
    }

    /// <summary>
    /// Returns whether a refreshed backup was the newest one at the end of a day or week since it was
    /// created. Its own date only tells the last of these periods.
    /// </summary>
    private static bool WasNewestAtEndOfAnyPeriod(VersionDetails version, List<VersionDetails> allVersions, DateTime now)
    {
        if (version.ValidSince is not { } validSince)
        {
            return false;
        }

        var replacedAt = allVersions
            .Where(other => other.CreationDate > version.CreationDate)
            .Min(other => other.ValidSince ?? other.CreationDate);

        for (var day = validSince.Date; day <= version.CreationDate.Date; day = day.AddDays(1))
        {
            var lastValid = day == version.CreationDate.Date ? version.CreationDate : day.AddDays(1).AddTicks(-1);
            var periodEnd = UsesWeeklyRetention(lastValid, now) ? GetWeekStart(day).AddDays(7) : day.AddDays(1);
            if (periodEnd <= replacedAt)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<VersionDetails> GetSupersededVersions(
        IEnumerable<VersionDetails> candidates,
        IEnumerable<VersionDetails> allVersions,
        Func<VersionDetails, DateTime> getRetentionPeriod)
    {
        var newestVersionByPeriod = allVersions
            .GroupBy(getRetentionPeriod)
            .ToDictionary(group => group.Key, group => group.Max(version => version.CreationDate));

        return candidates.Where(version =>
            version.CreationDate < newestVersionByPeriod[getRetentionPeriod(version)]);
    }

    private static bool UsesWeeklyRetention(DateTime date, DateTime now)
    {
        return now.Subtract(date) > TimeSpan.FromDays(DateTime.DaysInMonth(date.Year, date.Month));
    }

    private static DateTime GetWeekStart(DateTime date)
    {
        return date.Date.AddDays(-(int)date.DayOfWeek);
    }

    private IReadOnlyList<VersionDetails> GetIntervalVersionsToDelete(
        IEnumerable<VersionDetails> versions,
        DateTime now)
    {
        var retentionInterval = Math.Max(1, settings.RetentionInterval);
        var retentionAge = settings.RetentionIntervalUnit switch
        {
            ScheduleRetentionIntervalUnit.Hour => TimeSpan.FromHours(retentionInterval),
            ScheduleRetentionIntervalUnit.Week => TimeSpan.FromDays(retentionInterval * 7d),
            _ => TimeSpan.FromDays(retentionInterval),
        };

        // Backups can fail for longer than the retention age, so the newest one always stays.
        var versionList = versions.ToList();
        var newestVersion = versionList.MaxBy(version => version.CreationDate);

        return versionList
            .Where(version => version != newestVersion && !version.Stable && now.Subtract(version.CreationDate) > retentionAge)
            .ToList();
    }
}
