// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Repo;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

public class DatabaseSchemaUpgradeTests
{
    [TestCase("1")]
    [TestCase("7")]
    [TestCase("8")]
    [TestCase("9")]
    [TestCase("10")]
    [TestCase("11")]
    public async Task InitializeAsync_UpgradesPriorSchemaAndKeepsEngineReadable(string schemaVersion)
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync(schemaVersion);

        var migration = new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager);
        await migration.InitializeAsync();

        Assert.That(fixture.ConfigurationManager.DBVersion, Is.EqualTo(LegacyBackupDatabaseBuilder.CurrentSchemaVersion));

        var reloadedConfiguration = new ConfigurationManager(fixture.DbFactory);
        await reloadedConfiguration.InitializeAsync();

        Assert.That(reloadedConfiguration.DBVersion, Is.EqualTo(LegacyBackupDatabaseBuilder.CurrentSchemaVersion));
        Assert.That(reloadedConfiguration.SourceFolder, Is.EqualTo(LegacyBackupDatabaseBuilder.SourceFolder));
        Assert.That(reloadedConfiguration.BackupFolder, Is.EqualTo(LegacyBackupDatabaseBuilder.BackupFolder));

        var queryManager = new QueryManager(fixture.DbFactory, reloadedConfiguration, new StorageFactoryMock());
        var versions = queryManager.GetVersions();

        Assert.That(versions, Has.Count.EqualTo(1));
        Assert.That(versions[0].Id, Is.EqualTo("1"));
        Assert.That(versions[0].Title, Is.EqualTo(LegacyBackupDatabaseBuilder.VersionTitle));
        Assert.That(versions[0].Description, Is.EqualTo(LegacyBackupDatabaseBuilder.VersionDescription));
        Assert.That(versions[0].CreationDate, Is.EqualTo(new DateTime(2021, 1, 1)));
        Assert.That(versions[0].ValidSince, Is.Null, "The start of an existing backup is unknown.");
        var file = (await queryManager.GetFilesByVersionAsync("1", TestPath.Native(@"\Documents\"))).Single();
        Assert.That(queryManager.GetFileNameFromDrive(file), Does.Contain(LegacyBackupDatabaseBuilder.VersionDate));
        await AssertLookupIndexesExistAsync(fixture.DbFactory);
    }

    [Test]
    public async Task DbClientFactory_CreatesNewDatabaseWithCurrentSchemaVersion()
    {
        var directory = Path.Combine(Path.GetTempPath(), "BSH.Test", "new-database-" + Guid.NewGuid().ToString("N"));

        try
        {
            var dbFactory = new DbClientFactory();
            await dbFactory.InitializeAsync(Path.Combine(directory, "backupservicehome.bshdb"));

            using var dbClient = dbFactory.CreateDbClient();
            Assert.That(
                await dbClient.ExecuteScalarAsync("SELECT GROUP_CONCAT(confProperty || '=' || confValue) FROM configuration"),
                Is.EqualTo("dbversion=" + LegacyBackupDatabaseBuilder.CurrentSchemaVersion));
        }
        finally
        {
            DbClientFactory.ClosePool();
            TempDirectory.DeleteBestEffort(directory);
        }
    }

    [Test]
    public async Task InitializeAsync_MarksFileDatesAsUtcOnceWhenUpgradingFromSchema7()
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("7");
        await fixture.DbFactory.ExecuteNonQueryAsync(
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileDateModified, fileDateCreated, fileSize, filePackage, fileID) VALUES " +
            "(2, 1, 1, '2021-02-02 10:00:00Z', '2021-02-01 09:00:00Z', 1, 1, 1)");

        // The second run repeats the step, as if the application stopped before it saved the new schema version.
        for (var run = 1; run <= 2; run++)
        {
            fixture.ConfigurationManager.DBVersion = "7";
            await new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager).InitializeAsync();

            using var dbClient = fixture.DbFactory.CreateDbClient();
            Assert.That(
                await dbClient.ExecuteScalarAsync("SELECT GROUP_CONCAT(fileversionID || ':' || fileDateModified || '|' || fileDateCreated) FROM fileversiontable"),
                Is.EqualTo("1:2021-01-01 00:00:00Z|2021-01-01 00:00:00Z,2:2021-02-02 10:00:00Z|2021-02-01 09:00:00Z"),
                $"run {run}");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InitializeAsync_AddsTheStartOfBackupsToExistingRows(bool stoppedAfterAddingTheColumn)
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("10");
        await fixture.DbFactory.ExecuteNonQueryAsync(
            "INSERT INTO versiontable (versionID, versionDate, versionType, versionStatus, versionStable) VALUES " +
            "(2, '02-01-2021 00-00-00', 1, 0, 0), (3, '03-01-2021 00-00-00', 1, 2, 0), (4, '04-01-2021 00-00-00', 1, -2, 0)");
        if (stoppedAfterAddingTheColumn)
        {
            await fixture.DbFactory.ExecuteNonQueryAsync("ALTER TABLE versiontable ADD versionValidSince VARCHAR(255)");
        }

        await new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager).InitializeAsync();

        Assert.That(fixture.ConfigurationManager.DBVersion, Is.EqualTo(LegacyBackupDatabaseBuilder.CurrentSchemaVersion));
        var queryManager = new QueryManager(fixture.DbFactory, fixture.ConfigurationManager, new StorageFactoryMock());
        using var dbClient = fixture.DbFactory.CreateDbClient();
        Assert.That(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable WHERE versionValidSince IS NULL"), Is.EqualTo(4));

        await new BackupMutationRepository(fixture.DbFactory).RenameVersionDateAsync(dbClient, 2, "05-01-2021 00-00-00");

        var versions = queryManager.GetVersions();
        Assert.That(versions.Select(version => version.Id), Is.EqualTo(new[] { "2", "1" }));
        Assert.That(versions[0].ValidSince, Is.EqualTo(new DateTime(2021, 1, 2)));
        Assert.That(versions[0].CreationDate, Is.EqualTo(new DateTime(2021, 1, 5)));
        Assert.That(versions[1].ValidSince, Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InitializeAsync_MovesFolderNamesFromExtraRowsToTheFiles(bool stoppedAfterTheFirstChanges)
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("11");

        // Backup 2 got a new date, so row 3 holds the name of its folder. Backup 5 has an own file and one from
        // the folder of an unfinished backup in row 6. Backup 7 is unfinished.
        await fixture.DbFactory.ExecuteNonQueryAsync(
            "INSERT INTO versiontable (versionID, versionDate, versionTitle, versionDescription, versionType, versionStatus, versionStable, versionSources, versionValidSince) VALUES " +
            "(2, '09-01-2021 00-00-00', '', '', 1, 0, 0, '', '02-01-2021 00-00-00'), (3, '02-01-2021 00-00-00', '', '', 1, -2, 0, '', NULL), " +
            "(5, '05-01-2021 00-00-00', '', '', 1, 0, 0, '', NULL), (6, '04-01-2021 00-00-00', '', '', 1, -5, 0, '', NULL), " +
            "(7, '10-01-2021 00-00-00', '', '', 1, 2, 0, '', NULL); " +
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileDateModified, fileDateCreated, fileSize, filePackage, fileID) VALUES " +
            "(2, 1, 1, '2021-01-01', '2021-01-01', 1, 3, 1), (3, 1, 1, '2021-01-01', '2021-01-01', 1, 5, 1), " +
            "(4, 1, 1, '2021-01-01', '2021-01-01', 1, 6, 1), (5, 2, 1, '2021-01-01', '2021-01-01', 1, 7, 1)");
        if (stoppedAfterTheFirstChanges)
        {
            await fixture.DbFactory.ExecuteNonQueryAsync(
                "ALTER TABLE fileversiontable ADD fileFolder TEXT; " +
                "UPDATE fileversiontable SET fileFolder = (SELECT versionDate FROM versiontable WHERE versionID = filePackage); " +
                "UPDATE fileversiontable SET filePackage = 2 WHERE filePackage = 3");
        }

        await new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager).InitializeAsync();

        using var dbClient = fixture.DbFactory.CreateDbClient();
        Assert.That(
            await dbClient.ExecuteScalarAsync("SELECT GROUP_CONCAT(fileversionID || ':' || filePackage || ':' || substr(fileFolder, 1, 2)) FROM fileversiontable"),
            Is.EqualTo("1:1:01,2:2:02,3:5:05,4:5:04,5:7:10"));
        Assert.That(await dbClient.ExecuteScalarAsync("SELECT GROUP_CONCAT(versionID || ':' || versionStatus) FROM versiontable"), Is.EqualTo("1:0,2:0,3:1,5:0,6:1,7:2"));
        Assert.That(await dbClient.ExecuteScalarAsync("SELECT versionValidSince FROM versiontable WHERE versionID = 2"), Is.EqualTo("02-01-2021 00-00-00"));
    }

    [Test]
    public async Task InitializeAsync_AddsLookupIndexesWhenUpgradingFromSchema9()
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("9");

        var migration = new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager);
        await migration.InitializeAsync();

        await AssertLookupIndexesExistAsync(fixture.DbFactory);

        using var dbClient = fixture.DbFactory.CreateDbClient();
        dbClient.BeginTransaction();
        for (var fileId = 2; fileId <= 250; fileId++)
        {
            await dbClient.ExecuteNonQueryAsync(
                CommandType.Text,
                "INSERT INTO filetable (fileID, fileName, filePath) VALUES (@fileID, @fileName, @filePath)",
                [("fileID", fileId), ("fileName", $"file{fileId}.txt"), ("filePath", TestPath.Native("\\Documents\\"))]);
            await dbClient.ExecuteNonQueryAsync(
                CommandType.Text,
                "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename) VALUES (@fileversionID, 1, 1, '', '2021-01-01 00:00:00', '2021-01-01 00:00:00', @fileSize, 1, @fileID, NULL)",
                [("fileversionID", fileId), ("fileSize", 100d + fileId), ("fileID", fileId)]);
        }

        dbClient.CommitTransaction();

        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "EXPLAIN QUERY PLAN SELECT fileversionID FROM fileversiontable WHERE fileID = @fileID AND fileStatus = 1 AND fileSize = @fileSize AND datetime(fileDateModified) = datetime(@fileDateModified) ORDER BY fileversionID DESC LIMIT 1",
            [("fileID", 42L), ("fileSize", 142d), ("fileDateModified", new DateTime(2021, 1, 1))]);

        var plan = new StringBuilder();
        while (await reader.ReadAsync())
        {
            plan.Append(reader["detail"]).Append(' ');
        }

        Assert.That(plan.ToString(), Does.Contain("fileIdIndex"));
    }

    private static async Task AssertLookupIndexesExistAsync(IDbClientFactory dbFactory)
    {
        using var dbClient = dbFactory.CreateDbClient();
        foreach (var indexName in new[] { "fileIdIndex", "filelinkVersionIndex", "filelinkFileVersionIndex" })
        {
            var count = await dbClient.ExecuteScalarAsync(
                CommandType.Text,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = @name",
                [("name", indexName)]);
            Assert.That(Convert.ToInt32(count), Is.EqualTo(1), indexName);
        }
    }

    [Test]
    public async Task InitializeAsync_ThrowsWhenDatabaseVersionIsNewerThanSupported()
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("99");
        var before = await File.ReadAllBytesAsync(fixture.DatabasePath);

        var migration = new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager);

        Assert.ThrowsAsync<DatabaseIncompatibleException>(async () => await migration.InitializeAsync());
        Assert.That(Directory.GetFiles(fixture.DirectoryPath, "*.bak"), Is.Empty);
        Assert.That(await File.ReadAllBytesAsync(fixture.DatabasePath), Is.EqualTo(before));
        Assert.That(fixture.ConfigurationManager.DBVersion, Is.EqualTo("99"));
    }

    [Test]
    public async Task InitializeAsync_BacksUpDatabaseBeforeChangingSchema()
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("8");

        var migration = new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager);
        await migration.InitializeAsync();

        var backups = Directory.GetFiles(fixture.DirectoryPath, "*.bshdb.*.bak");
        Assert.That(backups, Has.Length.EqualTo(1));

        var backupFactory = new DbClientFactory();
        await backupFactory.InitializeAsync(backups[0]);
        var backupConfiguration = new ConfigurationManager(backupFactory);
        await backupConfiguration.InitializeAsync();

        Assert.That(backupConfiguration.DBVersion, Is.EqualTo("8"));
        Assert.That(fixture.ConfigurationManager.DBVersion, Is.EqualTo(LegacyBackupDatabaseBuilder.CurrentSchemaVersion));
    }

    [Test]
    public async Task InitializeAsync_DoesNotBackUpCurrentSchema()
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync(LegacyBackupDatabaseBuilder.CurrentSchemaVersion);

        var migration = new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager);
        await migration.InitializeAsync();

        Assert.That(Directory.GetFiles(fixture.DirectoryPath, "*.bak"), Is.Empty);
        Assert.That(fixture.ConfigurationManager.DBVersion, Is.EqualTo(LegacyBackupDatabaseBuilder.CurrentSchemaVersion));
    }

    [Test]
    public async Task InitializeAsync_ThrowsWhenDatabaseVersionIsNotNumeric()
    {
        await using var fixture = await SchemaUpgradeFixture.CreateAsync("1");
        fixture.ConfigurationManager.DBVersion = "not-a-version";

        var migration = new DbMigrationService(fixture.DbFactory, fixture.ConfigurationManager);

        Assert.ThrowsAsync<DatabaseIncompatibleException>(async () => await migration.InitializeAsync());
    }

    [Test]
    public async Task InitializeAsync_StillBacksUpWhenTheCheckpointFails()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bsh-checkpoint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "backupservicehome.bshdb");
        await File.WriteAllTextAsync(database, "database");

        try
        {
            var configuration = new FakeConfigurationManager { DBVersion = "8" };
            var migration = new DbMigrationService(new ThrowingDbClientFactory(database), configuration);

            Assert.ThrowsAsync<IOException>(async () => await migration.InitializeAsync());

            Assert.That(Directory.GetFiles(directory, "*.bak"), Has.Length.EqualTo(1));
            Assert.That(configuration.DBVersion, Is.EqualTo("8"));
            Assert.That(await File.ReadAllTextAsync(database), Is.EqualTo("database"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class ThrowingDbClientFactory : IDbClientFactory
    {
        public ThrowingDbClientFactory(string databaseFile)
        {
            DatabaseFile = databaseFile;
        }

        public string DatabaseFile { get; }

        public DbClient CreateDbClient()
        {
            throw new IOException("database is busy");
        }

        public Task InitializeAsync(string databaseFile)
        {
            return Task.CompletedTask;
        }

        public Task ExecuteNonQueryAsync(string query)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class SchemaUpgradeFixture : IAsyncDisposable
    {
        private SchemaUpgradeFixture(string directoryPath, IDbClientFactory dbFactory, ConfigurationManager configurationManager)
        {
            DirectoryPath = directoryPath;
            DbFactory = dbFactory;
            ConfigurationManager = configurationManager;
        }

        public string DirectoryPath { get; }

        public string DatabasePath => Path.Combine(DirectoryPath, "backupservicehome.bshdb");

        public IDbClientFactory DbFactory { get; }

        public ConfigurationManager ConfigurationManager { get; }

        public static async Task<SchemaUpgradeFixture> CreateAsync(string schemaVersion)
        {
            var directoryPath = Path.Combine(Path.GetTempPath(), "BSH.Test", "schema-upgrade-" + Guid.NewGuid().ToString("N"));
            var databasePath = Path.Combine(directoryPath, "backupservicehome.bshdb");

            DbClientFactory.ClosePool();
            await LegacyBackupDatabaseBuilder.CreateAsync(databasePath, schemaVersion);

            var dbClientFactory = new DbClientFactory();
            await dbClientFactory.InitializeAsync(databasePath);

            var configurationManager = new ConfigurationManager(dbClientFactory);
            await configurationManager.InitializeAsync();

            return new SchemaUpgradeFixture(directoryPath, dbClientFactory, configurationManager);
        }

        public ValueTask DisposeAsync()
        {
            DbClientFactory.ClosePool();
            TempDirectory.DeleteBestEffort(DirectoryPath);
            return ValueTask.CompletedTask;
        }
    }
}
