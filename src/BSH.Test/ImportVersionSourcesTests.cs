// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data.SQLite;
using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class ImportVersionSourcesTests
{
    private string databaseFile;

    [SetUp]
    public void SetUp()
    {
        databaseFile = Path.Combine(Path.GetTempPath(), $"bsh-import-sources-{Guid.NewGuid():N}.db");
    }

    [TearDown]
    public void TearDown()
    {
        SQLiteConnection.ClearAllPools();
        foreach (var path in new[] { databaseFile, databaseFile + "-wal", databaseFile + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Test]
    public async Task QuotedSourcePathIsStoredWithoutRewritingTheRow()
    {
        var factory = await TestDatabase.CreateAsync(databaseFile);
        await factory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO versiontable (versionID, versionTitle, versionSources) VALUES (1, 'keep', 'C:\\Old')"));
        await factory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO versiontable (versionID, versionTitle, versionSources) VALUES (2, 'other', 'C:\\Other')"));

        var quoted = TestPath.Native("C:\\Docs\"Archive's");
        await BackupDatabaseImport.RemapVersionSourcesAsync(factory,
            [new VersionDetails { Id = "1", Sources = TestPath.Native(@"C:\Old") }, new VersionDetails { Id = "2", Sources = TestPath.Native(@"C:\Other") }],
            [(TestPath.Native(@"C:\Old"), quoted)]);

        using var dbClient = factory.CreateDbClient();
        var title = await dbClient.ExecuteScalarAsync("SELECT versionTitle FROM versiontable WHERE versionID = 1");
        var sources = await dbClient.ExecuteScalarAsync("SELECT versionSources FROM versiontable WHERE versionID = 1");
        var otherTitle = await dbClient.ExecuteScalarAsync("SELECT versionTitle FROM versiontable WHERE versionID = 2");
        var otherSources = await dbClient.ExecuteScalarAsync("SELECT versionSources FROM versiontable WHERE versionID = 2");

        Assert.Multiple(() =>
        {
            Assert.That(title, Is.EqualTo("keep"));
            Assert.That(sources, Is.EqualTo(quoted));
            Assert.That(otherTitle, Is.EqualTo("other"));
            Assert.That(otherSources, Is.EqualTo(TestPath.Native(@"C:\Other")));
        });
    }

    [Test]
    public async Task RemappedSourceMovesVersionsConfigurationAndExclusions()
    {
        var factory = await TestDatabase.CreateAsync(databaseFile);
        await factory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO versiontable (versionID, versionSources) VALUES (1, 'D:\\')"));
        var configuration = new FakeConfigurationManager
        {
            SourceFolder = TestPath.Native(@"D:\"),
            ExcludeFolder = TestPath.Native(@"D:\Cache|\Photos\Raw"),
            ExcludeFile = TestPath.Native(@"D:\Photos\big.iso"),
        };

        await BackupDatabaseImport.RemapSourcesAsync(
            factory, configuration, [new VersionDetails { Id = "1", Sources = TestPath.Native(@"D:\") }], [(TestPath.Native(@"D:\"), TestPath.Native(@"E:\"))]);

        using var dbClient = factory.CreateDbClient();
        var sources = await dbClient.ExecuteScalarAsync("SELECT versionSources FROM versiontable WHERE versionID = 1");
        Assert.Multiple(() =>
        {
            Assert.That(sources, Is.EqualTo(TestPath.Native(@"E:\")));
            Assert.That(configuration.SourceFolder, Is.EqualTo(TestPath.Native(@"E:\")));
            Assert.That(configuration.ExcludeFolder, Is.EqualTo(TestPath.Native(@"E:\Cache|\Photos\Raw")));
            Assert.That(configuration.ExcludeFile, Is.EqualTo(TestPath.Native(@"E:\Photos\big.iso")));
        });
    }

    [Test]
    public async Task ConvertFileTypesRoundTripsBetweenLocalAndFtpStorageKinds()
    {
        var factory = await TestDatabase.CreateAsync(databaseFile);
        await factory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileType) VALUES (1, 1)");
        await factory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileType) VALUES (2, 2)");
        await factory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileType) VALUES (3, 6)");

        await BackupDatabaseImport.ConvertFileTypesForFtpImportAsync(factory);

        using (var dbClient = factory.CreateDbClient())
        {
            var ftpRegular = await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1");
            var ftpCompressed = await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 2");
            var ftpEncrypted = await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 3");
            Assert.Multiple(() =>
            {
                Assert.That(ftpRegular, Is.EqualTo(3));
                Assert.That(ftpCompressed, Is.EqualTo(4));
                Assert.That(ftpEncrypted, Is.EqualTo(5));
            });
        }

        await BackupDatabaseImport.ConvertFileTypesForLocalImportAsync(factory);

        using (var dbClient = factory.CreateDbClient())
        {
            var localRegular = await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1");
            var localCompressed = await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 2");
            var localEncrypted = await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 3");
            Assert.Multiple(() =>
            {
                Assert.That(localRegular, Is.EqualTo(1));
                Assert.That(localCompressed, Is.EqualTo(2));
                Assert.That(localEncrypted, Is.EqualTo(6));
            });
        }
    }

    [Test]
    public async Task ClearBackupHistoryRemovesAllVersionsFilesAndFolders()
    {
        var factory = await TestDatabase.CreateAsync(databaseFile);
        await factory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionDate) VALUES (1, '01-01-2021 00-00-00')");
        await factory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileType) VALUES (1, 1)");
        await factory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 1)");
        await factory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO filetable (fileID, fileName, filePath) VALUES (1, 'file.txt', '\\docs\\')"));
        await factory.ExecuteNonQueryAsync(TestPath.Native("INSERT INTO foldertable (id, folder) VALUES (1, '\\empty\\')"));
        await factory.ExecuteNonQueryAsync("INSERT INTO folderlink (folderid, versionid) VALUES (1, 1)");

        await BackupDatabaseImport.ClearBackupHistoryAsync(factory);

        using var dbClient = factory.CreateDbClient();
        foreach (var table in new[] { "versiontable", "filelink", "fileversiontable", "filetable", "folderlink", "foldertable" })
        {
            Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync($"SELECT COUNT(*) FROM {table}")), Is.Zero, table);
        }
    }
}
