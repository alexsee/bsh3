// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Utils;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;
public class QueryManagerTests
{
    private string databaseDirectory;
    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private VersionQueryRepository versionQueryRepository;

    [SetUp]
    public async Task Setup()
    {
        databaseDirectory = Directory.CreateTempSubdirectory("bsh-test-query-manager-").FullName;
        dbClientFactory = await TestDatabase.CreateAsync(Path.Combine(databaseDirectory, "testdb.db"));

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();

        configurationManager.BackupFolder = TestPath.Native("X:\\Backups");
        configurationManager.SourceFolder = TestPath.Native("Y:\\MyFiles\\source_1");

        var storageFactory = new StorageFactoryMock();
        queryManager = new QueryManager(dbClientFactory, configurationManager, storageFactory);
        versionQueryRepository = new VersionQueryRepository();

        await PopulateExampleData();
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(databaseDirectory);
    }

    public async Task PopulateExampleData()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionStable, versionSources, versionStatus, versionType) VALUES (1, '01-01-2021 00-00-00', '1.0.0', 'Initial full version', 1, 'Y:\\MyFiles\\source_1|Y:\\MyFiles\\source_2\\', 0, 2)"));
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionStable, versionSources, versionStatus, versionType) VALUES (2, '02-01-2021 00-00-00', '2.0.0', 'Incremental version', 1, '', 0, 1)");

        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (1, 'file1.txt', '\\source_1\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (2, 'file2.txt', '\\source_1\\subfolder\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (3, 'file3.txt', '\\source_2\\subfolder\\')"));

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (2, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (3, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (2, 2)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (3, 2)");

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (1, 0, 1, 'hash1', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '1', (SELECT versionDate FROM versiontable WHERE versionID = 1))");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (2, 0, 1, 'hash1', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '2', (SELECT versionDate FROM versiontable WHERE versionID = 1))");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (3, 0, 1, 'hash1', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '3', (SELECT versionDate FROM versiontable WHERE versionID = 1))");

        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO foldertable (id, folder) VALUES (1, '\\source_3\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO foldertable (id, folder) VALUES (2, '\\source_3\\subfolder\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO foldertable (id, folder) VALUES (3, '\\source_4\\subfolder\\')"));

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO folderlink (folderid, versionid) VALUES (1, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO folderlink (folderid, versionid) VALUES (2, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO folderlink (folderid, versionid) VALUES (3, 1)");
    }

    [Test]
    public async Task GetLastBackupAsyncTest()
    {
        var result = await queryManager.GetLastBackupAsync();
        Assert.That(result.Id, Is.EqualTo("2"));
    }

    [Test]
    public async Task GetLastFullBackupAsyncTest()
    {
        var result = await queryManager.GetLastFullBackupAsync();
        Assert.That(result.Id, Is.EqualTo("1"));
    }

    [Test]
    public void GetVersionsTest()
    {
        var result = queryManager.GetVersions();
        Assert.That(result.Count, Is.EqualTo(2));
        Assert.That(result[0].Id, Is.EqualTo("2"));
        Assert.That(result[0].Size, Is.Zero, "The second backup only links files stored by the first.");
        Assert.That(result[1].Size, Is.EqualTo(300));

        result = queryManager.GetVersions(false);
        Assert.That(result.Count, Is.EqualTo(2));
        Assert.That(result[0].Id, Is.EqualTo("1"));
    }

    [Test]
    public async Task GetNumberOfVersionsAsyncTest()
    {
        var result = await queryManager.GetNumberOfVersionsAsync();
        Assert.That(result, Is.EqualTo(2));
    }

    [Test]
    public async Task GetOldestBackupAsyncTest()
    {
        var result = await queryManager.GetOldestBackupAsync();
        Assert.That(result.Id, Is.EqualTo("1"));
    }

    [Test]
    public async Task GetVersionByIdAsyncTest()
    {
        var result = await queryManager.GetVersionByIdAsync("1");
        Assert.That(result.Id, Is.EqualTo("1"));

        result = await queryManager.GetVersionByIdAsync("2");
        Assert.That(result.Id, Is.EqualTo("2"));

        result = await queryManager.GetVersionByIdAsync("999");
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetFolderListAsyncTest()
    {
        var result = await queryManager.GetFolderListAsync("1", TestPath.Native("\\"));
        Assert.That(result.Count, Is.EqualTo(6));
        Assert.That(result[0], Is.EqualTo("source_1"));
        Assert.That(result[1], Is.EqualTo(TestPath.Native("source_1\\subfolder")));
        Assert.That(result[2], Is.EqualTo(TestPath.Native("source_2\\subfolder")));
        Assert.That(result[3], Is.EqualTo("source_3"));
        Assert.That(result[4], Is.EqualTo(TestPath.Native("source_3\\subfolder")));
        Assert.That(result[5], Is.EqualTo(TestPath.Native("source_4\\subfolder")));
    }

    [TestCase(@"\my_app\", @"\my-app\")]
    [TestCase(@"\100%\", @"\100 photos\")]
    public async Task GetFolderListAsync_MatchesWildcardCharactersLiterally(string selected, string sibling)
    {
        selected = TestPath.Native(selected);
        sibling = TestPath.Native(sibling);

        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 11, 11, 1, "in.txt", selected + TestPath.Native(@"src\"), 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 12, 12, 1, "out.txt", sibling + TestPath.Native(@"src\"), 1, "");
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 11, 1, selected + TestPath.Native(@"empty\"));
        await JobSeedHelper.SeedEmptyFolderAsync(dbClientFactory, 12, 1, sibling + TestPath.Native(@"empty\"));

        var result = await queryManager.GetFolderListAsync("1", selected);

        var root = selected.Trim(Path.DirectorySeparatorChar);
        Assert.That(result, Is.EquivalentTo(new[] { root + TestPath.Native(@"\src"), root + TestPath.Native(@"\empty") }));
    }

    [Test]
    public async Task GetBackVersionWhereFileAsyncTest()
    {
        var result = await queryManager.GetBackVersionWhereFileAsync("2", "file1.txt");
        Assert.That(result, Is.EqualTo("1"));

        result = await queryManager.GetBackVersionWhereFileAsync("1", "file1.txt");
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetBackVersionWhereFilesInFolderAsyncTest()
    {
        var result = await queryManager.GetBackVersionWhereFilesInFolderAsync("2", "source_1");
        Assert.That(result, Is.EqualTo("1"));

        result = await queryManager.GetBackVersionWhereFilesInFolderAsync("2", TestPath.Native("\\source_1"));
        Assert.That(result, Is.EqualTo("1"));

        result = await queryManager.GetBackVersionWhereFilesInFolderAsync("2", TestPath.Native("source_1\\"));
        Assert.That(result, Is.EqualTo("1"));

        result = await queryManager.GetBackVersionWhereFilesInFolderAsync("1", "source_1");
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetNextVersionWhereFileAsyncTest()
    {
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionStable, versionSources, versionStatus, versionType) VALUES (5, '05-01-2021 00-00-00', '5.0.0', 'Incremental version', 1, '', 0, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 5)");

        var result = await queryManager.GetNextVersionWhereFileAsync("1", "file1.txt");
        Assert.That(result, Is.EqualTo("2"));

        result = await queryManager.GetNextVersionWhereFileAsync("2", "file1.txt");
        Assert.That(result, Is.EqualTo("5"));

        result = await queryManager.GetNextVersionWhereFileAsync("5", "file1.txt");
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetNextVersionWhereFilesInFolderAsyncTest()
    {
        var result = await queryManager.GetNextVersionWhereFilesInFolderAsync("1", "source_1");
        Assert.That(result, Is.EqualTo("2"));

        result = await queryManager.GetNextVersionWhereFilesInFolderAsync("1", TestPath.Native("\\source_1"));
        Assert.That(result, Is.EqualTo("2"));

        result = await queryManager.GetNextVersionWhereFilesInFolderAsync("1", TestPath.Native("source_1\\"));
        Assert.That(result, Is.EqualTo("2"));

        result = await queryManager.GetNextVersionWhereFilesInFolderAsync("2", "source_1");
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task VersionNavigationFindsClosestActiveVersionAcrossGaps()
    {
        // 3 has no files and 4 is not active; both must be skipped.
        foreach (var (id, status) in new[] { (3, 0), (4, 1), (5, 0), (6, 0) })
        {
            await dbClientFactory.ExecuteNonQueryAsync($"INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionStable, versionSources, versionStatus, versionType) VALUES ({id}, '0{id}-01-2021 00-00-00', '{id}.0.0', '', 1, '', {status}, 1)");
        }

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 4), (1, 5), (1, 6)");

        Assert.That(await queryManager.GetNextVersionWhereFileAsync("2", "file1.txt"), Is.EqualTo("5"));
        Assert.That(await queryManager.GetNextVersionWhereFilesInFolderAsync("2", "source_1"), Is.EqualTo("5"));
        Assert.That(await queryManager.GetNextVersionWhereFilesInFolderAsync("6", "source_1"), Is.Null);
        Assert.That(await queryManager.GetBackVersionWhereFileAsync("5", "file1.txt"), Is.EqualTo("2"));
        Assert.That(await queryManager.GetBackVersionWhereFilesInFolderAsync("5", "source_1"), Is.EqualTo("2"));
    }

    [Test]
    public async Task VersionNavigationReturnsNullWhenNoFileMatches()
    {
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 11, 11, 1, "nested.txt", TestPath.Native(@"\parent\child\"), 1, "");

        Assert.That(await queryManager.GetBackVersionWhereFileAsync("2", "missing.txt"), Is.Null);
        Assert.That(await queryManager.GetNextVersionWhereFileAsync("0", "missing.txt"), Is.Null);

        // "parent" only contains a subfolder, no file of its own.
        foreach (var path in new[] { "missing", "parent" })
        {
            Assert.That(await queryManager.GetBackVersionWhereFilesInFolderAsync("2", path), Is.Null);
            Assert.That(await queryManager.GetNextVersionWhereFilesInFolderAsync("0", path), Is.Null);
        }

        Assert.That(await queryManager.GetBackVersionWhereFilesInFolderAsync("2", TestPath.Native(@"parent\child")), Is.EqualTo("1"));
        Assert.That(await queryManager.GetNextVersionWhereFilesInFolderAsync("0", TestPath.Native(@"parent\child")), Is.EqualTo("1"));
    }

    [Test]
    public async Task GetVersionsByFileAsyncTest()
    {
        var result = await queryManager.GetVersionsByFileAsync("file1.txt", TestPath.Native("\\source_1\\"));
        Assert.That(result.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task GetFilesByVersionAsyncTest()
    {
        var result = await queryManager.GetFilesByVersionAsync("1", TestPath.Native("\\source_1\\"));
        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(result[0].FileName, Is.EqualTo("file1.txt"));

        result = await queryManager.GetFilesByVersionAsync("1", "source_1");
        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(result[0].FileName, Is.EqualTo("file1.txt"));

        result = await queryManager.GetFilesByVersionAsync("2", TestPath.Native("\\source_1\\"));
        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(result[0].FileName, Is.EqualTo("file1.txt"));
    }

    [Test]
    public async Task SearchFilesByVersionAsyncReturnsMatchingFilesWithPathContext()
    {
        var result = await queryManager.SearchFilesByVersionAsync("1", "file2");

        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(result[0].FileName, Is.EqualTo("file2.txt"));
        Assert.That(result[0].FilePath, Is.EqualTo(TestPath.Native("\\source_1\\subfolder\\")));
    }

    [Test]
    public async Task SearchFilesByVersionAsyncMatchesFilePath()
    {
        var result = await queryManager.SearchFilesByVersionAsync("1", "source_2");

        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(result[0].FileName, Is.EqualTo("file3.txt"));
        Assert.That(result[0].FilePath, Is.EqualTo(TestPath.Native("\\source_2\\subfolder\\")));
    }

    [Test]
    public async Task GetFileDetailsAsyncComposesRestorePathAndAvailableVersions()
    {
        var result = await queryManager.GetFileDetailsAsync("2", "file1.txt", TestPath.Native("\\source_1\\"));

        Assert.That(result, Is.Not.Null);
        Assert.That(result.RestorePath, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1\\file1.txt")));
        Assert.That(result.AvailableVersions.Select(x => x.Backup.Id), Is.EqualTo(new[] { "2", "1" }));
    }

    [Test]
    public async Task GetFileDetailsAsyncListsTheModifiedDateOfTheFileInEachVersion()
    {
        // Backup 3 stored a changed copy, backup 4 links it again, and backup 5 is not active.
        foreach (var (id, status) in new[] { (3, 0), (4, 0), (5, 1) })
        {
            await JobSeedHelper.SeedVersionAsync(dbClientFactory, id, $"0{id}-01-2021 00-00-00", versionStatus: status);
        }

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (10, 1, 1, '', '2021-01-03 08:30:00', '2021-01-01 00:00:00', 120, 3, 1, '03-01-2021 00-00-00')");
        // A damaged backup can link a file twice. Preview reads the first link, so the list has to show its date.
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (10, 3), (10, 4), (1, 4), (10, 5)");

        var result = await queryManager.GetFileDetailsAsync("2", "file1.txt", TestPath.Native("\\source_1\\"));

        var original = new DateTime(2021, 1, 1);
        var changed = new DateTime(2021, 1, 3, 8, 30, 0);
        Assert.That(
            result.AvailableVersions.Select(x => (x.Backup.Id, x.Modified)),
            Is.EqualTo(new[] { ("4", changed), ("3", changed), ("2", original), ("1", original) }));
    }

    [TestCase("\\source_1\\")]
    [TestCase("source_1")]
    public async Task GetFileDetailsAsyncFindsFileInRequestedVersion(string path)
    {
        path = TestPath.Native(path);

        await AddFileToSource1Async(10, "other.txt", 200, 1);

        var result = await queryManager.GetFileDetailsAsync("1", "other.txt", path);

        Assert.That(result.RestorePath, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1\\other.txt")));
        Assert.That(result.AvailableVersions.Select(x => x.Backup.Id), Is.EqualTo(new[] { "1" }));
        Assert.That(await queryManager.GetFileDetailsAsync("2", "other.txt", path), Is.Null);
        Assert.That(await queryManager.GetFileDetailsAsync("1", "missing.txt", path), Is.Null);
    }

    [TestCase("FILE1.TXT", "file1.txt", ExcludePlatform = "Linux")]
    [TestCase("ÜBERSICHT.txt", "übersicht.txt", ExcludePlatform = "Linux")]
    public async Task GetFileDetailsAsyncFallsBackToNameWithDifferentCase(string requestedName, string storedName)
    {
        await AddFileToSource1Async(10, "übersicht.txt", 200, 2);

        var result = await queryManager.GetFileDetailsAsync("2", requestedName, TestPath.Native("\\source_1\\"));

        Assert.That(result, Is.Not.Null);
        Assert.That(result.RestorePath, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1\\") + storedName));
    }

    [TestCase("file1.txt", "2,1")]
    [TestCase("FILE1.txt", "2")]
    public async Task GetFileDetailsAsyncPrefersExactNameWhenNamesDifferOnlyInCase(string fileName, string expectedVersions)
    {
        await AddFileToSource1Async(10, "FILE1.txt", 200, 2);

        var result = await queryManager.GetFileDetailsAsync("2", fileName, TestPath.Native("\\source_1\\"));

        Assert.That(result.RestorePath, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1\\") + fileName));
        Assert.That(string.Join(",", result.AvailableVersions.Select(x => x.Backup.Id)), Is.EqualTo(expectedVersions));
    }

    private async Task AddFileToSource1Async(int id, string fileName, int size, int versionId)
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native($"INSERT INTO filetable (fileID, fileName, filePath) VALUES ({id}, '{fileName}', '\\source_1\\')"));
        await dbClientFactory.ExecuteNonQueryAsync($"INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES ({id}, 0, 1, '', '2021-01-01 00:00:00', '2021-01-01 00:00:00', {size}, {versionId}, {id}, (SELECT versionDate FROM versiontable WHERE versionID = {versionId}))");
        await dbClientFactory.ExecuteNonQueryAsync($"INSERT INTO filelink (fileversionID, versionID) VALUES ({id}, {versionId})");
    }

    [Test]
    public void GetFileNameFromDriveTest()
    {
        var file = new FileTableRow()
        {
            FileType = "1",
            FileVersionDate = DateTime.Now,
            FilePath = TestPath.Native("\\source_1"),
            FileName = "file1.txt"
        };

        var result = queryManager.GetFileNameFromDrive(file);
        Assert.That(result, Is.EqualTo(TestPath.Native("X:\\Backups\\") + file.FileVersionDate.ToString("dd-MM-yyyy HH-mm-ss") + TestPath.Native("\\source_1\\file1.txt")));

        file.FilePath = "source_1";
        result = queryManager.GetFileNameFromDrive(file);
        Assert.That(result, Is.EqualTo(TestPath.Native("X:\\Backups\\") + file.FileVersionDate.ToString("dd-MM-yyyy HH-mm-ss") + TestPath.Native("\\source_1\\file1.txt")));

        file.FileLongFileName = "XYZ";
        result = queryManager.GetFileNameFromDrive(file);
        Assert.That(result, Is.EqualTo(TestPath.Native("X:\\Backups\\") + file.FileVersionDate.ToString("dd-MM-yyyy HH-mm-ss") + TestPath.Native("\\_LONGFILES_\\XYZ")));

        file.FileType = "2";
        result = queryManager.GetFileNameFromDrive(file);
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetFileNameFromDriveAsyncTest()
    {
        var result = await queryManager.GetFileNameFromDriveAsync(1, "file1.txt", TestPath.Native("\\source_1\\"), null);
        Assert.That(result, Is.EqualTo((TestPath.Native("X:\\Backups\\01-01-2021 00-00-00\\source_1\\file1.txt"), false)));
    }

    [Test]
    public async Task GetFileNameFromDriveAsync_LongNamedFileUsesSamePackageFolderAsRestore()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, 'very-long-name.txt', '\\source_1\\')"));
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (4, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename, fileFolder) VALUES (4, 0, 3, 'hash4', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '4', 'stored-long-id', (SELECT versionDate FROM versiontable WHERE versionID = 1))");

        var storage = new StorageMock();
        queryManager = new QueryManager(dbClientFactory, configurationManager, new StorageFactoryMock(storage));

        var (path, _) = await queryManager.GetFileNameFromDriveAsync(1, "very-long-name.txt", TestPath.Native("\\source_1\\"), null);
        TemporaryCopy.Delete(path);

        Assert.That(storage.CopiedFromStorageRemoteFiles, Has.Count.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Is.EqualTo(TestPath.Native("01-01-2021 00-00-00\\_LONGFILES_\\stored-long-id")));
    }

    [Test]
    public async Task GetFileNameFromDriveAsync_LongNamedRegularCopyIsReadFromLongFilesFolder()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, 'very-long-name.txt', '\\source_1\\')"));
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (4, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename, fileFolder) VALUES (4, 0, 1, 'hash4', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '4', 'stored-long-id.txt', (SELECT versionDate FROM versiontable WHERE versionID = 1))");

        var result = await queryManager.GetFileNameFromDriveAsync(1, "very-long-name.txt", TestPath.Native("\\source_1\\"), null);

        Assert.That(result, Is.EqualTo((TestPath.Native("X:\\Backups\\01-01-2021 00-00-00\\_LONGFILES_\\stored-long-id.txt"), false)));
    }

    [Test]
    public async Task GetFileNameFromDriveAsync_LeavesUnrelatedTempFileWithSameNameUnchanged([Values] bool copySucceeds)
    {
        var fileName = $"bsh-preview-{Guid.NewGuid():N}.txt";
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native($"INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, '{fileName}', '\\source_1\\')"));
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (4, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename, fileFolder) VALUES (4, 0, 2, 'hash4', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '4', '', (SELECT versionDate FROM versiontable WHERE versionID = 1))");
        queryManager = new QueryManager(dbClientFactory, configurationManager, new StorageFactoryMock(new StorageMock(failAllCopies: !copySucceeds)));

        var unrelatedFile = Path.Combine(Path.GetTempPath(), fileName);
        await File.WriteAllTextAsync(unrelatedFile, "unrelated");
        var foldersBefore = Directory.GetDirectories(Path.GetTempPath(), "bsh-temp-*");

        try
        {
            if (copySucceeds)
            {
                var (path, isTemp) = await queryManager.GetFileNameFromDriveAsync(1, fileName, TestPath.Native("\\source_1\\"), null);

                Assert.That(isTemp, Is.True);
                Assert.That(File.Exists(path), Is.True);
                Assert.That(Path.GetFileName(path), Is.EqualTo(fileName));
                TemporaryCopy.Delete(path);
            }
            else
            {
                Assert.ThrowsAsync<IOException>(() => queryManager.GetFileNameFromDriveAsync(1, fileName, TestPath.Native("\\source_1\\"), null));
            }

            Assert.That(await File.ReadAllTextAsync(unrelatedFile), Is.EqualTo("unrelated"));
            Assert.That(Directory.GetDirectories(Path.GetTempPath(), "bsh-temp-*"), Is.EquivalentTo(foldersBefore));
        }
        finally
        {
            File.Delete(unrelatedFile);
        }
    }

    [Test]
    public async Task GetRestoreSingleFileAsyncTreatsLikeMetacharactersAsLiteral()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, 'report_1%.txt', '\\source_%\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (5, 'reportA12.txt', '\\source_X\\')"));

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (4, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (5, 1)");

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (4, 0, 1, 'hash4', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '4', (SELECT versionDate FROM versiontable WHERE versionID = 1))");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (5, 0, 1, 'hash5', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '5', (SELECT versionDate FROM versiontable WHERE versionID = 1))");

        using var dbClient = dbClientFactory.CreateDbClient();
        using var reader = await versionQueryRepository.GetRestoreSingleFileAsync(dbClient, 1, "report_1%.txt", TestPath.Native("\\source_%\\"));

        Assert.That(await reader.ReadAsync(), Is.True);
        Assert.That(reader.GetInt32(reader.GetOrdinal("fileID")), Is.EqualTo(4));
        Assert.That(reader.GetString(reader.GetOrdinal("fileName")), Is.EqualTo("report_1%.txt"));
        Assert.That(reader.GetString(reader.GetOrdinal("filePath")), Is.EqualTo(TestPath.Native("\\source_%\\")));
        Assert.That(await reader.ReadAsync(), Is.False);
    }

    [Test]
    public async Task GetFileNameFromDriveAsyncTreatsLikeMetacharactersAsLiteral()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, 'reportA12.txt', '\\source_X\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (5, 'report_1%.txt', '\\source_%\\')"));

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (4, 1)");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (5, 1)");

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (4, 0, 1, 'hash4', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '4', (SELECT versionDate FROM versiontable WHERE versionID = 1))");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (5, 0, 1, 'hash5', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '5', (SELECT versionDate FROM versiontable WHERE versionID = 1))");

        var (path, isTemp) = await queryManager.GetFileNameFromDriveAsync(1, "report_1%.txt", TestPath.Native("\\source_%\\"), null);

        Assert.That(isTemp, Is.False);
        Assert.That(path, Is.EqualTo(Path.Combine(TestPath.Native("X:\\Backups"), "01-01-2021 00-00-00", TestPath.Native("source_%\\"), "report_1%.txt")));
    }

    [Test]
    public async Task GetVersionsByFileAsyncTreatsLikeMetacharactersAsLiteral()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, 'reportA12.txt', '\\source_X\\')"));
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (5, 'report_1%.txt', '\\source_%\\')"));

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (4, 0, 1, 'hash4', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '4', (SELECT versionDate FROM versiontable WHERE versionID = 1))");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) VALUES (5, 0, 1, 'hash5', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, 1, '5', (SELECT versionDate FROM versiontable WHERE versionID = 1))");

        var versions = await queryManager.GetVersionsByFileAsync("report_1%.txt", TestPath.Native("\\source_%\\"));

        Assert.That(versions, Has.Count.EqualTo(1));
        Assert.That(versions[0].FileName, Is.EqualTo("report_1%.txt"));
        Assert.That(versions[0].FilePath, Is.EqualTo(TestPath.Native("\\source_%\\")));
    }

    [Test]
    public async Task FileStoredByBackupIsChangedOnlyInThatBackup()
    {
        // Example data: backup 1 stored file1.txt and backup 2 links the same file version.
        var storedBy1 = await queryManager.GetFilesByVersionAsync("1", TestPath.Native("\\source_1\\"));
        var reusedBy2 = await queryManager.GetFilesByVersionAsync("2", TestPath.Native("\\source_1\\"));

        Assert.That(storedBy1.Single().IsStoredBy("1"), Is.True);
        Assert.That(reusedBy2.Single().IsStoredBy("2"), Is.False);
    }

    [Test]
    public async Task FolderIsChangedWhenOnlyADeepFileChanged()
    {
        await InsertStoredFileAsync(10, "deep.txt", TestPath.Native("\\source_1\\a\\b\\c\\"), versionId: 2);

        Assert.That(await queryManager.GetChangedChildFoldersAsync("2", "source_1"), Is.EquivalentTo(new[] { "a" }));
        Assert.That(await queryManager.GetChangedChildFoldersAsync("2", "source_2"), Is.Empty);
        Assert.That(await queryManager.GetChangedChildFoldersAsync("1", "missing"), Is.Empty);
    }

    [Test]
    public async Task GetChangedChildFoldersAsyncReturnsChangedChildrenOfListing()
    {
        await InsertStoredFileAsync(10, "direct.txt", TestPath.Native("\\docs\\"), versionId: 2);
        await InsertStoredFileAsync(11, "a.txt", TestPath.Native("\\docs\\alpha\\"), versionId: 2);
        await InsertStoredFileAsync(12, "b.txt", TestPath.Native("\\docs\\beta\\nested\\"), versionId: 2);
        await InsertStoredFileAsync(13, "c.txt", TestPath.Native("\\docs\\beta\\"), versionId: 2);
        await InsertStoredFileAsync(14, "old.txt", TestPath.Native("\\docs\\gamma\\"), versionId: 1);
        await InsertStoredFileAsync(15, "other.txt", TestPath.Native("\\docsarchive\\delta\\"), versionId: 2);

        var changed = await queryManager.GetChangedChildFoldersAsync("2", "docs");

        Assert.That(changed, Is.EquivalentTo(new[] { "alpha", "beta" }));
        Assert.That(await queryManager.GetChangedChildFoldersAsync("2", TestPath.Native("\\docs\\beta\\")), Is.EquivalentTo(new[] { "nested" }));
    }

    [Test]
    public async Task GetChangedChildFoldersAsyncHandlesQuotedPath()
    {
        await InsertStoredFileAsync(10, "quoted.txt", TestPath.Native("\\source_\"q\"\\child\\"), versionId: 1);

        Assert.That(await queryManager.GetChangedChildFoldersAsync("1", TestPath.Native("\\source_\"q\"\\")), Is.EquivalentTo(new[] { "child" }));
    }

    [TestCase("a_b", "axb")]
    [TestCase("a%b", "axyzb")]
    [TestCase("a!b", "ab")]
    public async Task ChangedFolderLookupsMatchPathsLiterally(string folder, string decoy)
    {
        await InsertStoredFileAsync(10, "decoy.txt", TestPath.Native("\\root\\") + decoy + TestPath.Native("\\child\\"), versionId: 2);

        Assert.That(await queryManager.GetChangedChildFoldersAsync("2", TestPath.Native("root\\") + folder), Is.Empty);

        await InsertStoredFileAsync(11, "real.txt", TestPath.Native("\\root\\") + folder + TestPath.Native("\\child\\"), versionId: 2);

        Assert.That(await queryManager.GetChangedChildFoldersAsync("2", TestPath.Native("root\\") + folder), Is.EquivalentTo(new[] { "child" }));
    }

    [Test]
    [Platform(Exclude = "Linux")]
    public async Task ChangedFolderLookupsStayCaseInsensitive()
    {
        Assert.That(await queryManager.GetChangedChildFoldersAsync("1", "SOURCE_1"), Is.EquivalentTo(new[] { "subfolder" }));
        Assert.That((await queryManager.GetChangedChildFoldersAsync("1", "source_1")).Contains("SUBFOLDER"), Is.True);
    }

    private async Task InsertStoredFileAsync(int id, string fileName, string filePath, int versionId)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO filetable (fileID, fileName, filePath) VALUES (@id, @name, @path)",
            new (string, object)[] { ("id", id), ("name", fileName), ("path", filePath) });
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, fileFolder) " +
            "VALUES (@id, 0, 1, 'hash', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 100, @version, @fileId, (SELECT versionDate FROM versiontable WHERE versionID = @version))",
            new (string, object)[] { ("id", id), ("version", versionId), ("fileId", id.ToString()) });
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO filelink (fileversionID, versionID) VALUES (@id, @version)",
            new (string, object)[] { ("id", id), ("version", versionId) });
    }

    [Test]
    public async Task GetFullRestoreFolderAsyncTest()
    {
        var result = await queryManager.GetFullRestoreFolderAsync(TestPath.Native("\\source_1\\"), "1");
        Assert.That(result, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1")));

        result = await queryManager.GetFullRestoreFolderAsync("source_1", "1");
        Assert.That(result, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1")));

        result = await queryManager.GetFullRestoreFolderAsync("source_1", "2");
        Assert.That(result, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_1")));

        result = await queryManager.GetFullRestoreFolderAsync("source_2", "1");
        Assert.That(result, Is.EqualTo(TestPath.Native("Y:\\MyFiles\\source_2")));

        result = await queryManager.GetFullRestoreFolderAsync("source_3", "1");
        Assert.That(result, Is.Null);
    }

    [Test]
    [Platform("Win")]
    public async Task GetFullRestoreFolderAsyncKeepsTopLevelFolderOfWholeDriveSource()
    {
        // #787: each top-level folder of a whole-drive source is its own stored root.
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionStable, versionSources, versionStatus, versionType) VALUES (9, '09-01-2021 00-00-00', '9.0.0', 'Whole drive', 1, 'B:\\', 0, 2)"));

        var result = await queryManager.GetFullRestoreFolderAsync(TestPath.Native("\\Eigene Bilder\\RAW\\"), "9");

        Assert.That(result, Is.EqualTo(TestPath.Native("B:\\Eigene Bilder\\RAW")));
    }

    [Test]
    public async Task GetLocalizedPathAsyncTest()
    {
        var result = await queryManager.GetLocalizedPathAsync(TestPath.Native("\\source_1\\"));
        Assert.That(result, Is.EqualTo("source_1"));

        configurationManager.ShowLocalizedPath = "1";

        result = await queryManager.GetLocalizedPathAsync(TestPath.Native("\\source_1\\"));
        Assert.That(result, Is.EqualTo("source_1"));

        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO folderjunctiontable VALUES ('source_1', 'source_1_localized')");

        result = await queryManager.GetLocalizedPathAsync(TestPath.Native("\\source_1\\"));
        Assert.That(result, Is.EqualTo("source_1_localized"));
    }

    [Test]
    public async Task GetNumberOfFilesAsyncTest()
    {
        var result = await queryManager.GetNumberOfFilesAsync();
        Assert.That(result, Is.EqualTo(3));
    }

    [Test]
    public async Task NumberOfFilesIgnoresFilesWithoutStoredVersionAndCountsEachFileOnce()
    {
        await dbClientFactory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (4, 'leftover.txt', '\\source_1\\')"));
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, filePackage, fileID, fileFolder) VALUES (4, 1, 1, 2, 1, (SELECT versionDate FROM versiontable WHERE versionID = 2))");

        Assert.That(await queryManager.GetNumberOfFilesAsync(), Is.EqualTo(3));
    }

    [Test]
    [Category("Smoke")]
    public async Task TotalFileSizeUsesOnlyTheDatabaseAndCountsSharedVersionsOnce()
    {
        var queryWithoutStorage = new QueryManager(dbClientFactory, configurationManager, storageFactory: null);
        var mutations = new BackupMutationRepository(dbClientFactory);
        using var dbClient = dbClientFactory.CreateDbClient();

        Assert.That(await queryWithoutStorage.GetTotalFileSizeAsync(), Is.EqualTo(300d));

        // Removing a reference from the newer backup leaves the older copy available.
        await mutations.DeleteSingleFileMetadataAsync(dbClient, "file1.txt", TestPath.Native(@"\source_1\"), [2]);
        Assert.That(await queryWithoutStorage.GetTotalFileSizeAsync(), Is.EqualTo(300d));

        await mutations.DeleteSingleFileMetadataAsync(dbClient, "file1.txt", TestPath.Native(@"\source_1\"), [1]);
        Assert.That(await queryWithoutStorage.GetTotalFileSizeAsync(), Is.EqualTo(200d));

        await dbClient.ExecuteNonQueryAsync("DELETE FROM fileversiontable");
        Assert.That(await queryWithoutStorage.GetTotalFileSizeAsync(), Is.Zero);
    }

    [Test]
    public async Task VersionNavigationReturnsNullWhenStartVersionIsInvalid()
    {
        Assert.That(await queryManager.GetBackVersionWhereFileAsync("not-a-version", "file1.txt"), Is.Null);
        Assert.That(await queryManager.GetBackVersionWhereFilesInFolderAsync("not-a-version", TestPath.Native("\\source_1\\")), Is.Null);
        Assert.That(await queryManager.GetNextVersionWhereFileAsync("not-a-version", "file1.txt"), Is.Null);
        Assert.That(await queryManager.GetNextVersionWhereFilesInFolderAsync("not-a-version", TestPath.Native("\\source_1\\")), Is.Null);
    }
}
