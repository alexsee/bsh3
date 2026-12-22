// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.ObjectModel;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers the hardened <see cref="Job"/> observer and storage-version paths.
/// </summary>
public class JobTests
{
    [Test]
    public async Task AddObserverAndRemoveObserverRejectNull()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-observers");
        using var job = CreateTestJob(context);

        Assert.Throws<ArgumentNullException>(() => job.AddObserver(null!));
    }

    [Test]
    public async Task FailingObserverDoesNotBreakDiskSpaceNotification()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-observer-errors");
        using var job = CreateTestJob(context);
        job.AddObserver(new ThrowingJobReport());

        Assert.DoesNotThrowAsync(async () => await job.RequestDiskSpaceErrorAsync());
    }

    [Test]
    public async Task NonNumericStorageVersionSkipsStorageUpdateButUploadsDatabase()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-storage-version");
        context.ConfigurationManager.OldBackupPrevent = "not-a-version";

        var storage = new StorageMock();
        using var job = CreateTestJob(context, storage);

        job.UpdateDatabase();

        Assert.That(storage.UploadDatabaseFileCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task RejectedFtpDatabaseUploadEndsInErrorState()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-database-upload");
        // Skip the version marker so that only the database upload can fail.
        context.ConfigurationManager.OldBackupPrevent = "not-a-version";

        await using var server = new VersionMarkerFtpServer("7", rejectUploads: true);
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();
        using var job = CreateTestJob(context, storage);
        var report = new JobReportStub();
        job.AddObserver(report);

        Assert.Throws<DatabaseFileNotUpdatedException>(job.UpdateDatabase);
        Assert.That(server.UploadReceived, Is.True, "The database must reach the FTP server.");
        Assert.That(report.ReportedStates, Is.EqualTo(new[] { JobState.ERROR }));
    }

    [Test]
    public async Task UpdateDatabase_UploadsChangesThatAreStillInTheWriteAheadLog()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-database-wal");
        using var storage = CreateFileSystemStorage(context, out var backupFolder);
        using var job = CreateTestJob(context, storage);

        // An open reader keeps SQLite from moving the log into the database file.
        using var readingClient = context.DbFactory.CreateDbClient();
        using var reader = await readingClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT * FROM configuration", null);
        await reader.ReadAsync();
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 1, "01-01-2021 00-00-00");

        job.UpdateDatabase();

        var uploaded = new DbClientFactory();
        await uploaded.InitializeAsync(Path.Combine(backupFolder, "backup.bshdb"));
        using var uploadedClient = uploaded.CreateDbClient();
        Assert.That(Convert.ToInt32(await uploadedClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable")), Is.EqualTo(1));
        Assert.That(await uploadedClient.ExecuteScalarAsync("PRAGMA journal_mode"), Is.EqualTo("wal"), "An imported copy must keep the journal mode.");
    }

    [Test]
    public async Task UpdateDatabase_WhenUploadFails_LeavesMediumUsableForTheNextRun()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-database-interrupted");
        using (var storage = CreateFileSystemStorage(context, out _))
        using (var job = CreateTestJob(context, storage))
        {
            job.UpdateDatabase();
        }

        // Two failed runs in a row: the local version moves on, the medium does not.
        for (var i = 0; i < 2; i++)
        {
            using var storage = CreateFileSystemStorage(context, out var backupFolder);
            Assert.That(await storage.CheckMedium(), Is.True);
            var blocker = Directory.CreateDirectory(Path.Combine(backupFolder, "backup.bshdb.tmp"));
            using var job = CreateTestJob(context, storage);
            job.IncreaseVersion();
            Assert.Throws<DatabaseFileNotUpdatedException>(job.UpdateDatabase);
            blocker.Delete();
        }

        Assert.That(context.ConfigurationManager.OldBackupPrevent, Is.EqualTo("2"));
        using (var storage = CreateFileSystemStorage(context, out var backupFolder))
        using (var job = CreateTestJob(context, storage))
        {
            Assert.That(await storage.CheckMedium(), Is.True);
            job.UpdateDatabase();
            Assert.That(File.ReadAllText(Path.Combine(backupFolder, "backup.bshv")), Is.EqualTo("2"));
        }
    }

    [Test]
    public async Task UpdateDatabase_WhenItFailsAfterAnImport_LeavesMediumUsableForTheNextRun()
    {
        await using var original = await EngineJobTestContext.CreateAsync("job-before-import");
        await RunUpdateAsync(original);
        await RunUpdateAsync(original);

        await using var imported = await EngineJobTestContext.CreateAsync("job-after-import");
        await ImportAsync(original, imported);
        await RunUpdateAsync(imported, failUpload: true);
        await RunUpdateAsync(imported, failUpload: true);
        await RunUpdateAsync(imported);

        Assert.That(ReadMarker(imported), Is.EqualTo("5"));
    }

    [Test]
    public async Task UpdateDatabase_WhenItFailsAfterAStopBehindTheMarker_LeavesMediumUsableForTheNextRun()
    {
        await using var context = await EngineJobTestContext.CreateAsync("job-stop-behind-marker");
        await RunUpdateAsync(context);

        // The process ends after the marker is written, so the local record still has version 1.
        using (var storage = CreateFileSystemStorage(context, out _))
        using (var job = CreateTestJob(context, storage))
        {
            Assert.That(await storage.CheckMedium(), Is.True);
            job.IncreaseVersion();
            storage.UpdateStorageVersion(2);
        }

        Assert.That(context.ConfigurationManager.StorageVersionOnMedium, Is.EqualTo("1"));
        await RunUpdateAsync(context, failUpload: true);
        await RunUpdateAsync(context);

        Assert.That(ReadMarker(context), Is.EqualTo("4"));
    }

    [TestCase("1", TestName = "CheckMedium_AfterImport_RejectsAnOlderCopyOfTheMedium")]
    [TestCase("4", TestName = "CheckMedium_AfterImport_RejectsAMediumChangedByAnotherComputer")]
    public async Task CheckMediumAfterImportRejectsAnotherMarker(string marker)
    {
        await using var original = await EngineJobTestContext.CreateAsync("job-before-import");
        await RunUpdateAsync(original);
        await RunUpdateAsync(original);

        await using var imported = await EngineJobTestContext.CreateAsync("job-after-import");
        await ImportAsync(original, imported);
        await RunUpdateAsync(imported, failUpload: true);
        File.WriteAllText(MarkerFile(imported), marker);

        Assert.ThrowsAsync<DeviceContainsWrongStateException>(async () => await RunUpdateAsync(imported));

        Assert.That(imported.ConfigurationManager.OldBackupPrevent, Is.EqualTo("3"));
        Assert.That(imported.ConfigurationManager.StorageVersionOnMedium, Is.EqualTo("2"), "A rejected marker must not be recorded.");
    }

    /// <summary>
    /// Checks and updates the medium in the same order as a job.
    /// </summary>
    private static async Task RunUpdateAsync(EngineJobTestContext context, bool failUpload = false)
    {
        using var storage = CreateFileSystemStorage(context, out var backupFolder);
        using var job = CreateTestJob(context, storage);
        Assert.That(await storage.CheckMedium(), Is.True);
        job.IncreaseVersion();

        if (!failUpload)
        {
            job.UpdateDatabase();
            return;
        }

        var blocker = Directory.CreateDirectory(Path.Combine(backupFolder, "backup.bshdb.tmp"));
        Assert.Throws<DatabaseFileNotUpdatedException>(job.UpdateDatabase);
        blocker.Delete();
    }

    /// <summary>
    /// Moves the medium to another computer and imports its database there.
    /// </summary>
    private static async Task ImportAsync(EngineJobTestContext original, EngineJobTestContext imported)
    {
        Directory.Move(Path.Combine(original.RootDir, "backup"), Path.Combine(imported.RootDir, "backup"));
        using (var storage = CreateFileSystemStorage(imported, out _))
        {
            BackupDatabaseImport.DownloadFromStorage(storage, imported.DbPath);
        }

        await imported.ConfigurationManager.InitializeAsync();
    }

    private static string MarkerFile(EngineJobTestContext context) => Path.Combine(context.RootDir, "backup", "backup.bshv");

    private static string ReadMarker(EngineJobTestContext context) => File.ReadAllText(MarkerFile(context));

    private static FileSystemStorage CreateFileSystemStorage(EngineJobTestContext context, out string backupFolder)
    {
        backupFolder = Directory.CreateDirectory(Path.Combine(context.RootDir, "backup")).FullName;
        context.ConfigurationManager.BackupFolder = backupFolder;
        return new FileSystemStorage(context.ConfigurationManager);
    }

    private static TestJob CreateTestJob(EngineJobTestContext context, IStorageProvider? storage = null)
    {
        return new TestJob(
            storage ?? new StorageMock(),
            context.DbFactory,
            context.QueryManager,
            context.ConfigurationManager,
            context.VersionQueryRepository);
    }

    private sealed class TestJob : Job
    {
        public TestJob(
            IStorageProvider storage,
            IDbClientFactory dbClientFactory,
            IQueryManager queryManager,
            IConfigurationManager configurationManager,
            IVersionQueryRepository versionQueryRepository)
            : base(storage, dbClientFactory, queryManager, configurationManager, versionQueryRepository)
        {
        }

        public Task RequestDiskSpaceErrorAsync() => RequestShowErrorInsufficientDiskSpaceAsync();

        public void UpdateDatabase() => UpdateDatabaseOnStorage();

        public void IncreaseVersion() => BumpStorageVersion();
    }

    private sealed class ThrowingJobReport : IJobReport
    {
        public void ReportAction(ActionType action, bool silent) => throw new InvalidOperationException("observer failed");
        public void ReportState(JobState jobState) => throw new InvalidOperationException("observer failed");
        public void ReportStatus(string title, string text) => throw new InvalidOperationException("observer failed");
        public void ReportProgress(int total, int current) => throw new InvalidOperationException("observer failed");
        public void ReportFileProgress(string file) => throw new InvalidOperationException("observer failed");
        public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent) => throw new InvalidOperationException("observer failed");

        public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile) => throw new InvalidOperationException("observer failed");

        public Task RequestShowErrorInsufficientDiskSpaceAsync() => throw new InvalidOperationException("observer failed");
    }
}
