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
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Engine.Utils;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

public class BackupTests
{
    private readonly TestClock clock = new();
    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private IFileCollectorServiceFactory fileCollectorServiceFactory;
    private IVersionQueryRepository versionQueryRepository;
    private IBackupMutationRepository backupMutationRepository;
    private VssClientMock vssClient;

    private string rootDir;

    [SetUp]
    public async Task Setup()
    {
        rootDir = Path.Combine(Path.GetTempPath(), "BSH.Test", $"backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);

        dbClientFactory = await TestDatabase.CreateAsync(Path.Combine(rootDir, "testdb.db"));

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();

        vssClient = new VssClientMock();
        versionQueryRepository = new VersionQueryRepository();
        backupMutationRepository = new BackupMutationRepository(dbClientFactory);

        var storageFactory = new StorageFactory(configurationManager);
        queryManager = new QueryManager(dbClientFactory, configurationManager, storageFactory);

        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            new System.Collections.Generic.List<Brightbits.BSH.Engine.Models.FolderTableRow>(),
            new System.Collections.Generic.List<Brightbits.BSH.Engine.Models.FileTableRow>()
            {
                new Brightbits.BSH.Engine.Models.FileTableRow()
                {
                    FileName = "test.txt",
                    FilePath = TestPath.Native("D:\\Meine Dokumente\\test.txt"),
                    FileRoot = TestPath.Native("D:\\Meine Dokumente"),
                    FileSize = 1024,
                    FileDateCreated = DateTime.Now,
                    FileDateModified = DateTime.Now,
                }
            }
        );
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(rootDir);
    }

    [Test]
    public void TestEmptySources()
    {
        var fs = new StorageMock();
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = "";
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var token = new CancellationTokenSource().Token;
        Assert.ThrowsAsync<NoSourceFolderSelectedException>(async () => await backupJob.BackupAsync(token));
    }

