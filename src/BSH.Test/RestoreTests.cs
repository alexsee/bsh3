// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Unit tests for <see cref="RestoreJob"/> using <see cref="StorageMock"/>.
/// Content round-trips against real storage live in Integration tests.
/// </summary>
public class RestoreTests
{
    private string databaseDirectory;
    private string defaultDestination;

    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private IVersionQueryRepository versionQueryRepository;

    [SetUp]
    public async Task Setup()
    {
        defaultDestination = Path.Combine(Path.GetTempPath(), "BSH.Test", "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(defaultDestination);

        databaseDirectory = Directory.CreateTempSubdirectory("bsh-test-restore-").FullName;
        dbClientFactory = await TestDatabase.CreateAsync(Path.Combine(databaseDirectory, "testdb.db"));

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();

        versionQueryRepository = new VersionQueryRepository();

        var storageFactory = new StorageFactory(configurationManager);
        queryManager = new QueryManager(dbClientFactory, configurationManager, storageFactory);
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(databaseDirectory);

        if (Directory.Exists(defaultDestination))
        {
            Directory.Delete(defaultDestination, recursive: true);
        }
    }

    [Test]
    public void TestFailMedium()
    {
        var storage = new StorageMock(failCheckMedium: true);
        using var restoreJob = CreateRestoreJob(storage);

        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await restoreJob.RestoreAsync(CancellationToken.None));
        Assert.That(storage.DisposeCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task TestRestoreRoutesByFileType()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "compressed.txt", TestPath.Native(@"\docs\"), 2, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "encrypted-long.txt", TestPath.Native(@"\docs\"), 6, "very-long-file-name");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\"));
        restoreJob.Password = "test123";

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(restoreJob.FileErrorList, Is.Empty);
        Assert.That(storage.DisposeCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageCompressedCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageEncryptedCalls, Is.EqualTo(1));

        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Is.EqualTo(versionDate + TestPath.Native(@"\docs\") + "plain.txt"));
        Assert.That(storage.CopiedFromStorageCompressedRemoteFiles[0], Is.EqualTo(versionDate + TestPath.Native(@"\docs\") + "compressed.txt"));
        Assert.That(storage.CopiedFromStorageEncryptedRemoteFiles[0], Is.EqualTo(Path.Combine(versionDate, "_LONGFILES_", "very-long-file-name")));
    }

    [TestCase(@"\docs\plain.txt")]
    [TestCase(@"docs\plain.txt")]
    public async Task TestRestoreSingleFileFilter(string file)
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "other.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(file));

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.Contain("plain.txt"));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.Not.Contain("other.txt"));
    }

    [TestCase(null)]
    [TestCase("")]
    public async Task TestRestoreWithoutSourceRestoresEverythingBelowRoot(string file)
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: file);

        Assert.DoesNotThrowAsync(async () => await restoreJob.RestoreAsync(CancellationToken.None));
        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task TestOverwriteDontCopySkipsExistingFile()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        // RestoreJob gates overwrite on File.Exists — only local touch needed for this path.
        var destination = CreateExistingDestinationFile("plain.txt");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"), overwrite: FileOverwrite.DontCopy);

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task TestOverwritePolicyCopiesWhenExistingFilePresent()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        var destination = CreateExistingDestinationFile("plain.txt");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"), overwrite: FileOverwrite.Overwrite);

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task TestOverwriteAskRespectsNoOverwriteDecision()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        var destination = CreateExistingDestinationFile("plain.txt");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"), overwrite: FileOverwrite.Ask);
        var observer = new JobReportStub { OverwriteResult = RequestOverwriteResult.NoOverwrite };
        restoreJob.AddObserver(observer);

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(observer.RequestOverwriteCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(0));
        Assert.That(File.ReadAllText(Path.Combine(destination, "plain.txt")), Is.EqualTo("existing"));
        Assert.That(observer.ReportedStates, Does.Contain(JobState.FINISHED));
    }

    [Test]
    public async Task TestOverwriteAskCancelDoesNotOverwriteExistingFile()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        var destination = CreateExistingDestinationFile("plain.txt");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"), overwrite: FileOverwrite.Ask);
        var observer = new JobReportStub { OverwriteResult = RequestOverwriteResult.None };
        restoreJob.AddObserver(observer);

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(observer.RequestOverwriteCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(0));
        Assert.That(File.ReadAllText(Path.Combine(destination, "plain.txt")), Is.EqualTo("existing"));
        Assert.That(observer.ReportedStates, Does.Contain(JobState.CANCELED));
        Assert.That(observer.ReportedStates, Does.Not.Contain(JobState.FINISHED));
    }

    [Test]
    public async Task TestOverwriteAskCancelStopsRestoreRatherThanContinuing()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", TestPath.Native(@"\docs\"), 1, "");

        var destination = Path.Combine(Path.GetTempPath(), "BSH.Test", "restore-cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "a.txt"), "existing-a");

        try
        {
            var storage = new StorageMock();
            using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"), overwrite: FileOverwrite.Ask);
            var observer = new JobReportStub { OverwriteResult = RequestOverwriteResult.None };
            restoreJob.AddObserver(observer);

            await restoreJob.RestoreAsync(CancellationToken.None);

            Assert.That(observer.RequestOverwriteCalls, Is.EqualTo(1), "Cancel should stop the restore instead of prompting for the next file.");
            Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(0));
            Assert.That(File.ReadAllText(Path.Combine(destination, "a.txt")), Is.EqualTo("existing-a"));
            Assert.That(File.Exists(Path.Combine(destination, "b.txt")), Is.False);
            Assert.That(observer.ReportedStates, Does.Contain(JobState.CANCELED));
        }
        finally
        {
            try { Directory.Delete(destination, true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task TestCancellationReportsCanceledState()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        using var cts = new CancellationTokenSource();
        var storage = new StorageMock(cancelOnCopy: cts);
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\"));
        var observer = new JobReportStub();
        restoreJob.AddObserver(observer);

        await restoreJob.RestoreAsync(cts.Token);

        Assert.That(observer.ReportedStates, Does.Contain(JobState.CANCELED));
        Assert.That(observer.ReportedStates, Does.Not.Contain(JobState.FINISHED));
        Assert.That(storage.DisposeCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task TestRestoreCollectsFileErrorsAndContinues()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "fails.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "ok.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock(throwOnRemoteContaining: "fails.txt");
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\"));
        var observer = new JobReportStub();
        restoreJob.AddObserver(observer);

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(restoreJob.FileErrorList.Count, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.Contain("ok.txt"));
        Assert.That(observer.ReportedStates, Does.Contain(JobState.ERROR));
    }

    [Test]
    public async Task TestRestoreIncrementalVersionsUseLinkedFilePackages()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);

        // Same logical file; version 2 links a newer fileversion package written in version 2.
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "doc.txt", TestPath.Native(@"\docs\"), 1, "");
        await dbClientFactory.ExecuteNonQueryAsync(
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename, fileFolder) VALUES " +
            "(2, 1, 1, '', '2021-01-02 00:00:00', '2021-01-01 00:00:00', 456, 2, 1, '', (SELECT versionDate FROM versiontable WHERE versionID = 2))");
        await dbClientFactory.ExecuteNonQueryAsync(
            "INSERT INTO filelink (fileversionID, versionID) VALUES (2, 2)");

        var storage = new StorageMock();

        using var restoreV1 = CreateRestoreJob(storage, version: 1, file: TestPath.Native(@"\"));
        await restoreV1.RestoreAsync(CancellationToken.None);

        using var restoreV2 = CreateRestoreJob(storage, version: 2, file: TestPath.Native(@"\"), overwrite: FileOverwrite.Overwrite);
        await restoreV2.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(2));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Is.EqualTo(versionDate1 + TestPath.Native(@"\docs\") + "doc.txt"));
        Assert.That(storage.CopiedFromStorageRemoteFiles[1], Is.EqualTo(versionDate2 + TestPath.Native(@"\docs\") + "doc.txt"));
    }

    [Test]
    public async Task Restore_EmptyFoldersAreCreatedAtDestination()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\docs\empty\"));

        var destination = Path.Combine(Path.GetTempPath(), "BSH.Test", "restore-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);

        try
        {
            var storage = new StorageMock();
            using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"));
            await restoreJob.RestoreAsync(CancellationToken.None);

            Assert.That(Directory.Exists(Path.Combine(destination, "empty")), Is.True);
        }
        finally
        {
            try { Directory.Delete(destination, true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task Restore_FtpFileTypesRouteToCorrectCopyApis()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 3, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "zip.txt", TestPath.Native(@"\docs\"), 4, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "enc.txt", TestPath.Native(@"\docs\"), 5, "");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\"));
        restoreJob.Password = "test123";
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageCompressedCalls, Is.EqualTo(1));
        Assert.That(storage.CopyFileFromStorageEncryptedCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task Restore_FolderPathFilterRestoresOnlyMatchingSubtree()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "in.txt", TestPath.Native(@"\docs\sub\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "out.txt", TestPath.Native(@"\other\"), 1, "");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\docs\"));
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.Contain("in.txt"));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.Not.Contain("out.txt"));
    }

    [TestCase(@"\my_app\", @"\my-app\")]
    [TestCase(@"\100%\", @"\100 photos\")]
    public async Task Restore_FolderPathFilterMatchesWildcardCharactersLiterally(string selected, string sibling)
    {
        selected = TestPath.Native(selected);
        sibling = TestPath.Native(sibling);

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "in.txt", selected + TestPath.Native(@"sub\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "out.txt", sibling + TestPath.Native(@"sub\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, selected + TestPath.Native(@"empty-in\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 2, 1, sibling + TestPath.Native(@"empty-out\"));

        var storage = new StorageMock();
        // Folder names are matched without regard to case, except on Linux.
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.WithOtherCase(selected));
        var observer = new JobReportStub();
        restoreJob.AddObserver(observer);
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopiedFromStorageRemoteFiles, Has.Count.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.Contain("in.txt"));
        Assert.That(observer.ReportedProgress.Max(progress => progress.Total), Is.EqualTo(1));

        var restoredFolders = Directory.GetDirectories(defaultDestination, "*", SearchOption.AllDirectories);
        Assert.That(restoredFolders, Has.Some.EndsWith("empty-in"));
        Assert.That(restoredFolders, Has.None.EndsWith("empty-out"));
    }

    [Test]
    public async Task Restore_SelectedFolderStoredWithoutTrailingSeparatorIsCreated()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\docs\empty"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 2, 1, TestPath.Native(@"\docs\empty-other"));

        using var restoreJob = CreateRestoreJob(new StorageMock(), file: TestPath.Native(@"\docs\empty\"));
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(Directory.GetDirectories(defaultDestination).Select(Path.GetFileName), Is.EqualTo(new[] { "empty" }));
    }

    [Test]
    public async Task Restore_OverwriteAsk_OverwriteAllAppliesToSubsequentFiles()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", TestPath.Native(@"\docs\"), 1, "");

        var destination = Path.Combine(Path.GetTempPath(), "BSH.Test", "restore-ask-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "a.txt"), "existing-a");
        File.WriteAllText(Path.Combine(destination, "b.txt"), "existing-b");

        try
        {
            var storage = new StorageMock();
            using var restoreJob = CreateRestoreJob(storage, destination: destination, file: TestPath.Native(@"\"), overwrite: FileOverwrite.Ask);
            var observer = new JobReportStub { OverwriteResult = RequestOverwriteResult.OverwriteAll };
            restoreJob.AddObserver(observer);

            await restoreJob.RestoreAsync(CancellationToken.None);

            Assert.That(observer.RequestOverwriteCalls, Is.EqualTo(1), "OverwriteAll should not re-prompt.");
            Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(2));
        }
        finally
        {
            try { Directory.Delete(destination, true); } catch { /* ignore */ }
        }
    }

    [Test]
    public async Task Restore_SharedPackageFromEarlierVersionUsesOriginalPackageDate()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "shared.txt", TestPath.Native(@"\docs\"), 1, "");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, version: 2, file: TestPath.Native(@"\"));
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Is.EqualTo(versionDate1 + TestPath.Native(@"\docs\") + "shared.txt"));
    }

    [Test]
    public async Task Restore_LongFileNameUsesLongFilesDirectory()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "very-long-name.txt", TestPath.Native(@"\docs\"), 1, "stored-long-id");

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\"));
        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopyFileFromStorageCalls, Is.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Is.EqualTo(versionDate + TestPath.Native("\\_LONGFILES_\\stored-long-id")));
    }

    [Test]
    public async Task Restore_ToOriginalLocationSkipsFilesOfSameNamedSources()
    {
        // #787: two sources named "Photos" share the stored root \Photos\, so the
        // original location of their files can't be told apart.
        const string versionDate = "01-01-2021 00-00-00";
        var firstPhotos = Path.Combine(defaultDestination, "a", "Photos");
        var secondPhotos = Path.Combine(defaultDestination, "b", "Photos");
        var documents = Path.Combine(defaultDestination, "c", "Docs");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate, $"{firstPhotos}|{secondPhotos}|{documents}");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "photo.jpg", TestPath.Native(@"\Photos\RAW\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "letter.txt", TestPath.Native(@"\Docs\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\Photos\Empty\"));

        var storage = new StorageMock();
        using var restoreJob = CreateRestoreJob(storage, file: TestPath.Native(@"\"));
        restoreJob.Destination = "";
        var observer = new JobReportStub();
        restoreJob.AddObserver(observer);

        await restoreJob.RestoreAsync(CancellationToken.None);

        Assert.That(storage.CopiedFromStorageRemoteFiles, Is.EqualTo(new[] { versionDate + TestPath.Native(@"\Docs\letter.txt") }));
        Assert.That(restoreJob.FileErrorList.Select(entry => entry.File.FilePath + entry.File.FileName),
            Is.EqualTo(new[] { TestPath.Native(@"\Photos\RAW\photo.jpg"), TestPath.Native(@"\Photos\Empty\") }));
        Assert.That(restoreJob.FileErrorList.Select(entry => entry.Exception), Is.All.TypeOf<AmbiguousRestoreLocationException>());
        Assert.That(Directory.Exists(Path.Combine(firstPhotos, "RAW")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(secondPhotos, "RAW")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(firstPhotos, "Empty")), Is.False);
        Assert.That(observer.ReportedStates, Does.Contain(JobState.ERROR));
    }

    private RestoreJob CreateRestoreJob(
        IStorageProvider storage,
        int version = 1,
        string destination = null,
        string file = @"\",
        FileOverwrite overwrite = FileOverwrite.Overwrite)
    {
        return new RestoreJob(
            storage,
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository)
        {
            Version = version,
            File = TestPath.Native(file),
            Destination = destination ?? defaultDestination,
            FileOverwrite = overwrite,
        };
    }

    /// <summary>
    /// Creates a real destination file only where RestoreJob checks File.Exists for overwrite policy.
    /// </summary>
    private string CreateExistingDestinationFile(string fileName)
    {
        var destination = defaultDestination;
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, fileName), "existing");
        return destination;
    }
}
