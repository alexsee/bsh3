// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

public class MediumSwitchTests
{
    private EngineJobTestContext context;
    private string oldFolder;
    private string newFolder;

    private string UploadedDatabase => Path.Combine(newFolder, "backup.bshdb");

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("medium-switch");
        oldFolder = Path.Combine(context.RootDir, "old");
        newFolder = Path.Combine(context.RootDir, "new");
        MediaTargetApplier.ApplyLocalTarget(context.ConfigurationManager, oldFolder, "OLDVOL");

        await context.DbFactory.ExecuteNonQueryAsync(
            "INSERT INTO versiontable (versionID, versionDate, versionTitle) VALUES (1, '01-01-2021 00-00-00', 'first')");
        await context.DbFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileID) VALUES (1, 1)");
        await context.DbFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 1)");
    }

    [TearDown]
    public async Task Cleanup()
    {
        await context.DisposeAsync();
    }

    [Test]
    public async Task SwitchUploadsAnEmptyHistoryAndThenClearsTheLocalOne()
    {
        await SwitchToNewFolderAsync(CreateBackupService());

        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 0);
        Assert.That(context.ConfigurationManager.BackupFolder, Is.EqualTo(newFolder));

        var uploaded = new DbClientFactory();
        await uploaded.InitializeAsync(UploadedDatabase);
        await AssertDatabaseAsync(uploaded, newFolder, "NEWVOL", historyRows: 0);
    }

    [Test]
    public async Task FailedUploadKeepsTheOldTargetAndHistoryAndCanBeRetried()
    {
        // A directory with the same name makes the upload fail when the new file is swapped in.
        Directory.CreateDirectory(UploadedDatabase);
        var backupService = CreateBackupService();

        Assert.CatchAsync(async () => await SwitchToNewFolderAsync(backupService));

        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);
        Assert.That(context.ConfigurationManager.BackupFolder, Is.EqualTo(oldFolder));
        Assert.That(Directory.GetFiles(newFolder), Is.Empty);

        Directory.Delete(UploadedDatabase);
        await SwitchToNewFolderAsync(backupService);

        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 0);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedLocalChangeRemovesTheUploadedDatabase(bool deleteFails)
    {
        using var storage = new StorageMock(throwOnDelete: deleteFails)
        {
            OnUploadDatabaseFile = () => context.DbFactory.ExecuteNonQueryAsync(
                "CREATE TRIGGER failing BEFORE DELETE ON fileversiontable BEGIN SELECT RAISE(ABORT, 'Simulated failure'); END")
                .GetAwaiter().GetResult()
        };

        var exception = Assert.CatchAsync(async () =>
            await SwitchToNewFolderAsync(CreateBackupService(new StorageFactoryMock(storage))));

        // A failed cleanup must not hide the reason for the failed switch.
        Assert.That(exception.Message, Does.Contain("Simulated failure"));
        Assert.That(storage.DeletedPlain, Is.EqualTo(deleteFails ? [] : new[] { "backup.bshdb" }));
        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);
        Assert.That(context.ConfigurationManager.BackupFolder, Is.EqualTo(oldFolder));
    }

    [Test]
    public async Task NoJobCanStartDuringTheSwitch()
    {
        using var storage = new StorageMock();
        var backupService = CreateBackupService(new StorageFactoryMock(storage));
        Exception exception = null;
        storage.OnUploadDatabaseFile = () => exception = Assert.Catch(() =>
            _ = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None));

        await SwitchToNewFolderAsync(backupService);

        Assert.That(exception, Is.TypeOf<TaskRunningException>());
    }

    [Test]
    public async Task SwitchIsRejectedWhileAJobIsRunning()
    {
        var mediumCheck = new TaskCompletionSource<bool>();
        using var storage = new StorageMock { CheckMediumAsync = () => mediumCheck.Task };
        var backupService = CreateBackupService(new StorageFactoryMock(storage));
        var job = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None);

        Assert.ThrowsAsync<TaskRunningException>(async () => await SwitchToNewFolderAsync(backupService));

        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);
        mediumCheck.SetResult(false);
        await job.ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private BackupService CreateBackupService(IStorageFactory storageFactory = null)
    {
        return new BackupService(
            context.ConfigurationManager,
            context.QueryManager,
            context.DbFactory,
            storageFactory ?? new StorageFactory(context.ConfigurationManager),
            new VssClientMock(),
            new FileCollectorServiceFactoryMock([], []),
            context.VersionQueryRepository,
            context.BackupMutationRepository);
    }

    private Task SwitchToNewFolderAsync(BackupService backupService)
    {
        return backupService.SwitchMediumAsync(configuration =>
            MediaTargetApplier.ApplyLocalTarget(configuration, newFolder, "NEWVOL"));
    }

    private static async Task AssertDatabaseAsync(IDbClientFactory database, string backupFolder, string volumeSerial, int historyRows)
    {
        var persisted = new ConfigurationManager(database);
        await persisted.InitializeAsync();
        Assert.That(persisted.BackupFolder, Is.EqualTo(backupFolder));
        Assert.That(persisted.MediaVolumeSerial, Is.EqualTo(volumeSerial));

        using var dbClient = database.CreateDbClient();
        foreach (var table in new[] { "versiontable", "filelink", "fileversiontable" })
        {
            Assert.That(await dbClient.ExecuteScalarAsync($"SELECT COUNT(*) FROM {table}"), Is.EqualTo(historyRows), table);
        }
    }
}
