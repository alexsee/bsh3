// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test.Integration;

/// <summary>
/// Real filesystem lifecycle coverage for backup → restore → delete → edit via
/// <see cref="FileSystemStorage"/>. Treats the engine jobs as a black box.
/// </summary>
[Category("Integration")]
public class FileSystemEngineLifecycleTests
{
    private const string Password = "test123";

    private string rootDir;
    private string sourceDir;
    private string backupDir;
    private string restoreDir;
    private string dbPath;

    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private IVersionQueryRepository versionQueryRepository;
    private IBackupMutationRepository backupMutationRepository;
    private IFileCollectorServiceFactory fileCollectorServiceFactory;
    private VssClientMock vssClient;

    [SetUp]
    public async Task Setup()
    {
        if (dbClientFactory != null)
        {
            DbClientFactory.ClosePool();
            dbClientFactory = null;
        }

        rootDir = Path.Combine(Path.GetTempPath(), "BSH.Test", "lifecycle-" + Guid.NewGuid().ToString("N"));
        sourceDir = Path.Combine(rootDir, "source");
        backupDir = Path.Combine(rootDir, "backup");
        restoreDir = Path.Combine(rootDir, "restore");
        dbPath = Path.Combine(rootDir, "testdb_lifecycle.db");

        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(restoreDir);

        dbClientFactory = new DbClientFactory();
        await dbClientFactory.InitializeAsync(dbPath);

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();
        configurationManager.BackupFolder = backupDir;
        configurationManager.SourceFolder = sourceDir;
        configurationManager.MediaVolumeSerial = "";
        configurationManager.OldBackupPrevent = "0";

        versionQueryRepository = new VersionQueryRepository();
        backupMutationRepository = new BackupMutationRepository(dbClientFactory);
        fileCollectorServiceFactory = new FileCollectorServiceFactory();
        vssClient = new VssClientMock();

        var storageFactory = new StorageFactory(configurationManager);
        queryManager = new QueryManager(dbClientFactory, configurationManager, storageFactory);
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();

        try
        {
            if (!string.IsNullOrEmpty(rootDir) && Directory.Exists(rootDir))
            {
                Directory.Delete(rootDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup on Windows file locks.
        }
    }

    [Test]
    public async Task WriteProtectedMedium_CanBeRestoredButNotChanged()
    {
        WriteSourceFile("notes.txt", "content");
        await RunBackupAsync();
        var version = await queryManager.GetLastBackupAsync();

        // A folder with the name of the write probe makes the probe fail like a write-protected medium.
        Directory.CreateDirectory(Path.Combine(backupDir, "bsh.writetest"));

        await RunRestoreAsync(int.Parse(version.Id), restoreDir);

        Assert.That(File.ReadAllText(Path.Combine(restoreDir, "notes.txt")), Is.EqualTo("content"));
        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await RunDeleteAsync(version.Id));
        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await RunBackupAsync());
    }

