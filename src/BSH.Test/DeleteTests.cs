// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

public class DeleteTests
{
    private string databaseDirectory;
    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private IVersionQueryRepository versionQueryRepository;
    private IBackupMutationRepository backupMutationRepository;

    [SetUp]
    public async Task Setup()
    {
        databaseDirectory = Directory.CreateTempSubdirectory("bsh-test-delete-").FullName;
        dbClientFactory = await TestDatabase.CreateAsync(Path.Combine(databaseDirectory, "testdb.db"));

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();

        versionQueryRepository = new VersionQueryRepository();
        backupMutationRepository = new BackupMutationRepository(dbClientFactory);

        var storageFactory = new StorageFactory(configurationManager);
        queryManager = new QueryManager(dbClientFactory, configurationManager, storageFactory);
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(databaseDirectory);
    }

    [Test]
    public void TestFailMedium()
    {
        var storage = new StorageMock(failCheckMedium: true);
        using var deleteJob = CreateDeleteJob(storage, "1");

        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await deleteJob.DeleteAsync());
    }

    [Test]
    public void TestInvalidVersionIdThrowsArgumentException()
    {
        var storage = new StorageMock();
        using var deleteJob = CreateDeleteJob(storage, "not-a-version");

        Assert.ThrowsAsync<ArgumentException>(async () => await deleteJob.DeleteAsync());
    }

    [Test]
    public async Task TestDeleteRoutesByFileTypeAndUpdatesMetadata()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "compressed.txt", TestPath.Native(@"\docs\"), 2, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "encrypted-long.txt", TestPath.Native(@"\docs\"), 6, "very-long-file-name");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteJob(storage, "1");

        await deleteJob.DeleteAsync();

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedCompressed, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedEncrypted, Has.Count.EqualTo(1));

        Assert.That(storage.DeletedPlain[0], Is.EqualTo(Path.Combine(versionDate + TestPath.Native(@"\docs\"), "plain.txt")));
        Assert.That(storage.DeletedCompressed[0], Is.EqualTo(Path.Combine(versionDate + TestPath.Native(@"\docs\"), "compressed.txt")));
        Assert.That(storage.DeletedEncrypted[0], Is.EqualTo(Path.Combine(versionDate, "_LONGFILES_", "very-long-file-name")));

        var version = await queryManager.GetLastBackupAsync();
        Assert.That(version, Is.Null);
        Assert.That(configurationManager.OldBackupPrevent, Is.EqualTo("1"));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable WHERE versionID = 1")), Is.EqualTo(1));
    }

    [Test]
    public async Task TestDeleteCollectsFileErrorsAndContinues()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock(throwOnDelete: true);
        using var deleteJob = CreateDeleteJob(storage, "1");

        await deleteJob.DeleteAsync();

        Assert.That(deleteJob.FileErrorList.Count, Is.EqualTo(1));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable WHERE versionID = 1")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 1")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileStatus FROM fileversiontable")), Is.EqualTo(0));
    }

    [TestCase(null)]
    [TestCase(1)]
    public async Task DeleteSingle_KeepsAFileThatCannotBeDeletedUntilALaterDeletion(int? versionId)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");
        IReadOnlyList<int> versionIds = versionId is { } id ? [id] : null;

        using (var failingJob = CreateDeleteSingleJob(new StorageMock(throwOnDelete: true)))
        {
            await failingJob.DeleteSingleAsync("plain.txt", TestPath.Native(@"\docs\"), versionIds);
            Assert.That(failingJob.FileErrorList, Has.Count.EqualTo(1));
        }

        var remaining = (await queryManager.GetFilesByVersionAsync("1", TestPath.Native(@"\docs\"))).Single();
        Assert.That(remaining.FileStatus, Is.EqualTo("0"));

        using var job = CreateDeleteSingleJob(new StorageMock());
        await job.DeleteSingleAsync("plain.txt", TestPath.Native(@"\docs\"), versionIds);

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.Zero);
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.Zero);
    }

    [TestCase(1, "stored-long-id.txt")]
    [TestCase(1, "")]
    [TestCase(2, "stored-long-id.txt")]
    [TestCase(2, "")]
    [TestCase(6, "stored-long-id.txt")]
    [TestCase(6, "")]
    public async Task DeletionFindsLongFilesOfABackupImportedOverFtp(int localFileType, string longFileName)
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "file.txt", TestPath.Native(@"\docs\"), localFileType, longFileName);
        await BackupDatabaseImport.ConvertFileTypesForFtpImportAsync(dbClientFactory);

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("file.txt", TestPath.Native(@"\docs\"));

        var expected = longFileName == ""
            ? versionDate + TestPath.Native(@"\docs\file.txt")
            : Path.Combine(versionDate, "_LONGFILES_", longFileName);
        Assert.That(
            storage.DeletedPlain.Concat(storage.DeletedCompressed).Concat(storage.DeletedEncrypted),
            Is.EqualTo(new[] { expected }));
    }

    [Test]
    public async Task TestDeleteSingleUsesLongFileDirectoryForEncryptedLongFiles()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "encrypted-long.txt", TestPath.Native(@"\docs\"), 6, "very-long-file-name");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("encrypted-long.txt", TestPath.Native(@"\docs\"));

        Assert.That(storage.DeletedEncrypted, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedEncrypted[0], Is.EqualTo(Path.Combine(versionDate, "_LONGFILES_", "very-long-file-name")));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(0));
    }

    [Test]
    public async Task TestDeleteSingleFromSelectedVersionsKeepsSharedStorageWhenOtherLinksRemain()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 3, "03-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2, 3], "report.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("report.txt", TestPath.Native(@"\docs\"), [2, 3]);

        Assert.That(storage.DeletedPlain, Is.Empty);

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionID = 1")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionID FROM filelink WHERE fileversionID = 1")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(1));
    }

    [Test]
    public async Task TestDeleteSingleFromSelectedVersionsDeletesStorageWhenLastLinksRemoved()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "report.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("report.txt", TestPath.Native(@"\docs\"), [1, 2]);

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedPlain[0], Is.EqualTo(Path.Combine("01-01-2021 00-00-00" + TestPath.Native(@"\docs\"), "report.txt")));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(0));
    }

    [Test]
    public async Task TestDeleteSingleFromSelectedVersionsOnlyRemovesUniqueContentVersions()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 3, "03-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "report.txt", TestPath.Native(@"\docs\"), 1, "");
        await SeedSharedFileAsync(1, 2, [2, 3], "report.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("report.txt", TestPath.Native(@"\docs\"), [2, 3]);

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedPlain[0], Is.EqualTo(Path.Combine("02-01-2021 00-00-00" + TestPath.Native(@"\docs\"), "report.txt")));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileversionID FROM filelink")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(1));
    }

    [Test]
    public async Task TestDeleteSingleFolderFilterRespectsSelectedVersions()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await SeedSharedFileAsync(2, 2, [1, 2], "b.txt", TestPath.Native(@"\docs\sub\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync(string.Empty, TestPath.Native(@"\docs\"), [2]);

        Assert.That(storage.DeletedPlain, Is.Empty);

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 2")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 1")), Is.EqualTo(2));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(2));
    }

    [Test]
    public void TestVersionSelectionSelectsLastNAndSinceDate()
    {
        var versions = new List<VersionDetails>
        {
            new() { Id = "1", CreationDate = new DateTime(2021, 1, 1) },
            new() { Id = "2", CreationDate = new DateTime(2021, 1, 10) },
            new() { Id = "3", CreationDate = new DateTime(2021, 1, 20) },
        };

        Assert.That(VersionSelection.SelectLastN(versions, 2), Is.EqualTo(new[] { 3, 2 }));
        Assert.That(VersionSelection.SelectSinceDate(versions, new DateTime(2021, 1, 10)), Is.EqualTo(new[] { 2, 3 }));
        Assert.That(VersionSelection.SelectLastN(versions, 0), Is.Empty);
        Assert.That(VersionSelection.SelectLastN(null!, 2), Is.Empty);
    }

    [Test]
    public void TestDeleteSingleScopeResolvesAllLastNLastDaysAndSelected()
    {
        var versions = new List<VersionDetails>
        {
            new() { Id = "1", CreationDate = new DateTime(2021, 1, 1) },
            new() { Id = "2", CreationDate = new DateTime(2021, 1, 10) },
            new() { Id = "3", CreationDate = new DateTime(2021, 1, 20) },
        };
        var now = new DateTime(2021, 1, 20, 12, 0, 0);

        var all = DeleteSingleScope.Resolve(DeleteSingleScopeMode.AllVersions, versions, 2, 5, Array.Empty<string>(), now);
        Assert.That(all.DeleteFromAllVersions, Is.True);
        Assert.That(all.HasTargetVersions, Is.True);

        var lastN = DeleteSingleScope.Resolve(DeleteSingleScopeMode.LastN, versions, 2, 5, Array.Empty<string>(), now);
        Assert.That(lastN.VersionIds, Is.EqualTo(new[] { 3, 2 }));

        var lastDays = DeleteSingleScope.Resolve(DeleteSingleScopeMode.LastDays, versions, 2, 11, Array.Empty<string>(), now);
        Assert.That(lastDays.VersionIds, Is.EqualTo(new[] { 2, 3 }));

        var selected = DeleteSingleScope.Resolve(DeleteSingleScopeMode.SelectedVersions, versions, 2, 5, ["1", "bogus", "3"], now);
        Assert.That(selected.VersionIds, Is.EqualTo(new[] { 1, 3 }));

        var none = DeleteSingleScope.Resolve(DeleteSingleScopeMode.SelectedVersions, versions, 2, 5, Array.Empty<string>(), now);
        Assert.That(none.HasTargetVersions, Is.False);
    }

    [Test]
    public async Task TestDeleteSingleCandidateVersionsPrefersAvailableVersionsForFiles()
    {
        var allVersions = new List<VersionDetails>
        {
            new() { Id = "1", CreationDate = new DateTime(2021, 1, 1) },
            new() { Id = "2", CreationDate = new DateTime(2021, 1, 10) },
        };
        var available = new List<AvailableFileVersion>
        {
            new(new VersionDetails { Id = "2", CreationDate = new DateTime(2021, 1, 10) }, new DateTime(2021, 1, 9)),
        };
        var queryManager = new CandidateQueryManager(new FileDetails { AvailableVersions = available });

        var forFile = await DeleteSingleCandidateVersions.ResolveAsync(queryManager, allVersions, "2", "a.txt", TestPath.Native(@"\docs\"), isFile: true);
        Assert.That(forFile.Select(v => v.Id), Is.EqualTo(new[] { "2" }));

        var forFolder = await DeleteSingleCandidateVersions.ResolveAsync(queryManager, allVersions, "2", "", TestPath.Native(@"\docs\"), isFile: false);
        Assert.That(forFolder.Select(v => v.Id), Is.EqualTo(new[] { "1", "2" }));
    }

    [Test]
    public async Task DeleteVersion_DoesNotRemovePackagesStillLinkedByLaterVersions()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);

        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "shared.txt", TestPath.Native(@"\docs\"), 1, "");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");

        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 2, "only-v2.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteJob(storage, "1");
        await deleteJob.DeleteAsync();

        Assert.That(storage.DeletedPlain, Is.Empty, "Shared package must remain for version 2 restores.");

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable WHERE fileversionID = 1")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 1")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 2")), Is.EqualTo(2));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable WHERE versionID = 1")), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteVersion_RemovesOnlyPackagesUniqueToThatVersion()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);

        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "shared.txt", TestPath.Native(@"\docs\"), 1, "");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 2, "only-v2.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteJob(storage, "2");
        await deleteJob.DeleteAsync();

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedPlain[0], Does.Contain("only-v2.txt"));
        Assert.That(storage.DeletedPlain[0], Does.Not.Contain("shared.txt"));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 1")), Is.EqualTo(1));
    }

    [TestCase(StorageProviderKind.LocalFileSystem)]
    [TestCase(StorageProviderKind.Ftp)]
    public async Task DeleteVersion_CleansOrphanedStorageDirectory(StorageProviderKind storageKind)
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 2, "other.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock { Kind = storageKind };
        using var deleteJob = CreateDeleteJob(storage, "1");
        await deleteJob.DeleteAsync();

        Assert.That(storage.DeletedDirectories, Is.EqualTo(new[] { versionDate }));
        Assert.That(storage.UploadDatabaseFileCalls, Is.EqualTo(1));
    }

    [Test]
    public void DeleteSingle_FailsWhenMediumUnavailable()
    {
        var storage = new StorageMock(failCheckMedium: true);
        using var deleteJob = CreateDeleteSingleJob(storage);

        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await deleteJob.DeleteSingleAsync("a.txt", TestPath.Native(@"\docs\")));
    }

    [Test]
    [Category("Smoke")]
    public async Task DeleteCancellationKeepsUnprocessedFileAndItsMetadata(
        [Values] bool entireBackup,
        [Values] bool cancelDuringProgress)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", TestPath.Native(@"\docs\"), 1, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new StorageMock
        {
            OnPlainDelete = cancelDuringProgress ? null : cancellation.Cancel
        };
        var reportedFiles = 0;
        var report = new JobReportStub
        {
            OnReportFileProgress = _ =>
            {
                if (cancelDuringProgress && ++reportedFiles == 2)
                {
                    cancellation.Cancel();
                }
            }
        };

        if (entireBackup)
        {
            using var job = CreateDeleteJob(storage, "1");
            job.AddObserver(report);
            await job.DeleteAsync(cancellation.Token);
        }
        else
        {
            using var job = CreateDeleteSingleJob(storage);
            job.AddObserver(report);
            await job.DeleteSingleAsync(string.Empty, TestPath.Native(@"\docs\"), [], cancellation.Token);
        }

        Assert.That(report.ReportedStates.Last(), Is.EqualTo(JobState.CANCELED));
        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        var deletedVersionId = Path.GetFileName(storage.DeletedPlain[0]) == "a.txt" ? 1 : 2;
        using var dbClient = dbClientFactory.CreateDbClient();
        var remainingFileVersion = await dbClient.ExecuteScalarAsync("SELECT GROUP_CONCAT(fileversionID) FROM fileversiontable");
        var remainingFileLink = await dbClient.ExecuteScalarAsync("SELECT GROUP_CONCAT(fileversionID) FROM filelink");
        var versionStatus = Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable"));
        Assert.Multiple(() =>
        {
            Assert.That(remainingFileVersion, Is.EqualTo((3 - deletedVersionId).ToString()));
            Assert.That(remainingFileLink, Is.EqualTo((3 - deletedVersionId).ToString()));
            Assert.That(versionStatus, Is.EqualTo(0));
        });
    }

    [Test]
    [Category("Smoke")]
    public async Task FilesBeingDeletedAreNotReusedByNewBackups([Values] bool entireBackup)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "c.txt", TestPath.Native(@"\docs\"), 1, "");

        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileStatus = 0 WHERE fileversionID = 3");

        var reusableDuringDelete = new List<long>();
        using var cancellation = new CancellationTokenSource();
        var storage = new StorageMock
        {
            OnPlainDelete = () =>
            {
                reusableDuringDelete.AddRange(GetReusableFileVersionsAsync().GetAwaiter().GetResult());
                cancellation.Cancel();
            }
        };

        if (entireBackup)
        {
            using var job = CreateDeleteJob(storage, "1");
            await job.DeleteAsync(cancellation.Token);
        }
        else
        {
            using var job = CreateDeleteSingleJob(storage);
            await job.DeleteSingleAsync(string.Empty, TestPath.Native(@"\docs\"), null, cancellation.Token);
        }

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(reusableDuringDelete, Is.Empty);

        if (entireBackup)
        {
            Assert.That(await GetReusableFileVersionsAsync(), Is.Empty);
            return;
        }

        var deletedFileVersion = Path.GetFileName(storage.DeletedPlain[0].Replace('\\', '/')) switch
        {
            "a.txt" => 1L,
            "b.txt" => 2L,
            _ => 3L
        };
        Assert.That(await GetReusableFileVersionsAsync(), Is.EqualTo(new[] { 1L, 2L }.Where(id => id != deletedFileVersion)));
    }

    [Test]
    [Category("Smoke")]
    public async Task FilesOfAnUnfinishedBackupAreMarkedBeforeItsFolderIsDeleted()
    {
        const string unfinishedDate = "02-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, unfinishedDate, versionStatus: 2);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 2, "a.txt", TestPath.Native(@"\docs\"), 1, "");

        var statusDuringDelete = new List<int>();
        var storage = new StorageMock
        {
            OnDeleteDirectory = directory =>
            {
                if (directory != unfinishedDate)
                {
                    return;
                }

                using var dbClient = dbClientFactory.CreateDbClient();
                var status = dbClient.ExecuteScalarAsync("SELECT fileStatus FROM fileversiontable WHERE fileversionID = 1").GetAwaiter().GetResult();
                statusDuringDelete.Add(Convert.ToInt32(status));
            }
        };

        using var job = CreateDeleteJob(storage, "1");
        await job.DeleteAsync();

        Assert.That(statusDuringDelete, Is.EqualTo(new[] { 0 }));
    }

    [Test]
    [Category("Smoke")]
    public async Task CancelAfterAFailedFile_OnlyMakesUntouchedFilesUsableAgain([Values] bool entireBackup)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "c.txt", TestPath.Native(@"\docs\"), 1, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new StorageMock(throwOnDelete: true) { OnPlainDelete = cancellation.Cancel };
        string failedFile;
        if (entireBackup)
        {
            using var job = CreateDeleteJob(storage, "1");
            await job.DeleteAsync(cancellation.Token);
            failedFile = job.FileErrorList.Single().File.FileName;
        }
        else
        {
            using var job = CreateDeleteSingleJob(storage);
            await job.DeleteSingleAsync(string.Empty, TestPath.Native(@"\docs\"), null, cancellation.Token);
            failedFile = job.FileErrorList.Single().File.FileName;
        }

        var failedFileVersion = failedFile[0] - 'a' + 1L;
        Assert.That(await GetReusableFileVersionsAsync(), Is.EqualTo(new[] { 1L, 2L, 3L }.Where(id => id != failedFileVersion)));
    }

    private async Task<List<long>> GetReusableFileVersionsAsync()
    {
        var reusable = new List<long>();
        using var dbClient = dbClientFactory.CreateDbClient();
        for (var fileId = 1; fileId <= 3; fileId++)
        {
            var match = await backupMutationRepository.GetMatchingFileVersionIdAsync(dbClient, fileId, 123, new DateTime(2021, 1, 1));
            if (match is { } fileVersionId)
            {
                reusable.Add(fileVersionId);
            }
        }

        return reusable;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DeleteCancellationDuringDatabaseUploadKeepsCommittedOutcome(bool entireBackup)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "shared.txt", TestPath.Native(@"\docs\"), 1, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new StorageMock { OnUploadDatabaseFile = cancellation.Cancel };
        var report = new JobReportStub();
        if (entireBackup)
        {
            using var job = CreateDeleteJob(storage, "1");
            job.AddObserver(report);
            await job.DeleteAsync(cancellation.Token);
        }
        else
        {
            using var job = CreateDeleteSingleJob(storage);
            job.AddObserver(report);
            await job.DeleteSingleAsync("shared.txt", TestPath.Native(@"\docs\"), [1], cancellation.Token);
        }

        Assert.That(cancellation.IsCancellationRequested, Is.True);
        Assert.That(report.ReportedStates.Last(), Is.EqualTo(JobState.FINISHED));
        using var dbClient = dbClientFactory.CreateDbClient();
        var remainingLink = await dbClient.ExecuteScalarAsync("SELECT versionID FROM filelink WHERE fileversionID = 1");
        Assert.That(Convert.ToInt32(remainingLink), Is.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Category("Smoke")]
    public async Task DeleteVersion_CanceledDuringFinalPayloadOnlyKeepsABackupThatCanBeMarked(bool failDelete)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "shared.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "unique.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\docs\empty\"));

        using var cancellation = new CancellationTokenSource();
        var storage = new StorageMock(throwOnDelete: failDelete) { OnPlainDelete = cancellation.Cancel };
        using var job = CreateDeleteJob(storage, "1");
        await job.DeleteAsync(cancellation.Token);

        using var dbClient = dbClientFactory.CreateDbClient();
        var status = await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable WHERE versionID = 1");
        var sharedLinks = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionID = 1");
        var uniqueLinks = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionID = 2");
        var folderLinks = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE versionID = 1");

        Assert.Multiple(() =>
        {
            Assert.That(Convert.ToInt32(status), Is.EqualTo(failDelete ? 0 : 1));
            Assert.That(Convert.ToInt32(sharedLinks), Is.EqualTo(failDelete ? 2 : 1));
            Assert.That(Convert.ToInt32(uniqueLinks), Is.EqualTo(failDelete ? 1 : 0));
            Assert.That(Convert.ToInt32(folderLinks), Is.EqualTo(failDelete ? 1 : 0));
        });
    }

    [Test]
    public async Task DeleteSelectionFindsVersionsForEachFileAndLiteralFolder()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 3, "03-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await SeedSharedFileAsync(2, 2, [1, 2], "b.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 2, "child.txt", TestPath.Native(@"\docs_100%\child\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\docs_100%"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 2, 3, TestPath.Native(@"\docsX100x\empty\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 3, 3, TestPath.Native(@"\docs_100%-other\empty\"));

        var versions = await queryManager.GetAvailableVersionsForDeleteAsync([
            new("a.txt", TestPath.Native(@"\docs\")), new("b.txt", TestPath.Native(@"\docs\")), new(null, TestPath.WithOtherCase(TestPath.Native(@"\docs_100%")))]);

        Assert.That(versions.Select(items => items.Select(item => item.Id).ToArray()),
            Is.EqualTo(new[] { new[] { "1" }, new[] { "2", "1" }, new[] { "2", "1" } }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DeleteSingle_FolderRemovesOnlyMatchingContentAndEmptyFolderLinks(bool allVersions)
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "remove.txt", TestPath.Native(@"\docs_100%\child\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "keep.txt", TestPath.Native(@"\docsX100x\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\docs_100%"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 2, TestPath.Native(@"\docs_100%\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 2, 1, TestPath.Native(@"\docs_100%\child\empty\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 3, 1, TestPath.Native(@"\docs_100%-other\empty\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 4, 1, TestPath.Native(@"\docsX100x\empty\"));

        var storage = new StorageMock();
        using var job = CreateDeleteSingleJob(storage);
        await job.DeleteSingleAsync(string.Empty, TestPath.WithOtherCase(TestPath.Native(@"\docs_100%")), allVersions ? null : [1]);

        using var dbClient = dbClientFactory.CreateDbClient();
        var selectedFolders = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE folderid IN (1, 2) AND versionid = 1");
        var otherFolders = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE folderid IN (3, 4)");
        var otherVersion = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE folderid = 1 AND versionid = 2");
        var orphanedFolders = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM foldertable WHERE id NOT IN (SELECT folderid FROM folderlink)");
        var selectedFile = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionid = 1 AND versionid = 1");
        var otherFile = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionid = 2");
        Assert.Multiple(() =>
        {
            Assert.That(Convert.ToInt32(selectedFolders), Is.Zero);
            Assert.That(Convert.ToInt32(otherFolders), Is.EqualTo(2));
            Assert.That(Convert.ToInt32(otherVersion), Is.EqualTo(allVersions ? 0 : 1));
            Assert.That(Convert.ToInt32(orphanedFolders), Is.Zero);
            Assert.That(Convert.ToInt32(selectedFile), Is.Zero);
            Assert.That(Convert.ToInt32(otherFile), Is.EqualTo(1));
            Assert.That(storage.DeletedPlain, Has.Count.EqualTo(allVersions ? 1 : 0));
        });
    }

    [Test]
    public async Task DeleteSingle_EmptyFolderPathDoesNotDeleteTheBackupRoot()
    {
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "keep.txt", TestPath.Native(@"\docs\"), 1, "");

        var storage = new StorageMock();
        using var job = CreateDeleteSingleJob(storage);
        Assert.ThrowsAsync<ArgumentException>(() => job.DeleteSingleAsync(string.Empty, string.Empty));

        Assert.That(storage.DeletedPlain, Is.Empty);
        using var dbClient = dbClientFactory.CreateDbClient();
        var remainingFiles = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink");
        Assert.That(Convert.ToInt32(remainingFiles), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteSingle_PathFilterDeletesAllFilesUnderPath()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", TestPath.Native(@"\docs\"), 2, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "keep.txt", TestPath.Native(@"\other\"), 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);
        await deleteJob.DeleteSingleAsync(fileFilter: "", pathFilter: TestPath.Native(@"\docs\"));

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedCompressed, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedPlain[0], Does.Contain("a.txt"));
        Assert.That(storage.DeletedCompressed[0], Does.Contain("b.txt"));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable WHERE fileName = 'keep.txt'")), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteSingle_PlainAndCompressedRouting()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "zip.txt", TestPath.Native(@"\docs\"), 2, "");

        var storage = new StorageMock();
        using var plainDeleteJob = CreateDeleteSingleJob(storage);
        await plainDeleteJob.DeleteSingleAsync("plain.txt", TestPath.Native(@"\docs\"));

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedCompressed, Is.Empty);

        using var zipDeleteJob = CreateDeleteSingleJob(storage);
        await zipDeleteJob.DeleteSingleAsync("zip.txt", TestPath.Native(@"\docs\"));
        Assert.That(storage.DeletedCompressed, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeleteVersion_RemovesFolderMetadataForDeletedVersionOnly()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", TestPath.Native(@"\docs\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, TestPath.Native(@"\docs\empty\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 2, TestPath.Native(@"\docs\empty\"));

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteJob(storage, "1");
        await deleteJob.DeleteAsync();

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE versionid = 1")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE versionid = 2")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM foldertable")), Is.EqualTo(1));
    }

    private sealed class CandidateQueryManager : FakeQueryManager
    {
        private readonly FileDetails details;

        public CandidateQueryManager(FileDetails details)
        {
            this.details = details;
        }

        public override Task<FileDetails> GetFileDetailsAsync(string version, string fileName, string filePath) => Task.FromResult(details);
    }

    private DeleteJob CreateDeleteJob(IStorageProvider storage, string version)
    {
        return new DeleteJob(
            storage,
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository)
        {
            Version = version
        };
    }

    private DeleteSingleJob CreateDeleteSingleJob(IStorageProvider storage)
    {
        return new DeleteSingleJob(
            storage,
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository);
    }

    private async Task SeedSharedFileAsync(
        int fileId,
        int fileVersionId,
        IReadOnlyList<int> versionIds,
        string fileName,
        string filePath,
        int fileType,
        string longFileName)
    {
        foreach (var versionId in versionIds)
        {
            await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, fileId, fileVersionId, versionId, fileName, filePath, fileType, longFileName);
        }
    }
}