    [Test]
    public void TestFailMedium()
    {
        var fs = new StorageMock(failCheckMedium: true);
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\Meine Dokumente");
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var token = new CancellationTokenSource().Token;
        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await backupJob.BackupAsync(token));
    }

    [Test]
    public async Task TestSourcesWithSameFolderNameDoNotStartBackup()
    {
        // #787: both sources would be stored below \Eigene Bilder\ and overwrite each other.
        var fs = new StorageMock();
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("B:\\Eigene Bilder|D:\\Meine Dokumente|E:\\Eigene Bilder");
        backupJob.Title = "Blub";
        backupJob.Description = "";
        var observer = new JobReportStub();
        backupJob.AddObserver(observer);

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(fs.CopyFileToStorageCalls, Is.EqualTo(0));
        Assert.That(await queryManager.GetLastBackupAsync(), Is.Null);
        Assert.That(configurationManager.LastVersionDate, Is.Null.Or.Empty);
        Assert.That(backupJob.FileErrorList.Select(entry => entry.File.FileRoot),
            Is.EqualTo(new[] { TestPath.Native("B:\\Eigene Bilder"), TestPath.Native("E:\\Eigene Bilder") }));
        Assert.That(backupJob.FileErrorList.Select(entry => entry.Exception), Is.All.TypeOf<SourceRootCollisionException>());
        Assert.That(observer.ReportedStates, Does.Contain(JobState.ERROR));
        Assert.That(observer.ReportedStates, Does.Not.Contain(JobState.FINISHED));
    }

    [Test]
    public async Task TestSimpleFullAndIncremental()
    {
        var file = new FileTableRow
        {
            FileName = "test.txt",
            FilePath = "",
            FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
            FileSize = 1024,
            FileDateCreated = DateTime.Now,
            FileDateModified = DateTime.Now,
        };
        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock([], [file]);
        var fs = new StorageMock();
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\Meine Dokumente");
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        var version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version.Id, Is.EqualTo("1"));

        file.FileSize = 2048;
        await backupJob.BackupAsync(token);

        version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version.Id, Is.EqualTo("2"));
    }

    [TestCase(0, 0, TestName = "TestIncrementalReusesLegacyWholeSecondFileVersion")]
    [TestCase(1, 1, TestName = "TestIncrementalCopiesSameSizeFileModifiedAfterLegacyWholeSecond")]
    [Category("Smoke")]
    public async Task TestIncrementalWithLegacyWholeSecondFileVersion(int secondsElapsed, int expectedIncrementalCopies)
    {
        var modified = new DateTime(2024, 1, 2, 3, 4, 5, 456, DateTimeKind.Utc);
        var created = new DateTime(2024, 1, 2, 3, 0, 0, DateTimeKind.Utc);

        async Task RunBackupAsync(StorageMock storage, DateTime lastWriteTime)
        {
            var collectorFactory = new FileCollectorServiceFactoryMock(
                new List<FolderTableRow>(),
                new List<FileTableRow>
                {
                    new FileTableRow
                    {
                        FileName = "test.txt",
                        FilePath = "",
                        FileRoot = TestPath.Native("D:\\Meine Dokumente"),
                        FileSize = 1024,
                        FileDateCreated = created,
                        FileDateModified = lastWriteTime,
                    }
                });

            using var backupJob = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, collectorFactory, vssClient, versionQueryRepository, backupMutationRepository)
            {
                SourceFolder = TestPath.Native("D:\\Meine Dokumente"),
                Title = "Blub",
                Description = "",
            };

            await backupJob.BackupAsync(CancellationToken.None);
        }

        var initialStorage = new StorageMock();
        await RunBackupAsync(initialStorage, modified);
        Assert.That(initialStorage.CopyFileToStorageCalls, Is.EqualTo(1));

        // Older backups stored whole seconds, and the v8 migration only appended "Z".
        using var dbClient = dbClientFactory.CreateDbClient();
        var legacyRows = await dbClient.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileDateModified = '2024-01-02 03:04:05Z'");
        Assert.That(legacyRows, Is.EqualTo(1));

        var incrementalStorage = new StorageMock();
        await RunBackupAsync(incrementalStorage, modified.AddSeconds(secondsElapsed));

        Assert.That(incrementalStorage.CopyFileToStorageCalls, Is.EqualTo(expectedIncrementalCopies));
        var expectedVersions = 1 + expectedIncrementalCopies;
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(expectedVersions));
        // An unchanged backup only gets a new date.
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable WHERE versionStatus = 0")), Is.EqualTo(expectedVersions));
    }

    [Test]
    public async Task TestCompressedFull()
    {
        this.configurationManager.Compression = 1;

        var fs = new StorageMock();
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\Meine Dokumente");
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        var version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version.Id, Is.EqualTo("1"));
    }

    [Test]
    public async Task TestUsesCompressedCopyWhenCompressionIsEnabled()
    {
        configurationManager.Compression = 1;

        var fs = new StorageMock();
        using var backupJob = CreateBackupJobForSingleTempFile(fs, new VssClientMock(), ".txt");

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(fs.CopyFileToStorageCompressedCalls, Is.EqualTo(1));
        Assert.That(fs.CopyFileToStorageEncryptedCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task TestUsesEncryptedCopyWhenEncryptionIsEnabled()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "cc03e747a6afbbcbf8be7668acfebee5";

        var fs = new StorageMock();
        using var backupJob = CreateBackupJobForSingleTempFile(fs, new VssClientMock(), ".txt");
        backupJob.Password = "test123";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(fs.CopyFileToStorageEncryptedCalls, Is.EqualTo(1));
        Assert.That(fs.CopyFileToStorageCompressedCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task TestFtpStorageUsesStoredCopyFileType()
    {
        var fs = new StorageMock { Kind = StorageProviderKind.Ftp };
        using var backupJob = CreateBackupJobForSingleTempFile(fs, new VssClientMock(), ".txt");

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(await GetSingleFileTypeAsync(), Is.EqualTo(3));
    }

    [Test]
    public async Task TestFtpStorageUsesStoredCompressedFileType()
    {
        configurationManager.Compression = 1;

        var fs = new StorageMock { Kind = StorageProviderKind.Ftp };
        using var backupJob = CreateBackupJobForSingleTempFile(fs, new VssClientMock(), ".txt");

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(await GetSingleFileTypeAsync(), Is.EqualTo(4));
    }

    [Test]
    public async Task TestFtpStorageUsesStoredEncryptedFileType()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "cc03e747a6afbbcbf8be7668acfebee5";

        var fs = new StorageMock { Kind = StorageProviderKind.Ftp };
        using var backupJob = CreateBackupJobForSingleTempFile(fs, new VssClientMock(), ".txt");
        backupJob.Password = "test123";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(await GetSingleFileTypeAsync(), Is.EqualTo(5));
    }

    private async Task<int> GetSingleFileTypeAsync()
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        return Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable"));
    }

    [Test]
    public async Task TestUsesLongFilePathFallbackWhenPathIsTooLong()
    {
        var fs = new StorageMock(pathTooLong: true);
        using var backupJob = CreateBackupJobForSingleTempFile(fs, new VssClientMock(), ".txt");

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(fs.LastRemoteFile, Does.Contain("_LONGFILES_"));
    }

    [Test]
    public async Task TestRetriesWithVssAfterIoException()
    {
        var vss = new VssClientMock(shouldCopy: true);
        var fs = new StorageMock(throwIoOnFirstRegularCopy: true, requireSourceExists: true);
        using var backupJob = CreateBackupJobForSingleTempFile(fs, vss, ".txt");

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(vss.CopyCalls, Is.EqualTo(1));
        Assert.That(fs.CopyFileToStorageCalls, Is.EqualTo(2));
        Assert.That(fs.CopyFileToStorageCompressedCalls, Is.EqualTo(0));
        Assert.That(fs.CopyFileToStorageEncryptedCalls, Is.EqualTo(0));
        Assert.That(await GetSingleFileTypeAsync(), Is.EqualTo((int)FileTypeKind.RegularCopy));
        Assert.That(backupJob.FileErrorList, Is.Empty);
    }

    [Test]
    public async Task VssRetry_ShadowCopyFailure_ReportsTheFirstErrorOfTheFile()
    {
        var vss = new VssClientMock(shouldCopy: false);
        var fs = new StorageMock(throwIoOnFirstRegularCopy: true, requireSourceExists: true);
        using var backupJob = CreateBackupJobForSingleTempFile(fs, vss, ".txt");

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(vss.CopyCalls, Is.EqualTo(1));
        Assert.That(backupJob.FileErrorList, Has.Count.EqualTo(1));
        var error = backupJob.FileErrorList[0].Exception;
        Assert.That(error, Is.TypeOf<FileNotProcessedException>());
        Assert.That(error.InnerException, Is.TypeOf<IOException>());
        Assert.That(error.InnerException.Message, Is.EqualTo("Simulated IO failure"));
    }

    [Test]
    public async Task VssRetry_LeavesUnrelatedTempFileWithSameNameUnchanged([Values] bool shadowCopySucceeds)
    {
        var sourceFile = CreateTempFile(".txt");
        var unrelatedFile = Path.Combine(Path.GetTempPath(), Path.GetFileName(sourceFile));
        await File.WriteAllTextAsync(unrelatedFile, "unrelated");

        try
        {
            var vss = new VssClientMock(shadowCopySucceeds);
            var fs = new StorageMock(ioFailuresBeforeSuccess: 1, requireSourceExists: true);
            using var backupJob = CreateBackupJobForFile(fs, vss, sourceFile);

            await backupJob.BackupAsync(CancellationToken.None);

            Assert.That(backupJob.FileErrorList, Has.Count.EqualTo(shadowCopySucceeds ? 0 : 1));
            Assert.That(await File.ReadAllTextAsync(unrelatedFile), Is.EqualTo("unrelated"));
            AssertShadowCopyFolderRemoved(vss, sourceFile);
        }
        finally
        {
            File.Delete(unrelatedFile);
        }
    }

    [Test]
    public async Task VssRetry_KeepsSourceFileLocatedInTempFolder([Values] bool shadowCopySucceeds)
    {
        var sourceFile = Path.Combine(Path.GetTempPath(), $"bsh-source-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(sourceFile, "source");

        try
        {
            var vss = new VssClientMock(shadowCopySucceeds);
            var fs = new StorageMock(ioFailuresBeforeSuccess: 1, requireSourceExists: true);
            using var backupJob = CreateBackupJobForFile(fs, vss, sourceFile);

            await backupJob.BackupAsync(CancellationToken.None);

            Assert.That(backupJob.FileErrorList, Has.Count.EqualTo(shadowCopySucceeds ? 0 : 1));
            Assert.That(await File.ReadAllTextAsync(sourceFile), Is.EqualTo("source"));
            AssertShadowCopyFolderRemoved(vss, sourceFile);
        }
        finally
        {
            File.Delete(sourceFile);
        }
    }

    [TestCase(StorageProviderKind.LocalFileSystem, false, true, FileTypeKind.Compressed, false)]
    [TestCase(StorageProviderKind.Ftp, false, true, FileTypeKind.StoredCompressed, false)]
    [TestCase(StorageProviderKind.LocalFileSystem, true, false, FileTypeKind.Encrypted, false)]
    [TestCase(StorageProviderKind.Ftp, true, false, FileTypeKind.StoredEncrypted, false)]
    [TestCase(StorageProviderKind.LocalFileSystem, true, false, FileTypeKind.Encrypted, true)]
    public async Task VssRetry_KeepsConfiguredProtection(StorageProviderKind kind, bool encrypt, bool compress, FileTypeKind expectedFileType, bool nonIoFailure)
    {
        if (encrypt)
        {
            configurationManager.Encrypt = 1;
            configurationManager.EncryptPassMD5 = "cc03e747a6afbbcbf8be7668acfebee5";
        }

        if (compress)
        {
            configurationManager.Compression = 1;
        }

        var vss = new VssClientMock(shouldCopy: true);
        var fs = new StorageMock(ioFailuresBeforeSuccess: 1, throwNonIoOnFirstCopy: nonIoFailure, requireSourceExists: true) { Kind = kind };
        using var backupJob = CreateBackupJobForSingleTempFile(fs, vss, ".txt");
        if (encrypt)
        {
            backupJob.Password = "test123";
        }

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(vss.CopyCalls, Is.EqualTo(1));
        Assert.That(backupJob.FileErrorList, Is.Empty);
        Assert.That(fs.CopyFileToStorageCalls, Is.EqualTo(0));
        Assert.That(await GetSingleFileTypeAsync(), Is.EqualTo((int)expectedFileType));

        if (encrypt)
        {
            Assert.That(fs.CopyFileToStorageEncryptedCalls, Is.EqualTo(2));
            Assert.That(fs.CopyFileToStorageCompressedCalls, Is.EqualTo(0));
            Assert.That(fs.EncryptedPasswords, Is.EqualTo(new[] { "test123", "test123" }));
            AssertShadowCopySource(fs.EncryptedSourceFiles);
            return;
        }

        Assert.That(fs.CopyFileToStorageCompressedCalls, Is.EqualTo(2));
        Assert.That(fs.CopyFileToStorageEncryptedCalls, Is.EqualTo(0));
        AssertShadowCopySource(fs.CompressedSourceFiles);
    }

    [Test]
    public async Task VssRetry_EncryptedBackup_SecondFailure_DoesNotStorePlainCopy()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "cc03e747a6afbbcbf8be7668acfebee5";

        var vss = new VssClientMock(shouldCopy: true);
        var fs = new StorageMock(ioFailuresBeforeSuccess: 5, requireSourceExists: true);
        using var backupJob = CreateBackupJobForSingleTempFile(fs, vss, ".txt");
        backupJob.Password = "test123";

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(backupJob.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(vss.CopyCalls, Is.EqualTo(1));
        Assert.That(fs.CopyFileToStorageCalls, Is.EqualTo(0));
        Assert.That(fs.CopyFileToStorageCompressedCalls, Is.EqualTo(0));
        Assert.That(fs.CopyFileToStorageEncryptedCalls, Is.EqualTo(2));
        Assert.That(fs.EncryptedSourceFiles, Has.Count.EqualTo(2));
        Assert.That(File.Exists(fs.EncryptedSourceFiles[1]), Is.False);

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(0));
    }

    [Test]
    public async Task TestEncryptedFull()
    {
        this.configurationManager.Encrypt = 1;
        this.configurationManager.EncryptPassMD5 = "cc03e747a6afbbcbf8be7668acfebee5";

        var fs = new StorageMock();
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\Meine Dokumente");
        backupJob.Title = "Blub";
        backupJob.Description = "";
        backupJob.Password = "test123";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        var version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version.Id, Is.EqualTo("1"));
    }

    [Test]
    public async Task TestFullFail()
    {
        var fs = new StorageMock(false, true);

        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\Meine Dokumente");
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        Assert.That(backupJob.FileErrorList.Count, Is.Not.Zero);

        var version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version, Is.Null);
    }

    [Test]
    public async Task TestFullDrive()
    {
        var fs = new StorageMock();

        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\");
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var token = new CancellationTokenSource().Token;
        await backupJob.BackupAsync(token);

        var version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version.Id, Is.EqualTo("1"));
    }

    [Test]
    public async Task TestCancellation()
    {
        var fs = new StorageMock();
        using var backupJob = new BackupJob(fs, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository);
        backupJob.SourceFolder = TestPath.Native("D:\\Meine Dokumente");
        backupJob.Title = "Blub";
        backupJob.Description = "";

        var tokenSource = new CancellationTokenSource();
        var token = tokenSource.Token;
        await tokenSource.CancelAsync();

        await backupJob.BackupAsync(token);

        var version = await this.queryManager.GetLastBackupAsync();
        Assert.That(version, Is.Null);
    }

    [Test]
    public async Task FullBackup_ForcesNewPackagesForUnchangedFiles()
    {
        var modified = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Local);
        var created = new DateTime(2024, 1, 2, 3, 0, 0, DateTimeKind.Local);

        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            [],
            [
                new FileTableRow
                {
                    FileName = "stable.txt",
                    FilePath = "",
                    FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
                    FileSize = 2048,
                    FileDateCreated = created,
                    FileDateModified = modified,
                }
            ]);

        var storage = new StorageMock();
        using var first = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "first",
            Description = "",
        };
        await first.BackupAsync(CancellationToken.None);

        using var second = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "full",
            Description = "",
            FullBackup = true,
        };
        await second.BackupAsync(CancellationToken.None);

        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(2));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(2));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM filelink")), Is.EqualTo(2));
    }

    [Test]
    public async Task Backup_PersistsEmptyFolders()
    {
        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            [new FolderTableRow(TestPath.Native(@"D:\Meine Dokumente\empty"), TestPath.Native(@"D:\Meine Dokumente"))],
            [
                new FileTableRow
                {
                    FileName = "keep.txt",
                    FilePath = "",
                    FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
                    FileSize = 10,
                    FileDateCreated = DateTime.Now,
                    FileDateModified = DateTime.Now,
                }
            ]);

        var storage = new StorageMock();
        using var backupJob = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "folders",
            Description = "",
        };
        await backupJob.BackupAsync(CancellationToken.None);

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM foldertable")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderlink")), Is.EqualTo(1));
    }

    [Test]
    public async Task Backup_NoChanges_RefreshesTheDateWithoutCopyingFiles()
    {
        var modified = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Local);
        FileTableRow UnchangedFile() => new()
        {
            FileName = "same.txt",
            FilePath = "",
            FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
            FileSize = 100,
            FileDateCreated = modified,
            FileDateModified = modified,
        };

        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock([], [UnchangedFile()]);

        var storage = new StorageMock();
        using var first = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "first",
            Description = "",
            Clock = clock.Now,
        };
        await first.BackupAsync(CancellationToken.None);
        var version1 = await queryManager.GetLastBackupAsync();
        Assert.That(version1, Is.Not.Null);

        clock.Advance();
        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock([], [UnchangedFile()]);
        using var second = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "refresh",
            Description = "",
            Clock = clock.Now,
        };
        await second.BackupAsync(CancellationToken.None);

        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(1), "Unchanged file must not be recopied.");
        Assert.That((await queryManager.GetLastBackupAsync()).CreationDate, Is.GreaterThan(version1.CreationDate));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable WHERE versionStatus = 0")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(1));
    }

    [TestCase(StorageProviderKind.LocalFileSystem)]
    [TestCase(StorageProviderKind.Ftp)]
    public async Task Backup_AbortsWhenFreeSpaceClearlyInsufficient(StorageProviderKind storageKind)
    {
        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            [],
            [
                new FileTableRow
                {
                    FileName = "big.bin",
                    FilePath = "",
                    FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
                    FileSize = 5_000_000,
                    FileDateCreated = DateTime.Now,
                    FileDateModified = DateTime.Now,
                }
            ]);

        var storage = new StorageMock(freeSpaceBytes: 1000) { Kind = storageKind };
        var observer = new Helpers.JobReportStub();
        using var backupJob = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "disk",
            Description = "",
        };
        backupJob.AddObserver(observer);

        await backupJob.BackupAsync(CancellationToken.None);

        Assert.That(observer.ReportedStates, Does.Contain(JobState.ERROR));
        Assert.That(observer.InsufficientDiskSpaceCalls, Is.EqualTo(1));
        Assert.That(configurationManager.FreeSpace, Is.EqualTo("1000"), "the error shows this value");
        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(0));
        Assert.That(storage.DeletedDirectories, Is.Empty);
        Assert.That(configurationManager.LastVersionDate, Is.Null.Or.Empty);
        Assert.That(await queryManager.GetLastBackupAsync(), Is.Null);
    }

    [TestCase(false, 5_000_000)]
    [TestCase(true, 45_000_000)]
    public async Task Backup_DiskSpaceEstimateCountsOnlyFilesToCopy(bool fullBackup, long bytesToCopy)
    {
        var modified = new DateTime(2024, 6, 1, 8, 0, 0, DateTimeKind.Local);
        FileTableRow SourceFile(string name, double size) => new()
        {
            FileName = name,
            FilePath = "",
            FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
            FileSize = size,
            FileDateCreated = modified,
            FileDateModified = modified,
        };

        async Task<JobReportStub> RunBackupAsync(long freeSpaceBytes, bool full, params FileTableRow[] files)
        {
            var observer = new JobReportStub();
            using var job = new BackupJob(new StorageMock(freeSpaceBytes: freeSpaceBytes), dbClientFactory, queryManager, configurationManager, new FileCollectorServiceFactoryMock([], [.. files]), vssClient, versionQueryRepository, backupMutationRepository)
            {
                SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
                Title = "disk",
                Description = "",
                FullBackup = full,
            };
            job.AddObserver(observer);
            await job.BackupAsync(CancellationToken.None);
            return observer;
        }

        FileTableRow[] SecondRunFiles() => [SourceFile("unchanged.bin", 40_000_000), SourceFile("changed.bin", 2_000_000), SourceFile("new.bin", 3_000_000)];
        await RunBackupAsync(0, false, SourceFile("unchanged.bin", 40_000_000), SourceFile("changed.bin", 1_000));

        var requiredBytes = bytesToCopy + DiskSpacePreflight.DefaultSlackBytes;
        var tooSmall = await RunBackupAsync(requiredBytes - 1, fullBackup, SecondRunFiles());
        var largeEnough = await RunBackupAsync(requiredBytes, fullBackup, SecondRunFiles());

        Assert.That(tooSmall.InsufficientDiskSpaceCalls, Is.EqualTo(1));
        Assert.That(tooSmall.InsufficientDiskSpaceReports, Is.EqualTo(new[] { requiredBytes }));
        Assert.That(largeEnough.InsufficientDiskSpaceCalls, Is.EqualTo(0));
        Assert.That(largeEnough.ReportedStates, Does.Contain(JobState.FINISHED));
    }

    [TestCase(StorageProviderKind.LocalFileSystem, true)]
    [TestCase(StorageProviderKind.Ftp, false)]
    public async Task Backup_DiskFullWhileCopying_ReportsFullMediumOnlyForLocalStorage(StorageProviderKind kind, bool expectMediumFull)
    {
        var storage = new StorageMock { Kind = kind, CopyToStorageFailure = new IOException("Disk full", PlatformErrors.DiskFull) };

        var observer = await RunObservedBackupAsync(storage, new TwoFilesCollectorFactory(sourceUnreadable: false));

        Assert.That(observer.InsufficientDiskSpaceCalls, Is.EqualTo(1));
        Assert.That(observer.InsufficientDiskSpaceReports, Is.EqualTo(expectMediumFull ? new[] { 0L } : Array.Empty<long>()));
        Assert.That(observer.ReportedStates[^1], Is.EqualTo(JobState.CANCELED));
    }

    [TestCase(1, false, 1, true)]
    [TestCase(0, false, 0, true)]
    [TestCase(2, false, 0, false)]
    [TestCase(0, true, 0, true)]
    public async Task Backup_ReportsSavedWithFileErrorsOnlyForUsableNewVersion(int failingFiles, bool sourceUnreadable, int expectedReports, bool expectVersion)
    {
        // Without a working VSS client, each failed copy leaves one file error.
        var observer = await RunObservedBackupAsync(
            new StorageMock(ioFailuresBeforeSuccess: failingFiles), new TwoFilesCollectorFactory(sourceUnreadable));

        Assert.That(observer.SavedWithFileErrorsCalls, Is.EqualTo(expectedReports));
        Assert.That(await queryManager.GetLastBackupAsync(), expectVersion ? Is.Not.Null : Is.Null);
    }

    [Test]
    public void Backup_DoesNotReportSavedWithFileErrorsWhenDatabaseUploadFails()
    {
        var observer = new JobReportStub();
        var storage = new StorageMock(ioFailuresBeforeSuccess: 1) { OnUploadDatabaseFile = () => throw new IOException("Upload failed") };

        Assert.ThrowsAsync<DatabaseFileNotUpdatedException>(
            async () => await RunObservedBackupAsync(storage, new TwoFilesCollectorFactory(sourceUnreadable: false), observer));

        Assert.That(observer.SavedWithFileErrorsCalls, Is.Zero);
    }

    private async Task<JobReportStub> RunObservedBackupAsync(StorageMock storage, IFileCollectorServiceFactory collectorFactory, JobReportStub observer = null)
    {
        observer ??= new JobReportStub();
        using var job = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, collectorFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "observed",
            Description = "",
        };
        job.AddObserver(observer);
        await job.BackupAsync(CancellationToken.None);
        return observer;
    }

    private sealed class TwoFilesCollectorFactory(bool sourceUnreadable) : IFileCollectorServiceFactory
    {
        public IFileCollectorService Create()
        {
            var collector = new FileCollectorServiceMock([], [CreateFile("a.txt"), CreateFile("b.txt")]);
            if (sourceUnreadable)
            {
                collector.UnreadableFolders.Add(new FileExceptionEntry
                {
                    File = new FileTableRow { FileRoot = TestPath.Native(@"E:\Other"), FilePath = "", FileName = "" },
                    Exception = new UnauthorizedAccessException()
                });
            }

            return collector;
        }

        private static FileTableRow CreateFile(string name) => new()
        {
            FileName = name,
            FilePath = "",
            FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
            FileSize = 512,
            FileDateCreated = DateTime.Now,
            FileDateModified = DateTime.Now,
        };
    }

    [Test]
    public async Task Backup_UnchangedFile_LinksExistingPackageOnIncremental()
    {
        var modified = new DateTime(2024, 6, 1, 8, 0, 0, DateTimeKind.Local);
        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            [],
            [
                new FileTableRow
                {
                    FileName = "link.txt",
                    FilePath = "",
                    FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
                    FileSize = 512,
                    FileDateCreated = modified,
                    FileDateModified = modified,
                }
            ]);

        var storage = new StorageMock();
        using var first = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "v1",
            Description = "",
            Clock = clock.Now,
        };
        await first.BackupAsync(CancellationToken.None);

        clock.Advance();
        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            [],
            [
                new FileTableRow
                {
                    FileName = "link.txt",
                    FilePath = "",
                    FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
                    FileSize = 512,
                    FileDateCreated = modified,
                    FileDateModified = modified,
                },
                new FileTableRow
                {
                    FileName = "new.txt",
                    FilePath = "",
                    FileRoot = TestPath.Native(@"D:\Meine Dokumente"),
                    FileSize = 64,
                    FileDateCreated = DateTime.Now,
                    FileDateModified = DateTime.Now,
                }
            ]);

        using var second = new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vssClient, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = TestPath.Native(@"D:\Meine Dokumente"),
            Title = "v2",
            Description = "",
            Clock = clock.Now,
        };
        await second.BackupAsync(CancellationToken.None);

        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(2), "Only the new file should be copied on the second run.");

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM fileversiontable")), Is.EqualTo(2));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync(
            "SELECT COUNT(*) FROM filelink WHERE fileversionID = 1 AND versionID = 2")), Is.EqualTo(1));
    }

    private static void AssertShadowCopySource(IReadOnlyList<string> sourceFiles)
    {
        Assert.That(sourceFiles, Has.Count.EqualTo(2));
        Assert.That(sourceFiles[1], Is.Not.EqualTo(sourceFiles[0]).IgnoreCase);
        Assert.That(File.Exists(sourceFiles[0]), Is.True);
        Assert.That(File.Exists(sourceFiles[1]), Is.False);
    }

    private static void AssertShadowCopyFolderRemoved(VssClientMock vss, string sourceFile)
    {
        Assert.That(vss.DestinationFiles, Has.Count.EqualTo(1));
        // Restore finds the entry in a compressed backup by the original file name.
        Assert.That(Path.GetFileName(vss.DestinationFiles[0]), Is.EqualTo(Path.GetFileName(sourceFile)));
        Assert.That(Directory.Exists(Path.GetDirectoryName(vss.DestinationFiles[0])), Is.False);
    }

    private BackupJob CreateBackupJobForSingleTempFile(StorageMock storage, VssClientMock vss, string extension)
    {
        return CreateBackupJobForFile(storage, vss, CreateTempFile(extension));
    }

    private BackupJob CreateBackupJobForFile(StorageMock storage, VssClientMock vss, string filePath)
    {
        var fileInfo = new FileInfo(filePath);

        fileCollectorServiceFactory = new FileCollectorServiceFactoryMock(
            new List<FolderTableRow>(),
            new List<FileTableRow>
            {
                new FileTableRow
                {
                    FileName = fileInfo.Name,
                    FilePath = "",
                    FileRoot = fileInfo.DirectoryName,
                    FileSize = fileInfo.Length,
                    FileDateCreated = fileInfo.CreationTime,
                    FileDateModified = fileInfo.LastWriteTime,
                }
            });

        return new BackupJob(storage, dbClientFactory, queryManager, configurationManager, fileCollectorServiceFactory, vss, versionQueryRepository, backupMutationRepository)
        {
            SourceFolder = fileInfo.DirectoryName,
            Title = "Blub",
            Description = "",
        };
    }

    private string CreateTempFile(string extension)
    {
        var testFilesDir = Path.Combine(rootDir, "testfiles");
        Directory.CreateDirectory(testFilesDir);

        var testFile = Path.Combine(testFilesDir, $"{Guid.NewGuid()}{extension}");
        var content = new string('a', 256);
        File.WriteAllText(testFile, content);
        return testFile;
    }
}