    [Test]
    public async Task RestoreMissingArchiveEntryReportsErrorAndRestoresOtherFiles()
    {
        configurationManager.Compression = 1;
        WriteSourceFile("broken.txt", new string('b', 100));
        WriteSourceFile("healthy.txt", "healthy content");
        await RunBackupAsync();
        var version = await queryManager.GetLastBackupAsync();
        var archivePath = Directory.GetFiles(backupDir, "broken.txt.zip", SearchOption.AllDirectories)[0];
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
        {
            archive.GetEntry("broken.txt").Delete();
            archive.CreateEntry("other.txt");
        }

        using var job = CreateRestoreJob(CreateStorage(), int.Parse(version.Id), restoreDir);
        var observer = new JobReportStub();
        job.AddObserver(observer);
        await job.RestoreAsync(CancellationToken.None);

        Assert.That(job.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(job.FileErrorList[0].File.FileName, Is.EqualTo("broken.txt"));
        Assert.That(observer.ReportedStates, Does.Contain(JobState.ERROR));
        Assert.That(File.Exists(Path.Combine(restoreDir, "broken.txt")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(restoreDir, "healthy.txt")), Is.EqualTo("healthy content"));
    }

    [Test]
    public async Task DeleteOlderVersion_RemainingVersionStillRestores()
    {
        WriteSourceFile("doc.txt", "version-one");
        await RunBackupAsync();
        var version1 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        File.WriteAllText(Path.Combine(sourceDir, "doc.txt"), "version-two");
        File.SetLastWriteTimeUtc(Path.Combine(sourceDir, "doc.txt"), DateTime.UtcNow.AddMinutes(1));
        await RunBackupAsync();
        var version2 = await queryManager.GetLastBackupAsync();
        Assert.That(version2.Id, Is.Not.EqualTo(version1.Id));

        await RunDeleteAsync(version1.Id);

        var dest = Path.Combine(restoreDir, "after-delete");
        Directory.CreateDirectory(dest);
        await RunRestoreAsync(int.Parse(version2.Id), dest);

        Assert.That(File.ReadAllText(Path.Combine(dest, "doc.txt")), Is.EqualTo("version-two"));
        Assert.That(await queryManager.GetLastBackupAsync(), Is.Not.Null);
    }

    [Test]
    public async Task DeleteNewerVersion_OlderSharedContentStillRestores()
    {
        WriteSourceFile("stable.txt", "unchanged-content");
        WriteSourceFile("gone-later.txt", "only-in-v1");
        await RunBackupAsync();
        var version1 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        File.Delete(Path.Combine(sourceDir, "gone-later.txt"));
        WriteSourceFile("new-in-v2.txt", "only-in-v2");
        await RunBackupAsync();
        var version2 = await queryManager.GetLastBackupAsync();

        await RunDeleteAsync(version2.Id);

        var dest = Path.Combine(restoreDir, "v1-after-v2-delete");
        Directory.CreateDirectory(dest);
        await RunRestoreAsync(int.Parse(version1.Id), dest);

        Assert.That(File.ReadAllText(Path.Combine(dest, "stable.txt")), Is.EqualTo("unchanged-content"));
        Assert.That(File.ReadAllText(Path.Combine(dest, "gone-later.txt")), Is.EqualTo("only-in-v1"));
        Assert.That(File.Exists(Path.Combine(dest, "new-in-v2.txt")), Is.False);
    }

    [Test]
    public async Task SharedUnchangedFile_SurvivesDeleteOfFirstVersion()
    {
        WriteSourceFile("shared.txt", "shared-bytes");
        await RunBackupAsync();
        var version1 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        WriteSourceFile("extra.txt", "second-version-only");
        await RunBackupAsync();
        var version2 = await queryManager.GetLastBackupAsync();

        await RunDeleteAsync(version1.Id);

        var dest = Path.Combine(restoreDir, "shared");
        Directory.CreateDirectory(dest);
        await RunRestoreAsync(int.Parse(version2.Id), dest);

        Assert.That(File.ReadAllText(Path.Combine(dest, "shared.txt")), Is.EqualTo("shared-bytes"));
        Assert.That(File.ReadAllText(Path.Combine(dest, "extra.txt")), Is.EqualTo("second-version-only"));
    }

    [Test]
    public async Task EditDecrypt_ThenRestoreWithoutPassword()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash(Password);
        WriteSourceFile("secret.txt", "encrypted-payload");

        await RunBackupAsync(password: Password);

        using var editJob = new EditJob(
            CreateStorage(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository)
        {
            Password = Password,
        };
        await editJob.EditAsync();
        Assert.That(editJob.FileErrorList, Is.Empty);
        Assert.That(configurationManager.Encrypt, Is.EqualTo(0));

        var dest = Path.Combine(restoreDir, "decrypted");
        Directory.CreateDirectory(dest);
        using var restoreJob = CreateRestoreJob(CreateStorage(), version: 1, destination: dest, password: null);
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(restoreJob.FileErrorList, Is.Empty);
        Assert.That(File.ReadAllText(Path.Combine(dest, "secret.txt")), Is.EqualTo("encrypted-payload"));
    }

    [Test]
    public async Task EditDecrypt_WhenCanceled_AllFilesRestoreAndNextRunFinishes()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = Hash.GetMD5Hash(Password);
        WriteSourceFile("first.txt", "first content");
        WriteSourceFile("second.txt", "second content");
        await RunBackupAsync(password: Password);

        using (var cancellation = new CancellationTokenSource())
        using (var canceledJob = CreateEditJob())
        {
            canceledJob.AddObserver(new JobReportStub { OnReportFileProgress = _ => cancellation.Cancel() });
            await canceledJob.EditAsync(cancellation.Token);
        }

        Assert.That(Directory.GetFiles(backupDir, "*.enc", SearchOption.AllDirectories), Has.Length.EqualTo(1));
        await AssertRestoreAsync("after-cancel", Password);

        using (var secondJob = CreateEditJob())
        {
            await secondJob.EditAsync();
            Assert.That(secondJob.FileErrorList, Is.Empty);
        }

        Assert.That(Directory.GetFiles(backupDir, "*.enc", SearchOption.AllDirectories), Is.Empty);
        Assert.That(configurationManager.Encrypt, Is.EqualTo(0));
        await AssertRestoreAsync("after-second-run", null);

        EditJob CreateEditJob() => new(
            CreateStorage(), dbClientFactory, queryManager, configurationManager, versionQueryRepository, backupMutationRepository)
        {
            Password = Password,
        };

        async Task AssertRestoreAsync(string folder, string password)
        {
            var destination = Path.Combine(restoreDir, folder);
            Directory.CreateDirectory(destination);
            using var restoreJob = CreateRestoreJob(CreateStorage(), version: 1, destination: destination, password: password);
            await restoreJob.RestoreAsync(CancellationToken.None);

            Assert.That(restoreJob.FileErrorList, Is.Empty);
            Assert.That(File.ReadAllText(Path.Combine(destination, "first.txt")), Is.EqualTo("first content"));
            Assert.That(File.ReadAllText(Path.Combine(destination, "second.txt")), Is.EqualTo("second content"));
        }
    }

