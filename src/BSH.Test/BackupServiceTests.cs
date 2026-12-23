// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Black-box tests for <see cref="BackupService"/> orchestration (password gate, job dispatch).
/// </summary>
public class BackupServiceTests
{
    private string dbPath;
    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private IVersionQueryRepository versionQueryRepository;
    private IBackupMutationRepository backupMutationRepository;
    private StorageMock storage;
    private StorageFactoryMock storageFactory;
    private FileCollectorServiceFactoryMock fileCollectorFactory;
    private VssClientMock vssClient;
    private BackupService backupService;

    [SetUp]
    public async Task Setup()
    {
        if (dbClientFactory != null)
        {
            DbClientFactory.ClosePool();
            dbClientFactory = null;
        }

        dbPath = Path.Combine(Path.GetTempPath(), "BSH.Test", "backup-service-" + Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }

        dbClientFactory = await TestDatabase.CreateAsync(dbPath);

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();
        configurationManager.SourceFolder = @"D:\Meine Dokumente";
        configurationManager.OldBackupPrevent = "0";

        versionQueryRepository = new VersionQueryRepository();
        backupMutationRepository = new BackupMutationRepository(dbClientFactory);
        storage = new StorageMock();
        storageFactory = new StorageFactoryMock(storage);
        vssClient = new VssClientMock();

        fileCollectorFactory = new FileCollectorServiceFactoryMock(
            [],
            [
                new FileTableRow
                {
                    FileName = "test.txt",
                    FilePath = "",
                    FileRoot = @"D:\Meine Dokumente",
                    FileSize = 128,
                    FileDateCreated = DateTime.Now,
                    FileDateModified = DateTime.Now,
                }
            ]);

        queryManager = new QueryManager(dbClientFactory, configurationManager, storageFactory);
        backupService = new BackupService(
            configurationManager,
            queryManager,
            dbClientFactory,
            storageFactory,
            vssClient,
            fileCollectorFactory,
            versionQueryRepository,
            backupMutationRepository);
    }

    [TearDown]
    public void Cleanup()
    {
        storage?.Dispose();
        storage = null;

        DbClientFactory.ClosePool();

        try
        {
            if (!string.IsNullOrEmpty(dbPath) && File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
        catch
        {
            // ignore
        }
    }

    [Test]
    public void StartBackup_RequiresPasswordWhenEncryptionEnabled()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "hash";

        // Admission must throw synchronously, before a task can be returned.
        Assert.Throws<PasswordRequiredException>(() =>
            _ = backupService.StartBackup("t", "", new JobReportStub(), CancellationToken.None));
    }

    [Test]
    public async Task StartBackup_RunsWhenPasswordProvided()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "cc03e747a6afbbcbf8be7668acfebee5";
        backupService.SetPassword("test123");

        var observer = new JobReportStub();
        await backupService.StartBackup("encrypted", "", observer, CancellationToken.None);

        Assert.That(observer.ReportedStates, Does.Contain(JobState.FINISHED));
        Assert.That(storage.CopyFileToStorageEncryptedCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task StartBackup_WithEncryptionAndCompression_StoresAndRecordsAnEncryptedFile()
    {
        configurationManager.Compression = 1;
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash("test123");
        backupService.SetPassword("test123");

        await backupService.StartBackup("t", "", new JobReportStub(), CancellationToken.None);

        Assert.That(storage.CopyFileToStorageCompressedCalls, Is.Zero);
        Assert.That(storage.CopyFileToStorageEncryptedCalls, Is.EqualTo(1));
        await AssertStoredFileTypeAsync(FileTypeKind.Encrypted);
    }

    [Test]
    public async Task StartBackup_WhenEncryptionIsEnabledDuringTheMediumCheck_StaysUnencrypted()
    {
        storage.CheckMediumAsync = () =>
        {
            configurationManager.EncryptPassMD5 = Hash.GetMD5Hash("test123");
            configurationManager.Encrypt = 1;
            return Task.FromResult(true);
        };

        await backupService.StartBackup("t", "", new JobReportStub(), CancellationToken.None);

        Assert.That(storage.CopyFileToStorageEncryptedCalls, Is.Zero);
        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(1));
        await AssertStoredFileTypeAsync(FileTypeKind.RegularCopy);
    }

    [Test]
    public async Task StartBackup_WhenAnExclusionIsAddedDuringTheMediumCheck_UsesTheOldExclusions()
    {
        storage.CheckMediumAsync = () =>
        {
            configurationManager.ExcludeFileTypes = "txt";
            return Task.FromResult(true);
        };

        await backupService.StartBackup("t", "", new JobReportStub(), CancellationToken.None);

        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task NewEncryptionPasswordInTheSameSession_ReplacesTheOldOne()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash("old");
        backupService.SetPassword("old");

        // Encryption was removed and set up again.
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash("new");

        Assert.That(backupService.HasPassword(), Is.False);
        Assert.That(backupService.GetPassword(), Is.Null);
        Assert.Throws<PasswordRequiredException>(() =>
            _ = backupService.StartBackup("t", "", new JobReportStub(), CancellationToken.None));
        Assert.Throws<PasswordRequiredException>(() =>
            _ = backupService.StartRestore("1", "", "", new JobReportStub(), CancellationToken.None));
        Assert.Throws<PasswordRequiredException>(() =>
            _ = backupService.StartEdit(new JobReportStub(), CancellationToken.None));

        backupService.SetPassword("new");
        await backupService.StartBackup("encrypted", "", new JobReportStub(), CancellationToken.None);

        Assert.That(storage.EncryptedPasswords, Is.EqualTo(new[] { "new" }));
    }

    [Test]
    public async Task StartEdit_ForgetsThePasswordWhenEncryptionIsRemoved()
    {
        const string password = "test123";
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash(password);
        backupService.SetPassword(password);

        await backupService.StartEdit(new JobReportStub(), CancellationToken.None);
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash(password);

        Assert.That(backupService.HasPassword(), Is.False);
    }

    [Test]
    public async Task CheckMedia_DoesNotReuseReadOnlyResultForWriteAccess()
    {
        Assert.That(await backupService.CheckMedia(requireWriteAccess: false), Is.True);
        storage.CheckMediumAsync = () => Task.FromResult(false);

        Assert.That(await backupService.CheckMedia(requireWriteAccess: false), Is.True, "The cached result still covers reading.");
        Assert.That(await backupService.CheckMedia(), Is.False);
        Assert.That(storage.CheckMediumWriteAccess, Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public async Task CheckMedia_WithoutRecentResult_DetectsARemovedMedium()
    {
        Assert.That(await backupService.CheckMedia(), Is.True);
        storage.CheckMediumAsync = () => Task.FromResult(false);

        Assert.That(await backupService.CheckMedia(), Is.True, "A recent result is reused by default.");
        Assert.That(await backupService.CheckMedia(useRecentResult: false), Is.False);
        Assert.That(await backupService.CheckMedia(), Is.False, "The failed check replaces the older result.");
    }

    [Test]
    public async Task CheckMedia_ReusesWritableResultForReading()
    {
        Assert.That(await backupService.CheckMedia(), Is.True);
        Assert.That(await backupService.CheckMedia(requireWriteAccess: false), Is.True);

        Assert.That(storage.CheckMediumWriteAccess, Is.EqualTo(new[] { true }));
    }

    [Test]
    public async Task StartDelete_DispatchesDeleteJob()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", @"\docs\", 1, "");

        var observer = new JobReportStub();
        await backupService.StartDelete("1", observer, CancellationToken.None);

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(observer.ReportedStates, Does.Contain(JobState.FINISHED));
    }

    [Test]
    public void StartDelete_DoesNotRunJob_WhenTokenWasAlreadyCanceled()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await backupService.StartDelete("1", new JobReportStub(), cancellationTokenSource.Token));

        Assert.That(storage.DeletedPlain, Is.Empty);
    }

