// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Providers.Ports;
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

    private string VersionMarker => Path.Combine(newFolder, "backup.bshv");

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("medium-switch");
        oldFolder = Path.Combine(context.RootDir, "old");
        newFolder = Path.Combine(context.RootDir, "new");
        MediaTargetApplier.ApplyLocalTarget(context.ConfigurationManager, oldFolder, "OLDVOL");

        await context.DbFactory.ExecuteNonQueryAsync(
            "INSERT INTO versiontable (versionID, versionDate, versionTitle, versionStatus) VALUES (1, '01-01-2021 00-00-00', 'first', 0)");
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

    [Test]
    public async Task UploadThatFailsAfterPlacingTheDatabaseIsCleanedUpAndCanBeRetried()
    {
        using var failingStorage = new FailingUploadStorage(newFolder);
        await AssertSwitchFailsAsync<IOException>(CreateBackupService(new StorageFactoryMock(failingStorage)));
        Assert.That(failingStorage.UploadDatabaseFileCalls, Is.EqualTo(1));
        Assert.That(File.Exists(UploadedDatabase), Is.False);

        await SwitchToNewFolderAsync(CreateBackupService());

        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 0);
    }

    [TestCase("backup.bshdb")]
    [TestCase("backup.bshdb.old")]
    public async Task ExistingDatabaseIsRejectedAndNeverDeleted(string fileName)
    {
        var existingDatabase = Path.Combine(newFolder, fileName);
        Directory.CreateDirectory(newFolder);
        await File.WriteAllTextAsync(existingDatabase, "other backups");

        await AssertSwitchFailsAsync<MediumNotEmptyException>(CreateBackupService());

        Assert.That(await File.ReadAllTextAsync(existingDatabase), Is.EqualTo("other backups"));
    }

    [Test]
    public async Task LeftoverMarkerIsReplacedByTheCurrentVersion()
    {
        context.ConfigurationManager.OldBackupPrevent = "7";
        context.ConfigurationManager.StorageVersionOnMedium = "6";
        Directory.CreateDirectory(newFolder);
        await File.WriteAllTextAsync(VersionMarker, "99");

        await SwitchToNewFolderAsync(CreateBackupService());

        Assert.That(await File.ReadAllTextAsync(VersionMarker), Is.EqualTo("7"));
        Assert.That(context.ConfigurationManager.StorageVersionOnMedium, Is.EqualTo("7"));
        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 0);
    }

    [Test]
    public async Task MarkerWithBackupFoldersBelongsToOtherBackups()
    {
        var backupFile = Path.Combine(newFolder, "01-02-2024 10-20-30", "Documents", "file.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(backupFile));
        await File.WriteAllTextAsync(backupFile, "content");
        await File.WriteAllTextAsync(VersionMarker, "99");

        await AssertSwitchFailsAsync<MediumNotEmptyException>(CreateBackupService());

        Assert.That(await File.ReadAllTextAsync(VersionMarker), Is.EqualTo("99"));
        Assert.That(File.Exists(backupFile), Is.True);
        Assert.That(File.Exists(UploadedDatabase), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task UnavailableOldMediumStopsTheSwitchUntilTheUserContinues(bool mediumMissing)
    {
        using var oldStorage = new StorageMock(failCheckMedium: mediumMissing)
        {
            OnUploadDatabaseFile = () => throw new IOException("Simulated full medium")
        };
        using var newStorage = new StorageMock();
        var backupService = CreateBackupService(new StorageFactoryMock(newStorage, oldStorage));

        await AssertSwitchFailsAsync<OldMediumNotUpdatedException>(backupService, updateOldMedium: true);
        Assert.That(newStorage.UploadDatabaseFileCalls, Is.Zero);
        // A medium that failed the check can belong to someone else.
        Assert.That(oldStorage.UploadDatabaseFileCalls, Is.EqualTo(mediumMissing ? 0 : 1));

        await SwitchToNewFolderAsync(backupService);

        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 0);
    }

    [Test]
    public async Task RejectedOldMediumIsNotChanged()
    {
        using var oldStorage = new StorageMock { CheckMediumAsync = () => throw new DeviceContainsWrongStateException() };
        using var newStorage = new StorageMock();

        await AssertSwitchFailsAsync<OldMediumNotUpdatedException>(
            CreateBackupService(new StorageFactoryMock(newStorage, oldStorage)), updateOldMedium: true);

        Assert.That(oldStorage.UploadDatabaseFileCalls, Is.Zero);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OldMediumGetsTheDatabaseOnlyIfThereAreBackups(bool hasBackups)
    {
        if (!hasBackups)
        {
            await BackupDatabaseImport.ClearBackupHistoryAsync(context.DbFactory);
        }

        using var oldStorage = new StorageMock(failCheckMedium: !hasBackups);
        using var newStorage = new StorageMock();

        await SwitchToNewFolderAsync(CreateBackupService(new StorageFactoryMock(newStorage, oldStorage)), updateOldMedium: true);

        Assert.That(oldStorage.UploadDatabaseFileCalls, Is.EqualTo(hasBackups ? 1 : 0));
        Assert.That(newStorage.UploadDatabaseFileCalls, Is.EqualTo(1));
        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 0);
    }

    [Test]
    public async Task TargetIsNotChangedWhileThereAreBackups()
    {
        var changed = await CreateBackupService().TryChangeTargetWithoutBackupsAsync(ApplyNewFolder);

        Assert.That(changed, Is.False);
        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ChangingTheTargetWithoutBackupsRemovesUnfinishedBackups(bool oldMediumAvailable)
    {
        await context.DbFactory.ExecuteNonQueryAsync("UPDATE versiontable SET versionStatus = 2");

        // Windows compares the serial number with the real volume and would reject the made-up one.
        context.ConfigurationManager.MediaVolumeSerial = "";
        var hiddenFolder = Path.Combine(oldFolder, "01-01-2021 00-00-00");
        if (oldMediumAvailable)
        {
            Directory.CreateDirectory(hiddenFolder);
            await File.WriteAllTextAsync(Path.Combine(hiddenFolder, "file.txt"), "hidden");
        }

        var changed = await CreateBackupService().TryChangeTargetWithoutBackupsAsync(ApplyNewFolder);

        Assert.That(changed, Is.True);
        Assert.That(Directory.Exists(hiddenFolder), Is.False);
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
        Assert.That(storage.DeletedPlain, Is.EqualTo(deleteFails ? [] : new[] { "backup.bshdb", "backup.bshv" }));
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
    public async Task SwitchDoesNotBlockTheCallerWhileTheNewMediumIsSlow()
    {
        using var storage = new StorageMock();
        using var uploadCanFinish = new ManualResetEventSlim();
        var uploadFinishedInTime = false;
        storage.OnUploadDatabaseFile = () => uploadFinishedInTime = uploadCanFinish.Wait(TimeSpan.FromSeconds(10));

        var switching = SwitchToNewFolderAsync(CreateBackupService(new StorageFactoryMock(storage)));
        uploadCanFinish.Set();
        await switching;

        Assert.That(uploadFinishedInTime, Is.True, "The caller must be able to continue during the upload.");
    }

    [Test]
    public async Task SwitchIsRejectedWhileAJobIsRunning()
    {
        var mediumCheck = new TaskCompletionSource<bool>();
        using var storage = new StorageMock { CheckMediumAsync = () => mediumCheck.Task };
        var backupService = CreateBackupService(new StorageFactoryMock(storage));
        var job = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None);

        await AssertSwitchFailsAsync<TaskRunningException>(backupService);
        Assert.ThrowsAsync<TaskRunningException>(async () => await backupService.TryChangeTargetWithoutBackupsAsync(ApplyNewFolder));
        Assert.ThrowsAsync<TaskRunningException>(async () => await backupService.ChangeTargetAsync(ApplyNewFolder));

        var storedFile = CreateStoredFile();
        Assert.ThrowsAsync<TaskRunningException>(async () => await backupService.MoveBackupFolderAsync(newFolder, ApplyNewFolder));
        await AssertOldTargetAsync(storedFile);

        mediumCheck.SetResult(false);
        await job.ContinueWith(_ => { }, TaskScheduler.Default);
    }

    [Test]
    public async Task ChangingTheTargetKeepsTheHistory()
    {
        await CreateBackupService().ChangeTargetAsync(ApplyNewFolder);

        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 1);
    }

    [Test]
    public async Task MoveTakesTheBackupsToTheNewFolder([Values] bool newFolderExists, [Values] bool otherDrive)
    {
        var storedFile = CreateStoredFile();
        File.SetAttributes(storedFile, FileAttributes.ReadOnly);
        if (newFolderExists)
        {
            Directory.CreateDirectory(newFolder);
        }

        await CreateBackupService().MoveBackupFolderAsync(MoveTarget(newFolder, otherDrive), ApplyNewFolder);

        var movedFile = storedFile.Replace(oldFolder, newFolder);
        Assert.That(await File.ReadAllTextAsync(movedFile), Is.EqualTo("content"));
        Assert.That(File.GetAttributes(movedFile).HasFlag(FileAttributes.ReadOnly), Is.True);
        Assert.That(Directory.Exists(oldFolder), Is.False);
        await AssertDatabaseAsync(context.DbFactory, newFolder, "NEWVOL", historyRows: 1);
        File.SetAttributes(movedFile, FileAttributes.Normal);
    }

    [Test]
    public async Task NoJobCanStartDuringTheMove()
    {
        CreateStoredFile();
        var backupService = CreateBackupService();
        Exception exception = null;

        await backupService.MoveBackupFolderAsync(newFolder, configuration =>
        {
            exception = Assert.Catch(() => _ = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None));
            ApplyNewFolder(configuration);
        });

        Assert.That(exception, Is.TypeOf<TaskRunningException>());
    }

    [Test]
    public async Task TargetCannotChangeWhileAJobReadsIt()
    {
        using var storage = new StorageMock(failCheckMedium: true);
        BackupService backupService = null;
        Task change = null;
        backupService = CreateBackupService(new CallbackStorageFactory(storage, () =>
        {
            // The job already has the old target here. Without the lock, the change would finish now.
            change = Task.Run(() => backupService.ChangeTargetAsync(ApplyNewFolder));
            Task.WaitAny([change], TimeSpan.FromMilliseconds(500));
        }));

        var mediumCheck = new TaskCompletionSource<bool>();
        storage.CheckMediumAsync = () => mediumCheck.Task;
        var job = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None);

        Assert.ThrowsAsync<TaskRunningException>(async () => await change);
        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);

        mediumCheck.SetResult(false);
        await job.ContinueWith(_ => { }, TaskScheduler.Default);
    }

    [Test]
    public async Task MoveIsUndoneIfTheTargetCannotBeSaved([Values] bool otherDrive)
    {
        var storedFile = CreateStoredFile();

        Assert.ThrowsAsync<InvalidOperationException>(async () => await CreateBackupService().MoveBackupFolderAsync(
            MoveTarget(newFolder, otherDrive),
            configuration =>
            {
                ApplyNewFolder(configuration);
                throw new InvalidOperationException("Simulated failure");
            }));

        await AssertOldTargetAsync(storedFile);
    }

    [Test]
    public async Task MoveToAFolderWithFilesIsRefused()
    {
        var storedFile = CreateStoredFile();
        var otherFile = Path.Combine(newFolder, "other.txt");
        Directory.CreateDirectory(newFolder);
        await File.WriteAllTextAsync(otherFile, "other");

        Assert.ThrowsAsync<TargetFolderNotEmptyException>(async () =>
            await CreateBackupService().MoveBackupFolderAsync(newFolder, ApplyNewFolder));

        Assert.That(await File.ReadAllTextAsync(otherFile), Is.EqualTo("other"));
        File.Delete(otherFile);
        await AssertOldTargetAsync(storedFile);
    }

    [Test]
    public async Task MoveToTheTopLevelOfADriveIsRefused()
    {
        var storedFile = CreateStoredFile();

        Assert.ThrowsAsync<TargetIsDriveRootException>(async () =>
            await CreateBackupService().MoveBackupFolderAsync(Path.GetPathRoot(context.RootDir), ApplyNewFolder));

        await AssertOldTargetAsync(storedFile);
    }

    [Test]
    public async Task MoveIntoTheBackupFolderIsRefused([Values] bool otherDrive)
    {
        var storedFile = CreateStoredFile();

        Assert.CatchAsync<IOException>(async () => await CreateBackupService().MoveBackupFolderAsync(
            MoveTarget(Path.Combine(oldFolder, "inside"), otherDrive), ApplyNewFolder));

        await AssertOldTargetAsync(storedFile);
    }

    [Platform("Win")]
    [Test]
    public async Task FailedCopyKeepsTheOldFolderAndRemovesTheNewOne()
    {
        var storedFile = CreateStoredFile();
        var lockedFile = Path.Combine(oldFolder, "locked.txt");
        await using (new FileStream(lockedFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.CatchAsync<IOException>(async () => await CreateBackupService().MoveBackupFolderAsync(
                MoveTarget(newFolder, otherDrive: true), ApplyNewFolder));
        }

        Assert.That(File.Exists(lockedFile), Is.True);
        await AssertOldTargetAsync(storedFile);
    }

    private string CreateStoredFile()
    {
        var storedFile = Path.Combine(oldFolder, "01-01-2021 00-00-00", "docs", "file.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(storedFile));
        File.WriteAllText(storedFile, "content");
        return storedFile;
    }

    /// <summary>
    /// A path with this prefix has another root, so the folder is copied as if it was on another drive.
    /// </summary>
    private static string MoveTarget(string folder, bool otherDrive) => otherDrive && OperatingSystem.IsWindows() ? @"\\?\" + folder : folder;

    private async Task AssertOldTargetAsync(string storedFile)
    {
        Assert.That(await File.ReadAllTextAsync(storedFile), Is.EqualTo("content"));
        Assert.That(Directory.Exists(newFolder) && Directory.EnumerateFileSystemEntries(newFolder).GetEnumerator().MoveNext(), Is.False);
        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);
        Assert.That(context.ConfigurationManager.BackupFolder, Is.EqualTo(oldFolder));
        Assert.That(context.ConfigurationManager.MediaVolumeSerial, Is.EqualTo("OLDVOL"));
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

    private Task SwitchToNewFolderAsync(BackupService backupService, bool updateOldMedium = false)
    {
        return backupService.SwitchMediumAsync(ApplyNewFolder, updateOldMedium);
    }

    private void ApplyNewFolder(IConfigurationManager configuration)
    {
        MediaTargetApplier.ApplyLocalTarget(configuration, newFolder, "NEWVOL");
    }

    private async Task AssertSwitchFailsAsync<TException>(BackupService backupService, bool updateOldMedium = false)
        where TException : Exception
    {
        Assert.ThrowsAsync<TException>(async () => await SwitchToNewFolderAsync(backupService, updateOldMedium));

        await AssertDatabaseAsync(context.DbFactory, oldFolder, "OLDVOL", historyRows: 1);
        Assert.That(context.ConfigurationManager.BackupFolder, Is.EqualTo(oldFolder));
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

    private sealed class CallbackStorageFactory(IStorageProvider storage, Action onCurrentStorage) : IStorageFactory
    {
        public IStorageProvider GetCurrentStorageProvider()
        {
            onCurrentStorage();
            return storage;
        }

        public IStorageProvider CreateStorageProvider(IConfigurationManager configuration) => storage;
    }

    /// <summary>
    /// Puts the database in place and then fails, like an FTP server whose last reply is lost.
    /// </summary>
    private sealed class FailingUploadStorage(string folder) : StorageMock, IStorageProvider
    {
        void IStorageProvider.UploadDatabaseFile(string databaseFile)
        {
            UploadDatabaseFile(databaseFile);
            Directory.CreateDirectory(folder);
            File.Copy(databaseFile, Path.Combine(folder, "backup.bshdb"));
            throw new IOException("Simulated lost reply");
        }

        void IStorageProvider.DeleteFileFromStorage(string remoteFile)
        {
            File.Delete(Path.Combine(folder, remoteFile));
        }
    }
}
