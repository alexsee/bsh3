// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;
using System.Data;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

public class BackupDatabaseImportTests
{
    [Test]
    public void SuccessfulDownloadReplacesDatabaseAndRemovesOldSidecars()
    {
        var directory = Directory.CreateTempSubdirectory("bsh-test-import-").FullName;
        try
        {
            var destination = Path.Combine(directory, "backup.bshdb");
            File.WriteAllText(destination, "old database");
            File.WriteAllText(destination + "-wal", "old journal");
            File.WriteAllText(destination + "-shm", "old shared memory");
            using var storage = new StorageMock();

            BackupDatabaseImport.DownloadFromStorage(storage, destination);

            Assert.That(File.ReadAllText(destination), Is.Empty);
            Assert.That(storage.CopiedFromStorageRemoteFiles, Is.EqualTo(new[] { "backup.bshdb" }));
            Assert.That(Directory.GetFiles(directory), Is.EqualTo(new[] { destination }));
        }
        finally
        {
            TempDirectory.DeleteBestEffort(directory);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DownloadUsesThePreviousDatabaseButNeverTheIncompleteUpload(bool previousExists)
    {
        var directory = Directory.CreateTempSubdirectory("bsh-test-import-").FullName;
        try
        {
            var destination = Path.Combine(directory, "local.bshdb");
            await File.WriteAllTextAsync(destination, "local");
            var files = new ConcurrentDictionary<string, byte[]> { ["/backups/backup.bshdb.tmp"] = Encoding.UTF8.GetBytes("incomplete") };
            if (previousExists)
            {
                files["/backups/backup.bshdb.old"] = Encoding.UTF8.GetBytes("previous");
            }

            await using var server = new VersionMarkerFtpServer("7") { Files = files };
            using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 0);
            storage.Open();

            if (previousExists)
            {
                BackupDatabaseImport.DownloadFromStorage(storage, destination);
            }
            else
            {
                Assert.Throws<FileNotFoundException>(() => BackupDatabaseImport.DownloadFromStorage(storage, destination));
            }

            Assert.That(await File.ReadAllTextAsync(destination), Is.EqualTo(previousExists ? "previous" : "local"));
        }
        finally
        {
            TempDirectory.DeleteBestEffort(directory);
        }
    }

    [Test]
    public async Task FailedDownloadPreservesTheCurrentDatabase()
    {
        var directory = Directory.CreateTempSubdirectory("bsh-test-import-").FullName;
        try
        {
            var destination = Path.Combine(directory, "backup.bshdb");
            await File.WriteAllTextAsync(destination, "current backup");
            using var storage = new StorageMock(failAllCopies: true);

            Assert.Throws<IOException>(() => BackupDatabaseImport.DownloadFromStorage(storage, destination));
            Assert.That(await File.ReadAllTextAsync(destination), Is.EqualTo("current backup"));
            Assert.That(Directory.GetFiles(directory), Is.EqualTo(new[] { destination }));
        }
        finally
        {
            TempDirectory.DeleteBestEffort(directory);
        }
    }

    [Test]
    public async Task RemapVersionSourcesAppliesTheMostSpecificMappingOnce()
    {
        var directory = Directory.CreateTempSubdirectory("bsh-test-import-").FullName;
        try
        {
            var dbClientFactory = new DbClientFactory();
            await dbClientFactory.InitializeAsync(Path.Combine(directory, "backup.bshdb"));
            var sources = TestPath.Native(@"C:\|c:\Docs\Child|C:\DocsArchive|E:\Photos\Trip|E:\PhotosOld|C:\Music\Albums|Z:\Unmapped");
            using var dbClient = dbClientFactory.CreateDbClient();
            await dbClient.ExecuteNonQueryAsync(CommandType.Text,
                "INSERT INTO versiontable (versionID, versionSources) VALUES (1, @sources)", [("sources", sources)]);

            await BackupDatabaseImport.RemapVersionSourcesAsync(dbClientFactory,
                [new VersionDetails { Id = "1", Sources = sources }],
                [(TestPath.Native(@"C:\"), TestPath.Native(@"D:\")), (TestPath.Native(@"C:\Docs"), TestPath.Native(@"E:\Docs")), (TestPath.Native(@"E:\"), TestPath.Native(@"F:\")), (TestPath.Native(@"E:\Photos"), TestPath.Native(@"G:\Photos")),
                 (TestPath.Native(@"C:\Music"), TestPath.Native(@"C:\Music"))]);

            var remappedSources = await dbClient.ExecuteScalarAsync("SELECT versionSources FROM versiontable WHERE versionID = 1");
            Assert.That(remappedSources, Is.EqualTo(TestPath.Native(@"D:\|E:\Docs\Child|D:\DocsArchive|G:\Photos\Trip|F:\PhotosOld|C:\Music\Albums|Z:\Unmapped")));
        }
        finally
        {
            DbClientFactory.ClosePool();
            TempDirectory.DeleteBestEffort(directory);
        }
    }
}
