// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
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

public class EditTests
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
        databaseDirectory = Directory.CreateTempSubdirectory("bsh-test-edit-").FullName;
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
    public async Task TestEditClearsEncryptionMetadataAfterSuccessfulRun()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";

        const string versionDate = "01-01-2021 00-00-00";
        await SeedVersionAsync(1, versionDate);
        await SeedEditableFileAsync(1, 1, 1, "plain-encrypted.txt", @"\docs\", 5, "");
        await SeedEditableFileAsync(2, 2, 1, "compressed-encrypted.txt", @"\docs\", 6, "long-name.bin");

        var storage = new RecordingEditStorage();
        using var editJob = CreateEditJob(storage);
        editJob.Password = "test123";
        var observer = new JobReportStub();
        editJob.AddObserver(observer);

        await editJob.EditAsync();

        Assert.That(editJob.FileErrorList, Is.Empty);
        Assert.That(observer.ReportedProgress, Is.EqualTo(new[] { (0, 0), (2, 0), (2, 0), (2, 1) }));
        Assert.That(configurationManager.Encrypt, Is.EqualTo(0));
        Assert.That(configurationManager.EncryptPassMD5, Is.Empty);
        Assert.That(storage.DecryptedFiles, Has.Count.EqualTo(2));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1")), Is.EqualTo(3));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 2")), Is.EqualTo(1));
    }

    [Test]
    public async Task TestEditPreservesEncryptionMetadataWhenAnyFileFails()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";

        const string versionDate = "01-01-2021 00-00-00";
        await SeedVersionAsync(1, versionDate);
        await SeedEditableFileAsync(1, 1, 1, "fails.txt", @"\docs\", 5, "");
        await SeedEditableFileAsync(2, 2, 1, "succeeds.txt", @"\docs\", 6, "");

        var failingRemoteFile = versionDate + @"\docs\" + "fails.txt";
        var storage = new RecordingEditStorage([failingRemoteFile]);
        using var editJob = CreateEditJob(storage);
        editJob.Password = "test123";

        await editJob.EditAsync();

        Assert.That(editJob.FileErrorList.Count, Is.EqualTo(1));
        Assert.That(configurationManager.Encrypt, Is.EqualTo(1));
        Assert.That(configurationManager.EncryptPassMD5, Is.EqualTo("existing-hash"));
        Assert.That(storage.DecryptedFiles, Has.Count.EqualTo(1));
        Assert.That(storage.DecryptedFiles, Does.Not.Contain(failingRemoteFile));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1")), Is.EqualTo(5));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 2")), Is.EqualTo(1));
    }

    [Test]
    public async Task Edit_WhenStorageReturnsFalse_DoesNotChangeFileTypeOrEncryptionMetadata()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";

        const string versionDate = "01-01-2021 00-00-00";
        await SeedVersionAsync(1, versionDate);
        await SeedEditableFileAsync(1, 1, 1, "fails.txt", @"\docs\", 5, "");

        var remoteFile = versionDate + @"\docs\fails.txt";
        var storage = new RecordingEditStorage(filesToReturnFalse: [remoteFile]);
        using var editJob = CreateEditJob(storage);
        editJob.Password = "test123";

        await editJob.EditAsync();

        Assert.That(editJob.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(configurationManager.Encrypt, Is.EqualTo(1));
        Assert.That(configurationManager.EncryptPassMD5, Is.EqualTo("existing-hash"));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1")), Is.EqualTo(5));
    }

    [Test]
    public void Edit_FailsWhenMediumUnavailable()
    {
        var storage = new StorageMock(failCheckMedium: true);
        using var editJob = CreateEditJob(storage);

        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await editJob.EditAsync());
    }

    [Test]
    public async Task Edit_WhenCanceled_KeepsFinishedFilesAndLeavesTheOthersEncrypted()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedEditableFileAsync(1, 1, 1, "first.txt", @"\docs\", 6, "");
        await SeedEditableFileAsync(2, 2, 1, "second.txt", @"\docs\", 6, "");

        using var cancellation = new CancellationTokenSource();
        var storage = new StorageMock();
        using var editJob = CreateEditJob(storage);
        var observer = new JobReportStub { OnReportFileProgress = _ => cancellation.Cancel() };
        editJob.AddObserver(observer);

        await editJob.EditAsync(cancellation.Token);

        Assert.That(storage.DecryptedFiles, Has.Count.EqualTo(1));
        Assert.That(storage.DeletedEncrypted, Is.EqualTo(storage.DecryptedFiles));
        Assert.That(await GetFileTypeAsync(1), Is.EqualTo(1));
        Assert.That(await GetFileTypeAsync(2), Is.EqualTo(6));
        Assert.That(configurationManager.Encrypt, Is.EqualTo(1));
        Assert.That(configurationManager.EncryptPassMD5, Is.EqualTo("existing-hash"));
        Assert.That(storage.UploadDatabaseFileCalls, Is.EqualTo(1), "The medium needs the new file types.");
        Assert.That(observer.ReportedStates[^1], Is.EqualTo(JobState.CANCELED));
    }

    [Test]
    public async Task Edit_CommitsFileTypeBeforeDeletingEncryptedFile()
    {
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedEditableFileAsync(1, 1, 1, "secret.txt", @"\docs\", 6, "");

        // A separate connection only sees committed data.
        int? fileTypeDuringDelete = null;
        var storage = new StorageMock
        {
            OnDeleteEncrypted = _ => fileTypeDuringDelete = GetFileTypeAsync(1).GetAwaiter().GetResult()
        };
        using var editJob = CreateEditJob(storage);

        await editJob.EditAsync();

        Assert.That(fileTypeDuringDelete, Is.EqualTo(1));
    }

    [Test]
    public async Task Edit_WhenEncryptedCopyCannotBeDeleted_StillFinishes()
    {
        configurationManager.Encrypt = 1;
        await SeedVersionAsync(1, "01-01-2021 00-00-00");
        await SeedEditableFileAsync(1, 1, 1, "secret.txt", @"\docs\", 6, "");

        using var editJob = CreateEditJob(new StorageMock(throwOnDelete: true));

        await editJob.EditAsync();

        Assert.That(editJob.FileErrorList, Is.Empty);
        Assert.That(await GetFileTypeAsync(1), Is.EqualTo(1));
        Assert.That(configurationManager.Encrypt, Is.EqualTo(0));
    }

    [Test]
    public async Task Edit_SkipsNonEncryptedFileTypes()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";

        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "plain.txt", @"\docs\", 1, "");
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 2, 2, 1, "compressed.txt", @"\docs\", 2, "");

        var storage = new StorageMock();
        using var editJob = CreateEditJob(storage);
        editJob.Password = "test123";
        await editJob.EditAsync();

        Assert.That(editJob.FileErrorList, Is.Empty);
        Assert.That(storage.DecryptedFiles, Is.Empty);
        Assert.That(configurationManager.Encrypt, Is.EqualTo(0));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 2")), Is.EqualTo(2));
    }

    [Test]
    public async Task Edit_SharedEncryptedPackageLinkedToMultipleVersions_DecryptsOnceSuccessfully()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";

        const string versionDate1 = "01-01-2021 00-00-00";
        const string versionDate2 = "02-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate1);
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 2, versionDate2);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "secret.txt", @"\docs\", 6, "");
        await dbClientFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (1, 2)");

        // A file version can be linked into multiple logical backup versions while
        // referring to one physical payload on storage.
        var storage = new StorageMock(failSecondDecryptOfSameFile: true);
        using var editJob = CreateEditJob(storage);
        editJob.Password = "test123";
        await editJob.EditAsync();

        Assert.That(storage.DecryptedFiles, Has.Count.EqualTo(1));
        Assert.That(editJob.FileErrorList, Is.Empty);
        Assert.That(configurationManager.Encrypt, Is.EqualTo(0));

        using var dbClient = dbClientFactory.CreateDbClient();
        Assert.That(Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT fileType FROM fileversiontable WHERE fileversionID = 1")), Is.EqualTo(1));
    }

    [Test]
    public async Task Edit_UsesLongFilesDirectoryForEncryptedLongNames()
    {
        configurationManager.Encrypt = 1;
        configurationManager.EncryptPassMD5 = "existing-hash";

        const string versionDate = "01-01-2021 00-00-00";
        await JobSeedHelper.SeedVersionAsync(dbClientFactory, 1, versionDate);
        await JobSeedHelper.SeedFileForVersionAsync(dbClientFactory, 1, 1, 1, "long.txt", @"\docs\", 6, "stored-long-name");

        var storage = new StorageMock();
        using var editJob = CreateEditJob(storage);
        editJob.Password = "test123";
        await editJob.EditAsync();

        Assert.That(storage.DecryptedFiles, Has.Count.EqualTo(1));
        Assert.That(storage.DecryptedFiles[0], Is.EqualTo(versionDate + "\\_LONGFILES_\\stored-long-name"));
    }

    private async Task<int> GetFileTypeAsync(int fileVersionId)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        return Convert.ToInt32(await dbClient.ExecuteScalarAsync($"SELECT fileType FROM fileversiontable WHERE fileversionID = {fileVersionId}"));
    }

    private EditJob CreateEditJob(IStorageProvider storage)
    {
        return new EditJob(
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

    private async Task SeedEditableFileAsync(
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
        await dbClientFactory.ExecuteNonQueryAsync(
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, fileHash, fileDateModified, fileDateCreated, fileSize, filePackage, fileID, longfilename, fileFolder) VALUES " +
            $"({fileVersionId}, 1, {fileType}, '', '2021-01-01 00:00:00', '2021-01-01 00:00:00', 123, {versionId}, {fileId}, '{longFileName}', (SELECT versionDate FROM versiontable WHERE versionID = {versionId}))");
        await dbClientFactory.ExecuteNonQueryAsync(
            $"INSERT INTO filelink (fileversionID, versionID) VALUES ({fileVersionId}, {versionId})");
    }

    private sealed class RecordingEditStorage : IStorageProvider
    {
        private readonly HashSet<string> filesToFail;
        private readonly HashSet<string> filesToReturnFalse;

        public RecordingEditStorage(
            IEnumerable<string> filesToFail = null,
            IEnumerable<string> filesToReturnFalse = null)
        {
            this.filesToFail = filesToFail == null ? [] : new HashSet<string>(filesToFail, StringComparer.OrdinalIgnoreCase);
            this.filesToReturnFalse = filesToReturnFalse == null ? [] : new HashSet<string>(filesToReturnFalse, StringComparer.OrdinalIgnoreCase);
        }

        public StorageProviderKind Kind => StorageProviderKind.LocalFileSystem;
        public List<string> DecryptedFiles { get; } = [];

        public Task<bool> CheckMedium(bool quickCheck = false, bool requireWriteAccess = true) => Task.FromResult(true);
        public void Open() { }
        public bool CanWriteToStorage() => true;
        public bool CopyFileToStorage(string localFile, string remoteFile) => true;
        public bool CopyFileToStorageCompressed(string localFile, string remoteFile) => true;
        public bool CopyFileToStorageEncrypted(string localFile, string remoteFile, string password) => true;
        public bool CopyFileFromStorage(string localFile, string remoteFile) => true;
        public bool CopyFileFromStorageCompressed(string localFile, string remoteFile) => true;
        public bool CopyFileFromStorageEncrypted(string localFile, string remoteFile, string password) => true;

        public bool DecryptOnStorage(string remoteFile, string password, Func<DecryptedFileSize, bool> verify)
        {
            if (filesToFail.Contains(remoteFile))
            {
                throw new IOException("Decrypt failed.");
            }

            if (filesToReturnFalse.Contains(remoteFile))
            {
                return false;
            }

            DecryptedFiles.Add(remoteFile);
            return true;
        }

        public void DeleteFileFromStorage(string remoteFile) { }
        public void DeleteFileFromStorageCompressed(string remoteFile) { }
        public void DeleteFileFromStorageEncrypted(string remoteFile) { }
        public bool FileExists(string remoteFile) => true;
        public long? GetFileSize(string remoteFile) => null;
        public void FlushToDisk(string remoteFile) { }
        public bool DeleteDirectory(string remoteDirectory) => true;
        public void UploadDatabaseFile(string databaseFile) { }
        public void UpdateStorageVersion(int versionId) { }
        public int? AcceptedVersion => null;
        public string FindDatabaseFile() => "backup.bshdb";
        public bool IsPathTooLong(string path, bool compression, bool encryption) => false;
        public bool ContainsBackups() => false;
        public long GetFreeSpace() => 42;
        public void Dispose() { }
    }
}
