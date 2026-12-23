// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data.SQLite;
using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;
using BSH.Test.Fakes;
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
        var factory = new DbClientFactory();
        await factory.InitializeAsync(databaseFile);
        await factory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionTitle, versionSources) VALUES (1, 'keep', 'C:\\Old')");
        await factory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionTitle, versionSources) VALUES (2, 'other', 'C:\\Other')");

        const string quoted = "C:\\Docs\"Archive's";
        await BackupDatabaseImport.RemapVersionSourcesAsync(factory,
            [new VersionDetails { Id = "1", Sources = @"C:\Old" }, new VersionDetails { Id = "2", Sources = @"C:\Other" }],
            [(@"C:\Old", quoted)]);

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
            Assert.That(otherSources, Is.EqualTo(@"C:\Other"));
        });
    }

    [Test]
    public async Task RemappedSourceMovesVersionsConfigurationAndExclusions()
    {
        var factory = new DbClientFactory();
        await factory.InitializeAsync(databaseFile);
        await factory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionSources) VALUES (1, 'D:\\')");
        var configuration = new FakeConfigurationManager
        {
            SourceFolder = @"D:\",
            ExcludeFolder = @"D:\Cache|\Photos\Raw",
            ExcludeFile = @"D:\Photos\big.iso",
        };

        await BackupDatabaseImport.RemapSourcesAsync(
            factory, configuration, [new VersionDetails { Id = "1", Sources = @"D:\" }], [(@"D:\", @"E:\")]);

        using var dbClient = factory.CreateDbClient();
        var sources = await dbClient.ExecuteScalarAsync("SELECT versionSources FROM versiontable WHERE versionID = 1");
        Assert.Multiple(() =>
        {
            Assert.That(sources, Is.EqualTo(@"E:\"));
            Assert.That(configuration.SourceFolder, Is.EqualTo(@"E:\"));
            Assert.That(configuration.ExcludeFolder, Is.EqualTo(@"E:\Cache|\Photos\Raw"));
            Assert.That(configuration.ExcludeFile, Is.EqualTo(@"E:\Photos\big.iso"));
        });
    }

    [Test]
    public async Task ConvertFileTypesRoundTripsBetweenLocalAndFtpStorageKinds()
    {
        var factory = new DbClientFactory();
        await factory.InitializeAsync(databaseFile);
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
    public async Task ClearBackupHistoryRemovesVersionsLinksAndFileVersions()
    {
        var factory = new DbClientFactory();
        await factory.InitializeAsync(databaseFile);
        await factory.ExecuteNonQueryAsync("INSERT INTO versiontable (versionID, versionDate) VALUES (1, '01-01-2021 00-00-00')");
        await factory.ExecuteNonQueryAsync("INSERT INTO fileversiontable (fileversionID, fileType) VALUES (1, 1)");
        await factory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 1)");

        await BackupDatabaseImport.ClearBackupHistoryAsync(factory);

        using var dbClient = factory.CreateDbClient();
        var versions = Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable"));
        var links = Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink"));
        var fileVersions = Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable"));

        Assert.Multiple(() =>
        {
            Assert.That(versions, Is.EqualTo(0));
            Assert.That(links, Is.EqualTo(0));
            Assert.That(fileVersions, Is.EqualTo(0));
        });
    }
}