    [Test]
    public async Task EmptyFolder_IsRestored()
    {
        var emptyDir = Path.Combine(sourceDir, "hollow");
        Directory.CreateDirectory(emptyDir);
        WriteSourceFile("anchor.txt", "keep");

        await RunBackupAsync();

        var dest = Path.Combine(restoreDir, "with-empty");
        Directory.CreateDirectory(dest);
        await RunRestoreAsync(1, dest);

        Assert.That(Directory.Exists(Path.Combine(dest, "hollow")), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(dest, "anchor.txt")), Is.EqualTo("keep"));
    }

    [Test]
    public async Task NestedAndUnicodePaths_RoundTrip()
    {
        var nested = Path.Combine(sourceDir, "äöü", "深层");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "файл.txt"), "unicode-content");

        await RunBackupAsync();

        var dest = Path.Combine(restoreDir, "unicode");
        Directory.CreateDirectory(dest);
        await RunRestoreAsync(1, dest);

        var restored = Directory.GetFiles(dest, "файл.txt", SearchOption.AllDirectories).SingleOrDefault();
        Assert.That(restored, Is.Not.Null);
        Assert.That(File.ReadAllText(restored), Is.EqualTo("unicode-content"));
    }

    [Test]
    public async Task DeleteSingleFile_RemovesItFromAllVersions()
    {
        WriteSourceFile("keep.txt", "keep-me");
        WriteSourceFile("drop.txt", "drop-me");
        await RunBackupAsync();

        await Task.Delay(1100);
        File.WriteAllText(Path.Combine(sourceDir, "drop.txt"), "drop-me-v2");
        File.SetLastWriteTimeUtc(Path.Combine(sourceDir, "drop.txt"), DateTime.UtcNow.AddMinutes(1));
        await RunBackupAsync();

        var sourceLeaf = Path.GetFileName(sourceDir);
        using var deleteJob = new DeleteSingleJob(
            CreateStorage(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository);
        await deleteJob.DeleteSingleAsync("drop.txt", $@"\{sourceLeaf}\");

        Assert.That(deleteJob.FileErrorList, Is.Empty);

        var dest = Path.Combine(restoreDir, "after-single-delete");
        Directory.CreateDirectory(dest);
        var version2 = await queryManager.GetLastBackupAsync();
        await RunRestoreAsync(int.Parse(version2.Id), dest);

        Assert.That(File.Exists(Path.Combine(dest, "keep.txt")), Is.True);
        Assert.That(File.Exists(Path.Combine(dest, "drop.txt")), Is.False);
    }

    [Test]
    public async Task CompressedBackup_DeleteVersion_AndRestoreSibling()
    {
        configurationManager.Compression = 1;
        WriteSourceFile("a.txt", "alpha");
        await RunBackupAsync();
        var version1 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        WriteSourceFile("b.txt", "beta");
        await RunBackupAsync();
        var version2 = await queryManager.GetLastBackupAsync();

        await RunDeleteAsync(version1.Id);

        var dest = Path.Combine(restoreDir, "compressed");
        Directory.CreateDirectory(dest);
        await RunRestoreAsync(int.Parse(version2.Id), dest);

        Assert.That(File.ReadAllText(Path.Combine(dest, "a.txt")), Is.EqualTo("alpha"));
        Assert.That(File.ReadAllText(Path.Combine(dest, "b.txt")), Is.EqualTo("beta"));
    }

    [Test]
    public async Task SettingsChangedDuringABackup_ApplyToTheNextOne()
    {
        WriteSourceFile("a.txt", new string('a', 500));
        WriteSourceFile("b.txt", new string('b', 500));
        var changed = new FakeConfigurationManager { SourceFolder = sourceDir, BackupFolder = backupDir, OldBackupPrevent = "0" };
        using var backupJob = new BackupJob(
            CreateStorage(), dbClientFactory, queryManager, changed, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "",
            Description = "",
        };
        backupJob.AddObserver(new JobReportStub { OnReportFileProgress = _ => changed.Compression = 1 });

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(changed.Compression, Is.EqualTo(1));
        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(
            await dbClient.ExecuteScalarAsync($"SELECT COUNT(*) FROM fileversiontable WHERE fileType = {(int)FileTypeKind.RegularCopy}"),
            Is.EqualTo(2));
    }

    [Test]
    public async Task CancelledBackup_LeavesNoVersion()
    {
        WriteSourceFile("one.txt", "content");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var backupJob = CreateBackupJob(CreateStorage());
        await backupJob.BackupAsync(cts.Token);

        Assert.That(configurationManager.LastVersionDate, Is.Empty);
        Assert.That(await queryManager.GetLastBackupAsync(), Is.Null);
    }

    [Test]
    public async Task FullBackupFlag_CopiesUnchangedFileAgain()
    {
        WriteSourceFile("same.txt", "payload");
        await RunBackupAsync();

        await Task.Delay(1100);
        var before = CountFilesRecursive(backupDir);

        using var backupJob = CreateBackupJob(CreateStorage());
        backupJob.FullBackup = true;
        await backupJob.BackupAsync(CancellationToken.None);
        Assert.That(backupJob.FileErrorList, Is.Empty);

        var after = CountFilesRecursive(backupDir);
        Assert.That(after, Is.GreaterThan(before));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(2));
    }

    [Test]
    public async Task AddedAndRemovedFiles_AcrossIncrementals()
    {
        WriteSourceFile("stay.txt", "stay");
        WriteSourceFile("leave.txt", "leave");
        await RunBackupAsync();
        var version1 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        File.Delete(Path.Combine(sourceDir, "leave.txt"));
        WriteSourceFile("arrive.txt", "arrive");
        await RunBackupAsync();
        var version2 = await queryManager.GetLastBackupAsync();

        var dest1 = Path.Combine(restoreDir, "v1");
        var dest2 = Path.Combine(restoreDir, "v2");
        Directory.CreateDirectory(dest1);
        Directory.CreateDirectory(dest2);

        await RunRestoreAsync(int.Parse(version1.Id), dest1);
        await RunRestoreAsync(int.Parse(version2.Id), dest2);

        Assert.That(File.Exists(Path.Combine(dest1, "leave.txt")), Is.True);
        Assert.That(File.Exists(Path.Combine(dest1, "arrive.txt")), Is.False);
        Assert.That(File.Exists(Path.Combine(dest2, "leave.txt")), Is.False);
        Assert.That(File.Exists(Path.Combine(dest2, "arrive.txt")), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(dest2, "stay.txt")), Is.EqualTo("stay"));
    }

    [Test]
    [Category("Smoke")]
    public async Task DeletedFile_CreatesABackupThatCanBeRefreshedAndRestored()
    {
        WriteSourceFile("stay.txt", "stay");
        WriteSourceFile("leave.txt", "leave");
        await RunBackupAsync();
        var version1 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        File.Delete(Path.Combine(sourceDir, "leave.txt"));
        await RunBackupAsync();
        var version2 = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        await RunBackupAsync();
        var refreshed = await queryManager.GetLastBackupAsync();

        Assert.That(version2.Id, Is.Not.EqualTo(version1.Id));
        Assert.That(refreshed.Id, Is.EqualTo(version2.Id), "An unchanged source must not add another backup.");
        Assert.That(refreshed.CreationDate, Is.GreaterThan(version2.CreationDate));
        Assert.That((await queryManager.GetVersionByIdAsync(version1.Id)).CreationDate, Is.EqualTo(version1.CreationDate));

        await RunRestoreAsync(int.Parse(version1.Id), Path.Combine(restoreDir, "v1"));
        Assert.That(File.ReadAllText(Path.Combine(restoreDir, "v1", "leave.txt")), Is.EqualTo("leave"));

        await RunDeleteAsync(version1.Id);
        await RunRestoreAsync(int.Parse(version2.Id), Path.Combine(restoreDir, "v2"));
        Assert.That(File.ReadAllText(Path.Combine(restoreDir, "v2", "stay.txt")), Is.EqualTo("stay"));
        Assert.That(File.Exists(Path.Combine(restoreDir, "v2", "leave.txt")), Is.False);
    }

    [Test]
    public async Task DeletedEmptyFolder_CreatesABackup()
    {
        WriteSourceFile("stay.txt", "stay");
        var emptyFolder = Directory.CreateDirectory(Path.Combine(sourceDir, "empty"));
        await RunBackupAsync();

        await Task.Delay(1100);
        emptyFolder.Delete();
        await RunBackupAsync();

        Assert.That(queryManager.GetVersions(), Has.Count.EqualTo(2));
    }

    [Test]
    public async Task FilePutBackToAStoredState_CreatesABackupWithThatState()
    {
        var file = WriteSourceFile("report.txt", "old");
        File.SetLastWriteTime(file, new DateTime(2024, 1, 1, 12, 0, 0));
        await RunBackupAsync();

        await Task.Delay(1100);
        WriteSourceFile("report.txt", "changed");
        await RunBackupAsync();

        await Task.Delay(1100);
        WriteSourceFile("report.txt", "old");
        File.SetLastWriteTime(file, new DateTime(2024, 1, 1, 12, 0, 0));
        await RunBackupAsync();

        var last = await queryManager.GetLastBackupAsync();
        await RunRestoreAsync(int.Parse(last.Id), Path.Combine(restoreDir, "last"));
        Assert.That(File.ReadAllText(Path.Combine(restoreDir, "last", "report.txt")), Is.EqualTo("old"));
        Assert.That(queryManager.GetVersions(), Has.Count.EqualTo(3));
    }

    [Test]
    public async Task MissingFiles_CreateNoBackupWhenTheyMayOnlyBeUnreadable([Values] bool sourceIsEmpty)
    {
        WriteSourceFile("changed.txt", "first");
        WriteSourceFile("missing.txt", "missing");
        await RunBackupAsync();
        var before = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        File.Delete(Path.Combine(sourceDir, "missing.txt"));
        if (sourceIsEmpty)
        {
            File.Delete(Path.Combine(sourceDir, "changed.txt"));
        }
        else
        {
            WriteSourceFile("changed.txt", "cannot be copied");
        }

        using var backupJob = CreateBackupJob(new StorageMock(failAllCopies: true));
        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(backupJob.FileErrorList, Has.Count.EqualTo(sourceIsEmpty ? 0 : 1));
        Assert.That(queryManager.GetVersions().Select(version => version.Id), Is.EqualTo(new[] { before.Id }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MissingSource_FailsAndKeepsPreviousBackupUnchanged(bool withReadableUnchangedSource)
    {
        var otherSource = Path.Combine(rootDir, "other");
        Directory.CreateDirectory(otherSource);
        File.WriteAllText(Path.Combine(otherSource, "other.txt"), "other");
        var sources = withReadableUnchangedSource ? sourceDir + "|" + otherSource : sourceDir;
        WriteSourceFile("keep.txt", "keep");
        using (var firstJob = CreateBackupJob(CreateStorage()))
        {
            firstJob.SourceFolder = sources;
            await firstJob.BackupAsync(CancellationToken.None);
            Assert.That(firstJob.FileErrorList, Is.Empty);
        }

        var before = await queryManager.GetLastBackupAsync();
        var lastBackupDone = configurationManager.LastBackupDone;

        await Task.Delay(1100);
        Directory.Move(sourceDir, sourceDir + "-unplugged");
        using var backupJob = CreateBackupJob(CreateStorage());
        backupJob.SourceFolder = sources;
        var report = new JobReportStub();
        backupJob.AddObserver(report);
        await backupJob.BackupAsync(CancellationToken.None);

        var after = await queryManager.GetLastBackupAsync();
        Assert.That(report.ReportedStates[^1], Is.EqualTo(JobState.ERROR));
        Assert.That(backupJob.FileErrorList.Select(entry => entry.File.FileRoot), Is.EqualTo(new[] { sourceDir }));
        Assert.That(after.Id, Is.EqualTo(before.Id));
        Assert.That(after.CreationDate, Is.EqualTo(before.CreationDate));
        Assert.That(configurationManager.LastBackupDone, Is.EqualTo(lastBackupDone));
        Assert.That(configurationManager.LastVersionDate, Is.Empty);
        await RunRestoreAsync(int.Parse(after.Id), Path.Combine(restoreDir, "after"));
    }

    [Test]
    public async Task MissingSource_StillBacksUpNewFilesOfOtherSources()
    {
        var otherSource = Path.Combine(rootDir, "other");
        Directory.CreateDirectory(otherSource);
        File.WriteAllText(Path.Combine(otherSource, "other.txt"), "other");
        using var backupJob = CreateBackupJob(CreateStorage());
        backupJob.SourceFolder = Path.Combine(rootDir, "missing") + "|" + otherSource;
        var report = new JobReportStub();
        backupJob.AddObserver(report);

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(report.ReportedStates[^1], Is.EqualTo(JobState.ERROR));
        Assert.That(backupJob.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(await queryManager.GetLastBackupAsync(), Is.Not.Null);
        Assert.That(Directory.GetFiles(backupDir, "other.txt", SearchOption.AllDirectories), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task RefreshedBackup_KeepsTheDateOfItsFirstRun()
    {
        WriteSourceFile("keep.txt", "keep");
        await RunBackupAsync();
        var created = await queryManager.GetLastBackupAsync();
        Assert.That(created.ValidSince, Is.Null);

        for (var i = 0; i < 2; i++)
        {
            await Task.Delay(1100);
            await RunBackupAsync();
        }

        var refreshed = queryManager.GetVersions().Single();
        Assert.That(refreshed.CreationDate, Is.GreaterThan(created.CreationDate.AddSeconds(1)));
        Assert.That(refreshed.ValidSince, Is.EqualTo(created.CreationDate));
    }

    [TestCase("nothing", false)]
    [TestCase("empty folder left in the emptied source", false)]
    [TestCase("added", true)]
    [TestCase("changed", true)]
    [TestCase("deleted", true)]
    [TestCase("emptied source is removed", true)]
    [TestCase("other source is removed", false)]
    public async Task EmptiedSource_CreatesABackupOnlyForOtherChanges(string change, bool createsBackup)
    {
        var data = CreateDataSource();
        WriteSourceFile("a.txt", "a");
        WriteSourceFile("b.txt", "b");
        await RunBackupOfAsync(sourceDir, data);
        var before = await queryManager.GetLastBackupAsync();

        await Task.Delay(1100);
        File.Delete(Path.Combine(data, "photo.jpg"));
        string[] sources = [sourceDir, data];
        switch (change)
        {
            case "empty folder left in the emptied source":
                Directory.CreateDirectory(Path.Combine(data, "left"));
                break;
            case "added":
                WriteSourceFile("c.txt", "c");
                break;
            case "changed":
                WriteSourceFile("a.txt", "changed");
                break;
            case "deleted":
                File.Delete(Path.Combine(sourceDir, "b.txt"));
                break;
            case "emptied source is removed":
                sources = [sourceDir];
                break;
            case "other source is removed":
                // No source has any files, so nothing is stored.
                sources = [data];
                break;
        }

        await RunBackupOfAsync(sources);

        var last = await queryManager.GetLastBackupAsync();
        Assert.That(queryManager.GetVersions(), Has.Count.EqualTo(createsBackup ? 2 : 1));
        Assert.That(last.Id, createsBackup ? Is.Not.EqualTo(before.Id) : Is.EqualTo(before.Id));
        Assert.That(last.CreationDate, Is.GreaterThan(before.CreationDate));
        Assert.That(await CountPhotosAsync(before.Id), Is.EqualTo(1));
        Assert.That(await CountPhotosAsync(last.Id), Is.EqualTo(createsBackup ? 0 : 1));
    }

    [Test]
    public async Task RemovedSourceWithFiles_CreatesABackup()
    {
        var data = CreateDataSource();
        WriteSourceFile("a.txt", "a");
        await RunBackupOfAsync(sourceDir, data);

        await Task.Delay(1100);
        await RunBackupOfAsync(sourceDir);

        Assert.That(queryManager.GetVersions(), Has.Count.EqualTo(2));
        Assert.That(await CountPhotosAsync((await queryManager.GetLastBackupAsync()).Id), Is.Zero);
    }

    [Test]
    public async Task SourceThatNeverHadFiles_IsComparedAsUsual()
    {
        var data = CreateDataSource();
        File.Delete(Path.Combine(data, "photo.jpg"));
        WriteSourceFile("a.txt", "a");
        await RunBackupOfAsync(sourceDir, data);

        await Task.Delay(1100);
        await RunBackupOfAsync(sourceDir, data);
        Assert.That(queryManager.GetVersions(), Has.Count.EqualTo(1));

        await Task.Delay(1100);
        Directory.CreateDirectory(Path.Combine(data, "new"));
        await RunBackupOfAsync(sourceDir, data);
        Assert.That(queryManager.GetVersions(), Has.Count.EqualTo(2));
    }

    private string CreateDataSource()
    {
        var data = Directory.CreateDirectory(Path.Combine(rootDir, "data")).FullName;
        File.WriteAllText(Path.Combine(data, "photo.jpg"), "photo");
        return data;
    }

    private async Task<int> CountPhotosAsync(string versionId)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        return await versionQueryRepository.CountRestoreFilesByPathAsync(dbClient, int.Parse(versionId), @"\data\");
    }

    private async Task RunBackupOfAsync(params string[] sources)
    {
        using var backupJob = CreateBackupJob(CreateStorage());
        backupJob.SourceFolder = string.Join("|", sources);
        await backupJob.BackupAsync(CancellationToken.None);
        Assert.That(backupJob.FileErrorList, Is.Empty, "Backup reported file errors.");
    }

    private async Task RunBackupAsync(string password = null)
    {
        using var backupJob = CreateBackupJob(CreateStorage());
        backupJob.Password = password;
        await backupJob.BackupAsync(CancellationToken.None);
        Assert.That(backupJob.FileErrorList, Is.Empty, "Backup reported file errors.");
        Assert.That(await queryManager.GetLastBackupAsync(), Is.Not.Null, "Backup did not create a version.");
    }

    private async Task RunRestoreAsync(int version, string destination)
    {
        using var restoreJob = CreateRestoreJob(CreateStorage(), version, destination);
        await restoreJob.RestoreAsync(CancellationToken.None);
        Assert.That(restoreJob.FileErrorList, Is.Empty, "Restore reported file errors.");
    }

    private async Task RunDeleteAsync(string versionId)
    {
        using var deleteJob = new DeleteJob(
            CreateStorage(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository)
        {
            Version = versionId,
        };
        await deleteJob.DeleteAsync();
        Assert.That(deleteJob.FileErrorList, Is.Empty, "Delete reported file errors.");
    }

    private BackupJob CreateBackupJob(IStorageProvider storage)
    {
        return new BackupJob(
            storage,
            dbClientFactory,
            queryManager,
            configurationManager,
            fileCollectorServiceFactory,
            vssClient,
            versionQueryRepository,
            backupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "Lifecycle",
            Description = "",
        };
    }

    private RestoreJob CreateRestoreJob(
        IStorageProvider storage,
        int version,
        string destination,
        string password = null)
    {
        return new RestoreJob(
            storage,
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository)
        {
            Version = version,
            File = @"\",
            Destination = destination,
            FileOverwrite = FileOverwrite.Overwrite,
            Password = password,
        };
    }

    private IStorageProvider CreateStorage() => new FileSystemStorage(configurationManager);

    private string WriteSourceFile(string fileName, string content)
    {
        var path = Path.Combine(sourceDir, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static int CountFilesRecursive(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        return Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length;
    }
}
