// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Services;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers how long <see cref="BackupService.CheckMedia"/> reuses a result, and that it never overlaps with a job.
/// </summary>
public class MediaCheckTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private DateTime now;
    private StorageMock storage;
    private BackupService backupService;

    [SetUp]
    public void Setup()
    {
        now = new DateTime(2026, 12, 23, 12, 0, 0);
        storage = new StorageMock();
        var dbClientFactory = new DbClientFactory();
        backupService = new BackupService(
            new FakeConfigurationManager(),
            new FakeQueryManager(),
            dbClientFactory,
            new StorageFactoryMock(storage),
            new VssClientMock(),
            new FileCollectorServiceFactoryMock([], []),
            new VersionQueryRepository(),
            new BackupMutationRepository(dbClientFactory),
            () => now);
    }

    [TearDown]
    public void Cleanup() => storage.Dispose();

    [Test]
    public async Task WithoutRecentResult_DetectsARemovedMedium()
    {
        Assert.That(await backupService.CheckMedia(), Is.True);
        storage.CheckMediumAsync = () => Task.FromResult(false);

        Assert.That(await backupService.CheckMedia(), Is.True, "A recent result is reused by default.");
        Assert.That(await backupService.CheckMedia(useRecentResult: false), Is.False);
        Assert.That(await backupService.CheckMedia(), Is.False, "The failed check replaces the older result.");
    }

    [Test]
    public async Task ReusingAResultDoesNotExtendIt()
    {
        Assert.That(await backupService.CheckMedia(), Is.True);
        storage.CheckMediumAsync = () => Task.FromResult(false);

        now = now.AddSeconds(20);
        Assert.That(await backupService.CheckMedia(), Is.True);

        now = now.AddSeconds(11);
        Assert.That(await backupService.CheckMedia(), Is.False);
    }

    [Test]
    public async Task ACheckThatThrowsDiscardsTheOlderSuccess()
    {
        Assert.That(await backupService.CheckMedia(), Is.True);
        storage.CheckMediumAsync = () => throw new DeviceContainsWrongStateException();

        Assert.ThrowsAsync<DeviceContainsWrongStateException>(() => backupService.CheckMedia(useRecentResult: false));
        Assert.ThrowsAsync<DeviceContainsWrongStateException>(() => backupService.CheckMedia());
    }

    [Test]
    public async Task AJobWaitsForARunningCheck()
    {
        var medium = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.CheckMediumAsync = () => medium.Task;
        var check = backupService.CheckMedia(useRecentResult: false);

        var report = new JobReportStub();
        var job = backupService.StartDelete("1", report, CancellationToken.None);
        await Task.Delay(100);
        Assert.That(report.ReportedStates, Is.Empty);

        medium.SetResult(false);
        Assert.That(await check.WaitAsync(Timeout), Is.False);
        Assert.ThrowsAsync<DeviceNotReadyException>(() => job.WaitAsync(Timeout));
    }

    [Test]
    public async Task ACheckWaitsForARunningJob()
    {
        var medium = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var jobUsesMedium = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.CheckMediumAsync = () =>
        {
            jobUsesMedium.TrySetResult();
            return medium.Task;
        };
        var job = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None);
        await jobUsesMedium.Task.WaitAsync(Timeout);

        var check = backupService.CheckMedia(useRecentResult: false);
        await Task.Delay(100);
        Assert.That(storage.CheckMediumWriteAccess, Has.Count.EqualTo(1), "Only the job uses the medium.");

        medium.SetResult(false);
        Assert.ThrowsAsync<DeviceNotReadyException>(() => job.WaitAsync(Timeout));
        Assert.That(await check.WaitAsync(Timeout), Is.False);
    }

    [Test]
    public async Task AJobCanBeCanceledWhileItWaitsForACheck()
    {
        var medium = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.CheckMediumAsync = () => medium.Task;
        var check = backupService.CheckMedia(useRecentResult: false);

        using var cancellation = new CancellationTokenSource();
        var job = backupService.StartDelete("1", new JobReportStub(), cancellation.Token);
        await cancellation.CancelAsync();
        Assert.That(async () => await job.WaitAsync(Timeout), Throws.InstanceOf<OperationCanceledException>());

        medium.SetResult(true);
        Assert.That(await check.WaitAsync(Timeout), Is.True);
        Assert.That(await backupService.CheckMedia(useRecentResult: false).WaitAsync(Timeout), Is.True);
    }
}
