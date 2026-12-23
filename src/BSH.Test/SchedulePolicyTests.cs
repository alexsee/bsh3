// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Services;
using NUnit.Framework;

namespace BSH.Test;

public class SchedulePolicyTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 23, 0, 0);

    [Test]
    public void ShouldPerformFullBackupUsesTypedScheduleSettings()
    {
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            EnableScheduledFullBackups = true,
            ScheduledFullBackupDays = 7
        });

        Assert.That(policy.ShouldPerformFullBackup(Now.AddDays(-7), Now), Is.True);
        Assert.That(policy.ShouldPerformFullBackup(Now.AddDays(-6), Now), Is.False);
        Assert.That(policy.ShouldPerformFullBackup(null, Now), Is.False);
    }

    [Test]
    public void ScheduledFullBackupsEnabledExposesWhetherHistoryIsRequired()
    {
        Assert.That(new SchedulePolicy(new ScheduleSettings()).ScheduledFullBackupsEnabled, Is.False);
        Assert.That(new SchedulePolicy(new ScheduleSettings
        {
            EnableScheduledFullBackups = true
        }).ScheduledFullBackupsEnabled, Is.True);
    }

    [Test]
    public void GetVersionsToDeleteUsesTypedIntervalRetention()
    {
        var oldVersion = CreateVersion("old", Now.AddDays(-15));
        var recentVersion = CreateVersion("recent", Now.AddDays(-13));
        var stableVersion = CreateVersion("stable", Now.AddDays(-30), stable: true);
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Interval,
            RetentionIntervalUnit = ScheduleRetentionIntervalUnit.Week,
            RetentionInterval = 2
        });

        var result = policy.GetVersionsToDelete(new[] { oldVersion, recentVersion, stableVersion }, Now);

        Assert.That(result.Select(x => x.Id), Is.EqualTo(new[] { "old" }));
    }

    [Test]
    public void GetVersionsToDeleteKeepsNewestVersionWhenAllExceedInterval()
    {
        var versions = new[]
        {
            CreateVersion("oldest", Now.AddDays(-30)),
            CreateVersion("newest", Now.AddDays(-8)),
            CreateVersion("older", Now.AddDays(-9))
        };
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Interval,
            RetentionIntervalUnit = ScheduleRetentionIntervalUnit.Day,
            RetentionInterval = 7
        });

        Assert.That(policy.GetVersionsToDelete(versions, Now).Select(x => x.Id), Is.EquivalentTo(new[] { "oldest", "older" }));
        Assert.That(policy.GetVersionsToDelete([], Now), Is.Empty);
    }

    [Test]
    public void GetAutomaticVersionsToDeleteUsesTypedHourlyThreshold()
    {
        var supersededHourlyVersion = CreateVersion("old-hour", Now.AddHours(-37));
        var latestDailyVersion = CreateVersion("latest-day", Now.AddHours(-36));
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Automatic,
            AutomaticHourlyBackupThreshold = 36
        });

        var result = policy.GetVersionsToDelete(
            new[] { supersededHourlyVersion, latestDailyVersion },
            Now);

        Assert.That(result.Select(x => x.Id), Is.EqualTo(new[] { "old-hour" }));
    }

    [Test]
    public void GetAutomaticVersionsToDeleteKeepsNewestVersionAcrossMonthBoundaryWeek()
    {
        var now = new DateTime(2026, 7, 15, 23, 0, 0);
        var olderVersion = CreateVersion("may", new DateTime(2026, 5, 31, 8, 0, 0));
        var newerVersion = CreateVersion("june", new DateTime(2026, 6, 1, 8, 0, 0));
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Automatic,
            AutomaticHourlyBackupThreshold = 1
        });

        var result = policy.GetVersionsToDelete(new[] { olderVersion, newerVersion }, now);

        Assert.That(result.Select(x => x.Id), Is.EqualTo(new[] { "may" }));
    }

    [Test]
    public void GetAutomaticVersionsToDeleteKeepsStableVersionAsPeriodWinner()
    {
        var oldVersion = CreateVersion("old", Now.AddHours(-38));
        var stableVersion = CreateVersion("stable", Now.AddHours(-37), stable: true);
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Automatic,
            AutomaticHourlyBackupThreshold = 24
        });

        var result = policy.GetVersionsToDelete(new[] { oldVersion, stableVersion }, Now);

        Assert.That(result.Select(x => x.Id), Is.EqualTo(new[] { "old" }));
    }

    [Test]
    public void AutomaticRetentionKeepsABackupThatWasTheStateOfEarlierDays()
    {
        // Photo A is deleted at 14:30 and another file at 16:30.
        var today = new DateTime(2026, 6, 15);
        var versions = new[]
        {
            CreateVersion("V1", today.AddHours(14), validSince: new DateTime(2026, 2, 3, 10, 0, 0)),
            CreateVersion("V2", today.AddHours(16), validSince: today.AddHours(15)),
            CreateVersion("V3", today.AddHours(17))
        };

        Assert.That(GetExpired(versions, today.AddDays(1).AddHours(18)), Is.EqualTo(new[] { "V2" }));
        Assert.That(GetExpired(versions, today.AddYears(1)), Is.EqualTo(new[] { "V2" }));
    }

    [Test]
    public void AutomaticRetentionKeepsTheBackupBeforeASingleDeletion()
    {
        var today = new DateTime(2026, 6, 15);
        var before = CreateVersion("before", today.AddHours(14), validSince: today.AddDays(-1).AddHours(20));

        Assert.That(GetExpired([before, CreateVersion("after", today.AddHours(15))], today.AddDays(3)), Is.Empty);

        // Months later, only the state at the end of the week counts.
        Assert.That(GetExpired([before, CreateVersion("after", today.AddHours(15))], today.AddDays(90)), Is.EqualTo(new[] { "before" }));
    }

    [Test]
    public void AutomaticRetentionRemovesRefreshedBackupsReplacedOnTheSameDay()
    {
        var day = new DateTime(2026, 6, 10);
        var versions = new[]
        {
            CreateVersion("morning", day.AddHours(10), validSince: day.AddHours(8)),
            CreateVersion("noon", day.AddHours(13), validSince: day.AddHours(11)),
            CreateVersion("evening", day.AddDays(1).AddHours(9), validSince: day.AddHours(18)),
            CreateVersion("next", day.AddDays(1).AddHours(10))
        };

        // "noon" is still the newest backup with that date, as before.
        Assert.That(GetExpired(versions, day.AddDays(4)), Is.EqualTo(new[] { "morning" }));
    }

    [Test]
    public void AutomaticRetentionChecksEachDayWithItsOwnZone()
    {
        // The replacement was created on the last day of a week, Saturday 2026-05-16.
        var replacedAt = new DateTime(2026, 5, 16, 12, 0, 0);
        var replacement = CreateVersion("replacement", replacedAt);
        var longLived = CreateVersion("long", replacedAt.AddHours(-1), validSince: replacedAt.AddDays(-9));
        var shortLived = CreateVersion("short", replacedAt.AddHours(-1), validSince: replacedAt.AddDays(-5));

        // Days up to Thursday count by week, but Friday still counts as a day.
        var now = new DateTime(2026, 6, 15, 23, 0, 0);
        Assert.That(GetExpired([longLived, replacement], now), Is.Empty);
        Assert.That(GetExpired([shortLived, replacement], now), Is.Empty);

        // Now all days count by week, and only one backup was the state at the end of a week.
        now = now.AddDays(3);
        Assert.That(GetExpired([longLived, replacement], now), Is.Empty);
        Assert.That(GetExpired([shortLived, replacement], now), Is.EqualTo(new[] { "short" }));
    }

    [Test]
    public void AutomaticRetentionDoesNotLetTheHistoryGrowWithoutLimit()
    {
        // Three changes per day for a year, with hourly refreshes in between and daily cleanup.
        var start = new DateTime(2025, 1, 1, 8, 0, 0);
        var history = new List<VersionDetails>();
        for (var hour = 0; hour < 365 * 24; hour++)
        {
            var now = start.AddHours(hour);
            if (hour % 8 == 0)
            {
                history.Add(CreateVersion(hour.ToString(), now));
            }
            else
            {
                history[^1].ValidSince ??= history[^1].CreationDate;
                history[^1].CreationDate = now;
            }

            if (hour % 24 == 0)
            {
                var expired = GetExpired(history, now);
                history.RemoveAll(version => expired.Contains(version.Id));
            }
        }

        // At most two per day for a month and two per week before that.
        Assert.That(history, Has.Count.LessThanOrEqualTo(2 * (33 + 53)));
    }

    [Test]
    public void AutomaticRetentionTreatsBackupsThatWereNeverRefreshedAsBefore()
    {
        var versions = Enumerable.Range(0, 400).Select(i => CreateVersion(i.ToString(), Now.AddHours(-i * 7))).ToList();
        var superseded = versions
            .Where(version => Now - version.CreationDate > TimeSpan.FromHours(24))
            .Where(version => Now - version.CreationDate > TimeSpan.FromDays(DateTime.DaysInMonth(version.CreationDate.Year, version.CreationDate.Month))
                ? versions.Exists(other => other.CreationDate > version.CreationDate && WeekOf(other) == WeekOf(version))
                : versions.Exists(other => other.CreationDate > version.CreationDate && other.CreationDate.Date == version.CreationDate.Date));

        Assert.That(GetExpired(versions, Now), Is.EquivalentTo(superseded.Select(version => version.Id)));

        static DateTime WeekOf(VersionDetails version) => version.CreationDate.Date.AddDays(-(int)version.CreationDate.DayOfWeek);
    }

    [Test]
    public void IntervalRetentionIgnoresTheStartOfARefreshedBackup()
    {
        var versions = new[]
        {
            CreateVersion("refreshed", Now.AddDays(-1), validSince: Now.AddDays(-90)),
            CreateVersion("expired", Now.AddDays(-91), validSince: Now.AddDays(-200)),
            CreateVersion("newest", Now)
        };
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Interval,
            RetentionIntervalUnit = ScheduleRetentionIntervalUnit.Day,
            RetentionInterval = 30
        });

        Assert.That(policy.GetVersionsToDelete(versions, Now).Select(x => x.Id), Is.EqualTo(new[] { "expired" }));
    }

    private static List<string> GetExpired(IEnumerable<VersionDetails> versions, DateTime now)
    {
        var policy = new SchedulePolicy(new ScheduleSettings
        {
            RetentionMode = ScheduleRetentionMode.Automatic,
            AutomaticHourlyBackupThreshold = 24
        });
        return policy.GetVersionsToDelete(versions, now).Select(version => version.Id).ToList();
    }

    private static VersionDetails CreateVersion(string id, DateTime creationDate, bool stable = false, DateTime? validSince = null)
    {
        return new VersionDetails
        {
            Id = id,
            CreationDate = creationDate,
            ValidSince = validSince,
            Stable = stable
        };
    }
}
