// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Utils;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Restore and preview look up one file of one backup.
/// </summary>
public class SingleFileLookupTests
{
    private string databaseDirectory;
    private DbClientFactory factory;
    private StorageMock storage;
    private QueryManager queryManager;

    [SetUp]
    public async Task Setup()
    {
        databaseDirectory = Directory.CreateTempSubdirectory("bsh-test-single-file-").FullName;
        factory = await TestDatabase.CreateAsync(Path.Combine(databaseDirectory, "testdb.db"));

        // The later file version is linked first, so the order of the links and of the file versions differ.
        await factory.ExecuteNonQueryAsync(TestPath.Native("""
            INSERT INTO versiontable (versionID, versionStatus) VALUES (1, 0), (2, 0), (3, 0);
            INSERT INTO filetable (fileID, fileName, filePath) VALUES (1, 'file.txt', '\source\'), (2, 'other.txt', '\source\');
            INSERT INTO fileversiontable (fileversionID, fileID, fileType, fileSize, longfilename, fileFolder) VALUES
                (11, 1, 3, 10, 'stored-11', 'folder'), (12, 1, 3, 10, 'stored-12', 'folder'),
                (13, 1, 3, 10, 'stored-13', 'folder'), (21, 2, 3, 10, 'stored-21', 'folder');
            INSERT INTO filelink (fileversionID, versionID) VALUES (11, 3), (21, 1), (12, 1), (11, 1), (13, 1), (21, 2);
            """));

        storage = new StorageMock();
        queryManager = new QueryManager(factory, new FakeConfigurationManager(), new StorageFactoryMock(storage));
    }

    [TearDown]
    public void Cleanup()
    {
        storage.Dispose();
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(databaseDirectory);
    }

    [TestCase(1, 12, TestName = "RestoreUsesFirstLinkWhenBackupLinksFileSeveralTimes")]
    [TestCase(3, 11, TestName = "RestoreUsesFileVersionOfSelectedBackup")]
    [TestCase(2, null, TestName = "RestoreFindsNothingWhenBackupDoesNotContainFile")]
    public async Task RestoreLooksUpFile(int versionId, int? expected)
    {
        Assert.That(await GetRestoredFileVersionAsync(versionId), Is.EqualTo(expected));
    }

    [TestCase(1, "stored-12", TestName = "PreviewUsesFirstLinkWhenBackupLinksFileSeveralTimes")]
    [TestCase(3, "stored-11", TestName = "PreviewUsesFileVersionOfSelectedBackup")]
    public async Task PreviewLooksUpFile(int versionId, string expected)
    {
        var (path, _) = await queryManager.GetFileNameFromDriveAsync(versionId, "file.txt", TestPath.Native(@"\source\"), null);
        TemporaryCopy.Delete(path);

        Assert.That(storage.CopiedFromStorageRemoteFiles, Has.Count.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.EndWith(expected));
    }

    [Test]
    public async Task PreviewFindsNothingWhenBackupDoesNotContainFile()
    {
        var result = await queryManager.GetFileNameFromDriveAsync(2, "file.txt", TestPath.Native(@"\source\"), null);

        Assert.That(result, Is.EqualTo(((string)null, false)));
        Assert.That(storage.CopiedFromStorageRemoteFiles, Is.Empty);
    }

    [Test]
    public async Task OnlyRestoreSkipsFileWithoutFolder()
    {
        await factory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileFolder = '' WHERE fileversionID = 12");

        var (path, _) = await queryManager.GetFileNameFromDriveAsync(1, "file.txt", TestPath.Native(@"\source\"), null);
        TemporaryCopy.Delete(path);

        Assert.That(storage.CopiedFromStorageRemoteFiles, Has.Count.EqualTo(1));
        Assert.That(storage.CopiedFromStorageRemoteFiles[0], Does.EndWith("stored-12"));
        Assert.That(await GetRestoredFileVersionAsync(1), Is.EqualTo(11));
    }

    private async Task<int?> GetRestoredFileVersionAsync(int versionId)
    {
        using var dbClient = factory.CreateDbClient();
        using var reader = await new VersionQueryRepository().GetRestoreSingleFileAsync(dbClient, versionId, "file.txt", TestPath.Native(@"\source\"));
        if (!await reader.ReadAsync())
        {
            return null;
        }

        var fileVersionId = reader.GetInt32(reader.GetOrdinal("fileversionID"));
        Assert.That(await reader.ReadAsync(), Is.False);
        return fileVersionId;
    }
}