    [Test]
    public async Task StartDelete_RejectsSecondJob_WhileFirstJobIsAwaitingStorage()
    {
        var storageCheckStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishStorageCheck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.CheckMediumAsync = () =>
        {
            storageCheckStarted.SetResult(true);
            return finishStorageCheck.Task;
        };

        var firstJob = backupService.StartDelete("1", new JobReportStub(), CancellationToken.None);
        await storageCheckStarted.Task;

        // Admission must throw synchronously, before a task can be returned.
        Assert.Throws<TaskRunningException>(() =>
            _ = backupService.StartDelete("2", new JobReportStub(), CancellationToken.None));

        finishStorageCheck.SetResult(false);
        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await firstJob);
    }

    [Test]
    public void StartDelete_ReservesAdmissionBeforeReportingAction()
    {
        Exception reentrantStartException = null;
        var observer = new JobReportStub
        {
            // Admission must throw synchronously, before a task can be returned.
            OnReportAction = (_, _) => reentrantStartException = Assert.Catch(() =>
                _ = backupService.StartDelete("2", new JobReportStub(), CancellationToken.None))
        };
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        var firstJob = backupService.StartDelete("1", observer, cancellationTokenSource.Token);

        Assert.That(reentrantStartException, Is.TypeOf<TaskRunningException>());
        Assert.ThrowsAsync<OperationCanceledException>(async () => await firstJob);
    }

    private async Task AssertStoredFileTypeAsync(FileTypeKind expected)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable")), Is.EqualTo((int)expected));
    }

    [Test]
    public async Task SetStableAsync_PersistsStableFlag()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await backupService.SetStableAsync("1", stable: false);

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionStable FROM versiontable WHERE versionID = 1")), Is.EqualTo(0));
    }

    [Test]
    public async Task UpdateVersionAsync_UpdatesTitleAndDescription()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await backupService.UpdateVersionAsync("1", new VersionDetails
        {
            Title = "Renamed",
            Description = "Updated description",
        });

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(await dbClient.ExecuteScalarAsync("SELECT versionTitle FROM versiontable WHERE versionID = 1"), Is.EqualTo("Renamed"));
        Assert.That(await dbClient.ExecuteScalarAsync("SELECT versionDescription FROM versiontable WHERE versionID = 1"), Is.EqualTo("Updated description"));
    }
}
