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
        var storage = new RecordingDeleteStorage(failCheckMedium: true);
        using var deleteJob = CreateDeleteJob(storage, "1");

        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await deleteJob.DeleteAsync());
    }

    [Test]
    public void TestInvalidVersionIdThrowsArgumentException()
    {
        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteJob(storage, "not-a-version");

        Assert.ThrowsAsync<ArgumentException>(async () => await deleteJob.DeleteAsync());
    }

    [Test]
    public async Task TestDeleteRoutesByFileTypeAndUpdatesMetadata()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await SeedVersionAsync(1, versionDate);
        await SeedFileForVersionAsync(1, 1, 1, "plain.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(2, 2, 1, "compressed.txt", @"\docs\", 2, "");
        await SeedFileForVersionAsync(3, 3, 1, "encrypted-long.txt", @"\docs\", 6, "very-long-file-name");

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteJob(storage, "1");

        await deleteJob.DeleteAsync();

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedCompressed, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedEncrypted, Has.Count.EqualTo(1));

        Assert.That(storage.DeletedPlain[0], Is.EqualTo(Path.Combine(versionDate + @"\docs\", "plain.txt")));
        Assert.That(storage.DeletedCompressed[0], Is.EqualTo(Path.Combine(versionDate + @"\docs\", "compressed.txt")));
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
        await SeedVersionAsync(1, versionDate);
        await SeedFileForVersionAsync(1, 1, 1, "plain.txt", @"\docs\", 1, "");

        var storage = new RecordingDeleteStorage(throwOnDelete: true);
        using var deleteJob = CreateDeleteJob(storage, "1");

        await deleteJob.DeleteAsync();

        Assert.That(deleteJob.FileErrorList.Count, Is.EqualTo(1));

        // The backup stays in the list until all its files are deleted.
        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable WHERE versionID = 1")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE versionID = 1")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileStatus FROM fileversiontable")), Is.EqualTo(0));
    }

    [TestCase(null)]
    [TestCase(1)]
    public async Task DeleteSingle_KeepsAFileThatCannotBeDeletedUntilALaterDeletion(int? versionId)
    {
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedFileForVersionAsync(1, 1, 1, "plain.txt", @"\docs\", 1, "");
        IReadOnlyList<int> versionIds = versionId is { } id ? [id] : null;

        using (var failingJob = CreateDeleteSingleJob(new RecordingDeleteStorage(throwOnDelete: true)))
        {
            await failingJob.DeleteSingleAsync("plain.txt", @"\docs\", versionIds);
            Assert.That(failingJob.FileErrorList, Has.Count.EqualTo(1));
        }

        var remaining = (await queryManager.GetFilesByVersionAsync("1", @"\docs\")).Single();
        Assert.That(remaining.FileStatus, Is.EqualTo("0"));

        using var job = CreateDeleteSingleJob(new RecordingDeleteStorage());
        await job.DeleteSingleAsync("plain.txt", @"\docs\", versionIds);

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
        await SeedVersionAsync(1, versionDate);
        await SeedFileForVersionAsync(1, 1, 1, "file.txt", @"\docs\", localFileType, longFileName);
        await BackupDatabaseImport.ConvertFileTypesForFtpImportAsync(dbClientFactory);

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("file.txt", @"\docs\");

        var expected = longFileName == ""
            ? versionDate + @"\docs\file.txt"
            : Path.Combine(versionDate, "_LONGFILES_", longFileName);
        Assert.That(
            storage.DeletedPlain.Concat(storage.DeletedCompressed).Concat(storage.DeletedEncrypted),
            Is.EqualTo(new[] { expected }));
    }

    [Test]
    public async Task TestDeleteSingleUsesLongFileDirectoryForEncryptedLongFiles()
    {
        const string versionDate = "01-01-2021 00-00-00";
        await SeedVersionAsync(1, versionDate);
        await SeedFileForVersionAsync(1, 1, 1, "encrypted-long.txt", @"\docs\", 6, "very-long-file-name");

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("encrypted-long.txt", @"\docs\");

        Assert.That(storage.DeletedEncrypted, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedEncrypted[0], Is.EqualTo(Path.Combine(versionDate, "_LONGFILES_", "very-long-file-name")));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(0));
    }

    [Test]
    public async Task TestDeleteSingleFromSelectedVersionsKeepsSharedStorageWhenOtherLinksRemain()
    {
        // Same content version linked into backups 1, 2, and 3 (unchanged file).
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedVersionAsync(3, "03-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2, 3], "report.txt", @"\docs\", 1, "");

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("report.txt", @"\docs\", [2, 3]);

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
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "report.txt", @"\docs\", 1, "");

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("report.txt", @"\docs\", [1, 2]);

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedPlain[0], Is.EqualTo(Path.Combine("01-01-2021 00-00-00" + @"\docs\", "report.txt")));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(0));
    }

    [Test]
    public async Task TestDeleteSingleFromSelectedVersionsOnlyRemovesUniqueContentVersions()
    {
        // Version 1 has content A; versions 2+3 share content B. Purging 2+3 deletes only B.
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedVersionAsync(3, "03-01-2021 00-00-00");
        await SeedFileForVersionAsync(1, 1, 1, "report.txt", @"\docs\", 1, "");
        await SeedFileVersionLinkAsync(1, 2, 2, "");
        await SeedFileLinkAsync(2, 3);

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync("report.txt", @"\docs\", [2, 3]);

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedPlain[0], Is.EqualTo(Path.Combine("02-01-2021 00-00-00" + @"\docs\", "report.txt")));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileversionID FROM filelink")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filetable")), Is.EqualTo(1));
    }

    [Test]
    public async Task TestDeleteSingleFolderFilterRespectsSelectedVersions()
    {
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "a.txt", @"\docs\", 1, "");
        await SeedSharedFileAsync(2, 2, [1, 2], "b.txt", @"\docs\sub\", 1, "");

        var storage = new RecordingDeleteStorage();
        using var deleteJob = CreateDeleteSingleJob(storage);

        await deleteJob.DeleteSingleAsync(string.Empty, @"\docs\", [2]);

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

        var forFile = await DeleteSingleCandidateVersions.ResolveAsync(queryManager, allVersions, "2", "a.txt", @"\docs\", isFile: true);
        Assert.That(forFile.Select(v => v.Id), Is.EqualTo(new[] { "2" }));

        var forFolder = await DeleteSingleCandidateVersions.ResolveAsync(queryManager, allVersions, "2", "", @"\docs\", isFile: false);
        Assert.That(forFolder.Select(v => v.Id), Is.EqualTo(new[] { "1", "2" }));
    }

    [Test]
    public async Task DeleteVersion_DoesNotRemovePackagesStillLinkedByLaterVersions()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);

        // Unchanged file shared across both versions (filePackage stays on version 1).
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "shared.txt", @"\docs\", 1, "");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");

        // File unique to version 2.
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 2, "only-v2.txt", @"\docs\", 1, "");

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

        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "shared.txt", @"\docs\", 1, "");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 2, "only-v2.txt", @"\docs\", 1, "");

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
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 2, "other.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", @"\docs\", 1, "");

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

        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await deleteJob.DeleteSingleAsync("a.txt", @"\docs\"));
    }

    [Test]
    [Category("Smoke")]
    public async Task DeleteCancellationKeepsUnprocessedFileAndItsMetadata(
        [Values] bool entireBackup,
        [Values] bool cancelDuringProgress)
    {
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", @"\docs\", 1, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new RecordingDeleteStorage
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
            await job.DeleteSingleAsync(string.Empty, @"\docs\", [], cancellation.Token);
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
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedFileForVersionAsync(1, 1, 1, "a.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(2, 2, 1, "b.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(3, 3, 1, "c.txt", @"\docs\", 1, "");

        // An earlier interrupted job already deleted this file.
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileStatus = 0 WHERE fileversionID = 3");

        // Another connection sees what would remain after a crash at this point.
        var reusableDuringDelete = new List<long>();
        using var cancellation = new CancellationTokenSource();
        var storage = new RecordingDeleteStorage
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
            await job.DeleteSingleAsync(string.Empty, @"\docs\", null, cancellation.Token);
        }

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(reusableDuringDelete, Is.Empty);

        if (entireBackup)
        {
            // The rest of a partly deleted backup stays marked, so retention knows that it is incomplete.
            Assert.That(await GetReusableFileVersionsAsync(), Is.Empty);
            return;
        }

        // Files that a cancelled job did not touch can be reused again.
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
    public async Task CancelAfterAFailedFile_OnlyMakesUntouchedFilesUsableAgain([Values] bool entireBackup)
    {
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedFileForVersionAsync(1, 1, 1, "a.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(2, 2, 1, "b.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(3, 3, 1, "c.txt", @"\docs\", 1, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new RecordingDeleteStorage(throwOnDelete: true) { OnPlainDelete = cancellation.Cancel };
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
            await job.DeleteSingleAsync(string.Empty, @"\docs\", null, cancellation.Token);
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
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "shared.txt", @"\docs\", 1, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new RecordingDeleteStorage { OnUploadDatabase = cancellation.Cancel };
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
            await job.DeleteSingleAsync("shared.txt", @"\docs\", [1], cancellation.Token);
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
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "shared.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(2, 2, 1, "unique.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, @"\docs\empty\");

        using var cancellation = new CancellationTokenSource();
        var storage = new RecordingDeleteStorage(throwOnDelete: failDelete) { OnPlainDelete = cancellation.Cancel };
        using var job = CreateDeleteJob(storage, "1");
        await job.DeleteAsync(cancellation.Token);

        using var dbClient = dbClientFactory.CreateDbClient();
        var status = await dbClient.ExecuteScalarAsync("SELECT versionStatus FROM versiontable WHERE versionID = 1");
        var sharedLinks = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionID = 1");
        var uniqueLinks = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink WHERE fileversionID = 2");
        var folderLinks = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink WHERE versionID = 1");

        // Without unique.txt, only shared files would be left. Such a backup looks complete, and retention
        // could remove an older one for it. The deletion is therefore finished.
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
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedVersionAsync(3, "03-01-2021 00-00-00");
        await SeedFileForVersionAsync(1, 1, 1, "a.txt", @"\docs\", 1, "");
        await SeedSharedFileAsync(2, 2, [1, 2], "b.txt", @"\docs\", 1, "");
        await SeedFileForVersionAsync(3, 3, 2, "child.txt", @"\docs_100%\child\", 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, @"\docs_100%");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 2, 3, @"\docsX100x\empty\");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 3, 3, @"\docs_100%-other\empty\");

        var versions = await queryManager.GetAvailableVersionsForDeleteAsync([
            new("a.txt", @"\docs\"), new("b.txt", @"\docs\"), new(null, @"\Docs_100%")]);

        Assert.That(versions.Select(items => items.Select(item => item.Id).ToArray()),
            Is.EqualTo(new[] { new[] { "1" }, new[] { "2", "1" }, new[] { "2", "1" } }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DeleteSingle_FolderRemovesOnlyMatchingContentAndEmptyFolderLinks(bool allVersions)
    {
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedVersionAsync(2, "02-01-2021 00-00-00");
        await SeedSharedFileAsync(1, 1, [1, 2], "remove.txt", @"\docs_100%\child\", 1, "");
        await SeedFileForVersionAsync(2, 2, 1, "keep.txt", @"\docsX100x\", 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, @"\docs_100%");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 2, @"\docs_100%\");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 2, 1, @"\docs_100%\child\empty\");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 3, 1, @"\docs_100%-other\empty\");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 4, 1, @"\docsX100x\empty\");

        var storage = new RecordingDeleteStorage();
        using var job = CreateDeleteSingleJob(storage);
        await job.DeleteSingleAsync(string.Empty, @"\Docs_100%", allVersions ? null : [1]);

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
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedFileForVersionAsync(1, 1, 1, "keep.txt", @"\docs\", 1, "");

        var storage = new RecordingDeleteStorage();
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
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "b.txt", @"\docs\", 2, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 3, 3, 1, "keep.txt", @"\other\", 1, "");

        var storage = new StorageMock();
        using var deleteJob = CreateDeleteSingleJob(storage);
        await deleteJob.DeleteSingleAsync(fileFilter: "", pathFilter: @"\docs\");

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
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "zip.txt", @"\docs\", 2, "");

        var storage = new StorageMock();
        using var plainDeleteJob = CreateDeleteSingleJob(storage);
        await plainDeleteJob.DeleteSingleAsync("plain.txt", @"\docs\");

        Assert.That(storage.DeletedPlain, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedCompressed, Is.Empty);

        using var zipDeleteJob = CreateDeleteSingleJob(storage);
        await zipDeleteJob.DeleteSingleAsync("zip.txt", @"\docs\");
        Assert.That(storage.DeletedCompressed, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeleteVersion_RemovesFolderMetadataForDeletedVersionOnly()
    {
        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";

        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "a.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 1, @"\docs\empty\");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 1, 2, @"\docs\empty\");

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

    private async Task SeedVersionAsync(int versionId, string versionDate)
    {
        await dbClientFactory.ExecuteNonQueryAsync(
            $"INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionType, versionStatus, versionStable, versionSources) VALUES ({versionId}, '{versionDate}', 'v{versionId}', '', 2, 0, 1, 'D:\\\\Source')");
    }

    private async Task SeedFileForVersionAsync(
        int fileId,
        int fileVersionId,
        int versionId,
        string fileName,
        string filePath,
        int fileType,
        string longFileName)
    {
        await dbClientFactory.ExecuteNonQueryAsync(
            $"INSERT INTO filetable (fileID, fileName, filePath) VALUES ({fileId}, '{fileName}', '{filePath}')");
        await SeedFileVersionLinkAsync(fileId, fileVersionId, versionId, longFileName, fileType);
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
        await dbClientFactory.ExecuteNonQueryAsync(
            $"INSERT INTO filetable (fileID, fileName, filePath) VALUES ({fileId}, '{fileName}', '{filePath}')");
        await SeedFileVersionLinkAsync(fileId, fileVersionId, versionIds[0], longFileName, fileType);
        for (var i = 1; i < versionIds.Count; i++)
        {
            await SeedFileLinkAsync(fileVersionId, versionIds[i]);
        }
    }

    private async Task SeedFileVersionLinkAsync(
        int fileId,
        int fileVersionId,
        int packageVersionId,
        string longFileName,
        int fileType = 1)
    {
        await dbClientFactory.ExecuteNonQueryAsync(
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename, fileFolder) VALUES " +
            $"({fileVersionId}, 1, {fileType}, '', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 123, {packageVersionId}, {fileId}, '{longFileName}', (SELECT versionDate FROM versiontable WHERE versionID = {packageVersionId}))");
        await SeedFileLinkAsync(fileVersionId, packageVersionId);
    }

    private async Task SeedFileLinkAsync(int fileVersionId, int versionId)
    {
        await dbClientFactory.ExecuteNonQueryAsync(
            $"INSERT INTO filelink (fileversionID, versionID) VALUES ({fileVersionId}, {versionId})");
    }

    private sealed class RecordingDeleteStorage : IStorageProvider
    {
        private readonly bool failCheckMedium;
        private readonly bool throwOnDelete;

        public RecordingDeleteStorage(bool failCheckMedium = false, bool throwOnDelete = false)
        {
            this.failCheckMedium = failCheckMedium;
            this.throwOnDelete = throwOnDelete;
        }

        public StorageProviderKind Kind => StorageProviderKind.LocalFileSystem;
        public List<string> DeletedPlain { get; } = [];
        public List<string> DeletedCompressed { get; } = [];
        public List<string> DeletedEncrypted { get; } = [];
        public Action OnPlainDelete { get; init; }
        public Action OnUploadDatabase { get; init; }

        public Task<bool> CheckMedium(bool quickCheck = false, bool requireWriteAccess = true) => Task.FromResult(!failCheckMedium);
        public void Open() { }
        public bool CanWriteToStorage() => true;
        public bool CopyFileToStorage(string localFile, string remoteFile) => true;
        public bool CopyFileToStorageCompressed(string localFile, string remoteFile) => true;
        public bool CopyFileToStorageEncrypted(string localFile, string remoteFile, string password) => true;
        public bool CopyFileFromStorage(string localFile, string remoteFile) => true;
        public bool CopyFileFromStorageCompressed(string localFile, string remoteFile) => true;
        public bool CopyFileFromStorageEncrypted(string localFile, string remoteFile, string password) => true;
        public bool DecryptOnStorage(string remoteFile, string password, Func<DecryptedFileSize, bool> verify) => true;

        public void DeleteFileFromStorage(string remoteFile)
        {
            OnPlainDelete?.Invoke();
            if (throwOnDelete)
            {
                throw new IOException("Delete failed.");
            }

            DeletedPlain.Add(remoteFile);
        }

        public void DeleteFileFromStorageCompressed(string remoteFile)
        {
            if (throwOnDelete)
            {
                throw new IOException("Delete failed.");
            }

            DeletedCompressed.Add(remoteFile);
        }

        public void DeleteFileFromStorageEncrypted(string remoteFile)
        {
            if (throwOnDelete)
            {
                throw new IOException("Delete failed.");
            }

            DeletedEncrypted.Add(remoteFile);
        }

        public bool FileExists(string remoteFile) => true;
        public long? GetFileSize(string remoteFile) => null;
        public void FlushToDisk(string remoteFile) { }
        public bool DeleteDirectory(string remoteDirectory) => true;
        public void UploadDatabaseFile(string databaseFile)
        {
            OnUploadDatabase?.Invoke();
        }
        public void UpdateStorageVersion(int versionId) { }
        public int? AcceptedVersion => null;
        public string FindDatabaseFile() => "backup.bshdb";
        public bool IsPathTooLong(string path, bool compression, bool encryption) => false;
        public bool ContainsBackups() => false;
        public long GetFreeSpace() => 42;
        public void Dispose() { }
    }
}
