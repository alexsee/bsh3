// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Services;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test.Services;

public class ScheduledBackupRunnerTests
{
    private const long RequiredBytes = 1000;

    private static readonly JobSessionResult Success = new() { Started = true };
    private static readonly JobSessionResult Failure = new() { Started = true, HasErrors = true };
    private static readonly JobSessionResult DiskFull = new() { Started = true, HasErrors = true, InsufficientDiskSpace = true, RequiredDiskSpaceBytes = RequiredBytes };
    private static readonly JobSessionResult SavedWithErrors = new() { Started = true, HasErrors = true, SavedWithFileErrors = true };

    [TestCase(ScheduleRetentionMode.Interval)]
    [TestCase(ScheduleRetentionMode.Automatic)]
    public async Task InsufficientSpace_DeletesExpiredBackupsAndRetriesOnce(ScheduleRetentionMode mode)
    {
        var run = new Run(mode, DiskFull, Success);

        var result = await run.ExecuteAsync();

        Assert.That(result.Succeeded, Is.True);
        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "delete older", "backup" }));
        Assert.That(run.ErrorsShown, Is.Zero);
    }

    [Test]
    public async Task InsufficientSpace_IntervalStopsOnceTheBackupFits()
    {
        // The retry fails for another reason, so no cleanup follows that would hide the early stop.
        var run = new Run(ScheduleRetentionMode.Interval, DiskFull, Failure) { FreeBytesPerDeletion = RequiredBytes };

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "backup" }));
    }

    [TestCase(0, 5000)]
    [TestCase(RequiredBytes, 0)]
    public async Task InsufficientSpace_IntervalDeletesAllExpiredWhenSpaceIsUnknown(long requiredBytes, long freeBytes)
    {
        var diskFull = new JobSessionResult { Started = true, Canceled = true, InsufficientDiskSpace = true, RequiredDiskSpaceBytes = requiredBytes };
        var run = new Run(ScheduleRetentionMode.Interval, diskFull, Failure) { FreeBytesPerDeletion = freeBytes };

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "delete older", "backup" }));
    }

    [Test]
    public async Task InsufficientSpace_KeepsNewestBackupAndDoesNotRetryASecondTime()
    {
        var run = new Run(ScheduleRetentionMode.Interval, DiskFull, DiskFull);

        var result = await run.ExecuteAsync();

        Assert.That(result.InsufficientDiskSpace, Is.True);
        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "delete older", "backup" }));
        Assert.That(run.Versions.Select(version => version.Id), Is.EqualTo(new[] { "newest" }));
        Assert.That(run.ErrorsShown, Is.Zero, "the retry shows the error itself");
    }

    [TestCase(ScheduleRetentionMode.Interval)]
    [TestCase(ScheduleRetentionMode.Automatic)]
    [TestCase(ScheduleRetentionMode.None)]
    public async Task InsufficientSpace_DoesNotRetryWhenNothingIsExpired(ScheduleRetentionMode mode)
    {
        var run = new Run(mode, DiskFull);
        run.Versions.RemoveAll(version => version.Id != "newest");

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)" }));
        Assert.That(run.ErrorsShown, Is.EqualTo(1));
    }

    [Test]
    public async Task InsufficientSpace_ABackupThatCannotBeDeletedDoesNotBlockTheOthers()
    {
        var run = new Run(ScheduleRetentionMode.Interval, DiskFull, Success)
        {
            DeletionResults = new Queue<JobSessionResult>([Failure, Success, Failure])
        };

        await run.ExecuteAsync();

        Assert.That(run.Steps.Take(4), Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "delete older", "backup" }));
        Assert.That(run.ErrorsShown, Is.Zero);
    }

    [Test]
    public async Task PartlyDeletedBackup_DoesNotReplaceACompleteOne(
        [Values(ScheduleRetentionMode.Automatic, ScheduleRetentionMode.Interval)] ScheduleRetentionMode mode)
    {
        var run = new Run(mode, Success);
        run.Versions.Single(version => version.Id == "newest").HasUnusableFiles = true;

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest" }));
    }

    [Test]
    public async Task PartlyDeletedBackup_IsDeletedAgainWhenItIsExpired()
    {
        var run = new Run(ScheduleRetentionMode.Automatic, Success);
        run.Versions.Single(version => version.Id == "older").HasUnusableFiles = true;

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "delete older" }));
    }

    [Test]
    public async Task InsufficientSpace_StopsWhenADeletionIsCanceled([Values] bool hasErrors)
    {
        var run = new Run(ScheduleRetentionMode.Interval, DiskFull)
        {
            DeletionResults = new Queue<JobSessionResult>([Success, new() { Started = true, HasErrors = hasErrors, Canceled = true }])
        };
        run.Versions.Add(new VersionDetails { Id = "third", CreationDate = run.Versions[0].CreationDate.AddMinutes(-1) });

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)", "delete oldest", "delete older" }));
        Assert.That(run.ErrorsShown, Is.EqualTo(1));
    }

    private static IEnumerable<JobSessionResult> OtherFailures =>
    [
        Failure,
        new() { Started = true, Canceled = true },
        new() { Failure = JobSessionStartFailure.DeviceNotReady },
        new() { Failure = JobSessionStartFailure.PasswordRequired },
        new() { Failure = JobSessionStartFailure.TaskRunning }
    ];

    [Test]
    public async Task OtherFailures_DeleteNothing(
        [ValueSource(nameof(OtherFailures))] JobSessionResult failure,
        [Values(ScheduleRetentionMode.Automatic, ScheduleRetentionMode.Interval)] ScheduleRetentionMode mode)
    {
        var run = new Run(mode, failure);

        await run.ExecuteAsync();

        Assert.That(run.Steps, Is.EqualTo(new[] { "backup (deferred)" }));
        Assert.That(run.ErrorsShown, Is.Zero);
    }

    [TestCase(ScheduleRetentionMode.Automatic, 2)]
    [TestCase(ScheduleRetentionMode.Interval, 0)]
    public async Task SavedWithFileErrors_CleansUpOnlyInAutomaticMode(ScheduleRetentionMode mode, int expectedDeletions)
    {
        var run = new Run(mode, SavedWithErrors);

        await run.ExecuteAsync();

        Assert.That(run.Steps.Count(step => step.StartsWith("delete")), Is.EqualTo(expectedDeletions));
        Assert.That(run.Steps.Count(step => step.StartsWith("backup")), Is.EqualTo(1));
    }

    /// <summary>
    /// Three backups of one past day. Both retention modes keep only the newest.
    /// </summary>
    private sealed class Run : FakeQueryManager
    {
        private readonly Queue<JobSessionResult> backupResults;
        private readonly SchedulePolicy policy;
        private readonly FakeConfigurationManager configuration = new();
        private long freeBytes;

        public Run(ScheduleRetentionMode mode, params JobSessionResult[] backupResults)
        {
            this.backupResults = new Queue<JobSessionResult>(backupResults);
            policy = new SchedulePolicy(new ScheduleSettings { RetentionMode = mode });

            var day = DateTime.Today.AddDays(-5);
            Versions =
            [
                new VersionDetails { Id = "newest", CreationDate = day.AddHours(10) },
                new VersionDetails { Id = "older", CreationDate = day.AddHours(9) },
                new VersionDetails { Id = "oldest", CreationDate = day.AddHours(8) }
            ];
        }

        public List<VersionDetails> Versions { get; }
        public List<string> Steps { get; } = [];
        public int ErrorsShown { get; private set; }
        public long FreeBytesPerDeletion { get; init; }
        public Queue<JobSessionResult> DeletionResults { get; init; } = new();

        public override List<VersionDetails> GetVersions(bool desc = true) => [.. Versions];

        public Task<JobSessionResult> ExecuteAsync()
        {
            var runner = new ScheduledBackupRunner(configuration, this, DeleteAsync, _ =>
            {
                ErrorsShown++;
                return Task.CompletedTask;
            });

            return runner.RunAsync(deferDiskSpaceError =>
            {
                Steps.Add(deferDiskSpaceError ? "backup (deferred)" : "backup");
                return Task.FromResult(backupResults.Dequeue());
            }, () => policy);
        }

        private Task<JobSessionResult> DeleteAsync(string version)
        {
            Steps.Add("delete " + version);
            Versions.RemoveAll(details => details.Id == version);
            freeBytes += FreeBytesPerDeletion;
            configuration.FreeSpace = freeBytes.ToString();
            return Task.FromResult(DeletionResults.Count > 0 ? DeletionResults.Dequeue() : Success);
        }
    }
}
