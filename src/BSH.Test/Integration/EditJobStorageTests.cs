// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test.Integration;

/// <summary>
/// Removes the encryption of stored files on a local folder and on an FTP server.
/// </summary>
[Category("Smoke")]
public class EditJobStorageTests
{
    private const string Password = "test123";
    private const string VersionDate = "01-01-2021 00-00-00";
    private const string Folder = @"\docs\";

    private EngineJobTestContext context;
    private string backupFolder;
    private int nextFileId;

    [SetUp]
    public async Task SetUp()
    {
        context = await EngineJobTestContext.CreateAsync("edit-storage");
        backupFolder = Directory.CreateDirectory(Path.Combine(context.RootDir, "backup")).FullName;
        context.ConfigurationManager.BackupFolder = backupFolder;
        context.ConfigurationManager.Encrypt = 1;
        context.ConfigurationManager.EncryptPassMD5 = Hash.GetMD5Hash(Password);
        nextFileId = 1;
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 1, VersionDate);
    }

    [TearDown]
    public async Task TearDown()
    {
        await context.DisposeAsync();
    }

    [Test]
    public async Task NamesThatEndWithEnc_AreAllDecrypted([Values] bool reverseOrder)
    {
        string[] names = ["note.txt", "NOTE.txt.enc", "note.txt.ENC.enc"];
        foreach (var name in reverseOrder ? names.Reverse() : names)
        {
            await AddEncryptedFileAsync(name, "content of " + name);
        }

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 1, 1, 1 }));
        foreach (var name in names)
        {
            Assert.That(File.ReadAllText(StoredPath(name)), Is.EqualTo("content of " + name));
        }
    }

    [Test]
    public async Task FileWhoseNameIsStillNeededByAFailedFile_StaysEncrypted([Values] bool reverseOrder)
    {
        string[] names = ["note.txt", "note.txt.enc", "note.txt.enc.enc"];
        foreach (var name in reverseOrder ? names.Reverse() : names)
        {
            await AddEncryptedFileAsync(name, "content of " + name, password: name == "note.txt" ? "other" : Password);
        }

        var before = names.ToDictionary(name => name, name => File.ReadAllBytes(StoredPath(name + ".enc")));

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Has.Count.EqualTo(3));
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 6, 6, 6 }));
        foreach (var name in names)
        {
            Assert.That(File.ReadAllBytes(StoredPath(name + ".enc")), Is.EqualTo(before[name]), name);
        }
    }

    [Test]
    public async Task ArchiveOfACompressedFile_IsNotOverwritten()
    {
        await AddFileAsync("note", fileType: 2, fileSize: 4);
        File.WriteAllText(StoredPath("note.zip"), "archive of note");
        await AddEncryptedFileAsync("note.zip", "another archive");

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(File.ReadAllText(StoredPath("note.zip")), Is.EqualTo("archive of note"));
        Assert.That(File.Exists(StoredPath("note.zip.enc")), Is.True);
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 2, 6 }));
    }

    // A block has 16 bytes. The content length decides how much padding there is to prove the password.
    [TestCase(10, TestName = "ChangedSize_WithLongPadding_IsDecrypted")]
    [TestCase(15, TestName = "ChangedSize_WithShortPadding_IsDecryptedIfAnotherFileProvesThePassword")]
    public async Task FileThatChangedItsSizeDuringTheBackup_IsDecrypted(int length)
    {
        await AddEncryptedFileAsync("log.txt", new string('a', length), recordedSize: 999);
        await AddEncryptedFileAsync("other.txt", "0123456789");

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(File.ReadAllText(StoredPath("log.txt")), Has.Length.EqualTo(length));
        Assert.That(File.Exists(StoredPath("log.txt.enc")), Is.False);
        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
    }

    [Test]
    public async Task ChangedSizeWithoutProof_UsesDecryptedFileAndKeepsTheOriginal()
    {
        await AddEncryptedFileAsync("log.txt", new string('a', 15), recordedSize: 999);

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 1 }));
        Assert.That(File.Exists(StoredPath("log.txt")), Is.True);
        Assert.That(File.Exists(StoredPath("log.txt.enc")), Is.True);
        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
    }

    [Test]
    public async Task SizeMismatchInABackupWithAnotherPassword_KeepsOriginalAndRow([Values] bool failedFileFirst)
    {
        if (failedFileFirst)
        {
            await AddEncryptedFileAsync("other.txt", "other content", password: "other");
        }

        await AddEncryptedFileAsync("log.txt", new string('a', 15), recordedSize: 999);
        if (!failedFileFirst)
        {
            await AddEncryptedFileAsync("other.txt", "other content", password: "other");
        }

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Has.Count.EqualTo(2));
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 6, 6 }));
        Assert.That(File.Exists(StoredPath("log.txt.enc")), Is.True);
        Assert.That(File.Exists(StoredPath("log.txt")), Is.False);
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
    }

    [TestCase(10, 10, false)]
    [TestCase(10, 12, false)]
    [TestCase(10, 7, true)]
    public async Task LoneDecryptedFile_IsRejectedIfItIsTooSmall(int recordedSize, int storedSize, bool fails)
    {
        await AddFileAsync("note.txt", fileType: 6, recordedSize);
        File.WriteAllText(StoredPath("note.txt"), new string('a', storedSize));

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Has.Count.EqualTo(fails ? 1 : 0));
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { fails ? 6 : 1 }));
        Assert.That(File.ReadAllText(StoredPath("note.txt")), Has.Length.EqualTo(storedSize));
    }

    [Test]
    public async Task InterruptedRunThatLeftBothFiles_Continues()
    {
        await AddEncryptedFileAsync("note.txt", "complete content");
        File.WriteAllText(StoredPath("note.txt"), "compl");

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(File.ReadAllText(StoredPath("note.txt")), Is.EqualTo("complete content"));
        Assert.That(File.Exists(StoredPath("note.txt.enc")), Is.False);
    }

    [Test]
    public async Task FilesOfAnInterruptedDeletion_DoNotBlockRemovingTheEncryption()
    {
        await AddEncryptedFileAsync("kept.txt", "not deleted yet");
        await AddFileAsync("deleted.txt", fileType: 6, fileSize: 10);
        await MarkAllAsDeletingAsync();

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
        Assert.That(File.ReadAllText(StoredPath("kept.txt")), Is.EqualTo("not deleted yet"));
    }

    [Test]
    public async Task MissingFileThatWasNotBeingDeleted_StillBlocksRemovingTheEncryption()
    {
        await AddEncryptedFileAsync("kept.txt", "content");
        await AddFileAsync("lost.txt", fileType: 6, fileSize: 10);

        using var job = await RunAsync(CreateLocalStorage());

        Assert.That(job.FileErrorList.Single().File.FileName, Is.EqualTo("lost.txt"));
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
    }

    [Test]
    public async Task UnreachableMedium_IsNotTreatedAsMissingFiles()
    {
        await AddEncryptedFileAsync("kept.txt", "content");
        await MarkAllAsDeletingAsync();
        var storage = System.Reflection.DispatchProxy.Create<IStorageProvider, StorageProxy>();
        var hook = (StorageProxy)(object)storage;
        hook.Target = CreateLocalStorage();
        hook.Before = (method, _) =>
        {
            if (method == "FileExists" && Directory.Exists(backupFolder))
            {
                Directory.Move(backupFolder, backupFolder + "-unplugged");
            }
        };

        using var job = CreateJob(storage);
        Assert.ThrowsAsync<DatabaseFileNotUpdatedException>(() => job.EditAsync());

        Assert.That(job.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 6 }));
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
    }

    [Test]
    public async Task Ftp_FilesOfAnInterruptedDeletion_DoNotBlockRemovingTheEncryption([Values] bool serverReportsSizes)
    {
        var files = await AddFtpFilesAsync("kept.txt", "deleted.txt");
        files.TryRemove(FtpPath("deleted.txt.enc"), out _);
        await MarkAllAsDeletingAsync();
        await using var server = new VersionMarkerFtpServer(Encoding.UTF8.GetBytes("0"), sessionCount: 2) { Files = files, ReportsSizes = serverReportsSizes };

        using var job = await RunAsync(CreateFtpStorage(server));

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
        Assert.That(files.Keys, Does.Contain(FtpPath("kept.txt")));
    }

    private Task MarkAllAsDeletingAsync() => context.DbFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileStatus = 0");

    [Test]
    public async Task Ftp_DecryptsAllFilesAndContinuesAfterCancellation([Values] bool serverReportsSizes)
    {
        var files = await AddFtpFilesAsync("note.txt", "note.txt.enc", "other.txt");
        // An interrupted upload left a partial file.
        files[FtpPath("note.txt")] = "cont"u8.ToArray();
        await using var server = new VersionMarkerFtpServer(Encoding.UTF8.GetBytes("0"), sessionCount: 4) { Files = files, ReportsSizes = serverReportsSizes };

        using var cancellation = new CancellationTokenSource();
        using (var canceledJob = await RunAsync(CreateFtpStorage(server), cancellation))
        {
            Assert.That(canceledJob.FileErrorList, Is.Empty);
        }

        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 3, 5, 5 }));
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
        Assert.That(files.Keys, Does.Contain(FtpPath("note.txt.enc.enc")));

        using var job = await RunAsync(CreateFtpStorage(server));

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 3, 3, 3 }));
        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
        foreach (var name in new[] { "note.txt", "note.txt.enc", "other.txt" })
        {
            Assert.That(Encoding.UTF8.GetString(files[FtpPath(name)]), Is.EqualTo("content of " + name));
        }

        Assert.That(files.Keys.Count(path => path.Contains("/docs/")), Is.EqualTo(3));
    }

    [Test]
    public async Task Ftp_CurrentFormat_NeedsNoSizeButRejectsChangedFiles()
    {
        var files = await AddFtpFilesAsync("old.txt");
        foreach (var name in new[] { "new.txt", "changed.txt" })
        {
            await AddFileAsync(name, fileType: 7, fileSize: 999);
            files[FtpPath(name + ".enc")] = Encrypt("content of " + name, Password, currentFormat: true);
        }

        files[FtpPath("changed.txt.enc")][^1] ^= 1;
        await using var server = new VersionMarkerFtpServer(Encoding.UTF8.GetBytes("0"), sessionCount: 2) { Files = files };

        using var job = await RunAsync(CreateFtpStorage(server));

        Assert.That(job.FileErrorList.Single().File.FileName, Is.EqualTo("changed.txt"));
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 3, 3, 7 }));
        Assert.That(Encoding.UTF8.GetString(files[FtpPath("new.txt")]), Is.EqualTo("content of new.txt"));
        Assert.That(files.Keys, Does.Contain(FtpPath("changed.txt.enc")).And.Not.Contain(FtpPath("changed.txt")));
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
    }

    [Test]
    public async Task Ftp_WhenTheUploadIsIncomplete_KeepsOriginalAndRow([Values] bool serverReportsSizes)
    {
        var files = await AddFtpFilesAsync("note.txt");
        await using var server = new VersionMarkerFtpServer(Encoding.UTF8.GetBytes("0"), sessionCount: 2)
        {
            Files = files,
            ReportsSizes = serverReportsSizes,
            TruncateUpload = path => path == FtpPath("note.txt")
        };

        using var job = await RunAsync(CreateFtpStorage(server));

        Assert.That(job.FileErrorList, Has.Count.EqualTo(1));
        Assert.That(await GetFileTypesAsync(), Is.EqualTo(new[] { 5 }));
        Assert.That(files.Keys, Does.Contain(FtpPath("note.txt.enc")));
        Assert.That(context.ConfigurationManager.Encrypt, Is.EqualTo(1));
    }

    private async Task<EditJob> RunAsync(IStorageProvider storage, CancellationTokenSource cancelAfterFirstFile = null)
    {
        var job = CreateJob(storage);
        if (cancelAfterFirstFile != null)
        {
            job.AddObserver(new JobReportStub { OnReportFileProgress = _ => cancelAfterFirstFile.Cancel() });
        }

        await job.EditAsync(cancelAfterFirstFile?.Token ?? CancellationToken.None);
        return job;
    }

    private EditJob CreateJob(IStorageProvider storage) => new(
        storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
        context.VersionQueryRepository, context.BackupMutationRepository)
    {
        Password = Password
    };

    private FileSystemStorage CreateLocalStorage() => new(context.ConfigurationManager);

    private static FtpStorage CreateFtpStorage(VersionMarkerFtpServer server) => new(
        "127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", encryption: false, currentStorageVersion: 0);

    private string StoredPath(string name)
    {
        var path = Path.Combine(backupFolder, VersionDate + Folder + name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        return path;
    }

    private static string FtpPath(string name) => "/backups/" + VersionDate + "/docs/" + name;

    private async Task AddEncryptedFileAsync(string name, string content, string password = Password, int? recordedSize = null)
    {
        await AddFileAsync(name, fileType: 6, recordedSize ?? content.Length);
        File.WriteAllBytes(StoredPath(name + ".enc"), Encrypt(content, password));
    }

    private async Task<ConcurrentDictionary<string, byte[]>> AddFtpFilesAsync(params string[] names)
    {
        var files = new ConcurrentDictionary<string, byte[]> { ["/backups/backup.bshv"] = "0"u8.ToArray() };
        foreach (var name in names)
        {
            var content = "content of " + name;
            await AddFileAsync(name, fileType: 5, content.Length);
            files[FtpPath(name + ".enc")] = Encrypt(content, Password);
        }

        return files;
    }

    private async Task AddFileAsync(string name, int fileType, int fileSize)
    {
        await JobSeedHelper.SeedFileForVersionAsync(
            context.DbFactory, nextFileId, nextFileId, 1, name, Folder, fileType, "", fileSize: fileSize);
        nextFileId++;
    }

    private byte[] Encrypt(string content, string password, bool currentFormat = false)
    {
        var source = Path.Combine(context.RootDir, "source.tmp");
        var target = Path.Combine(context.RootDir, "target.tmp");
        File.WriteAllText(source, content);
        if (currentFormat)
        {
            FileEncryption.Encode(source, target, EncryptionKey.Create(password));
        }
        else
        {
            LegacyFormat.Encode(source, target, password);
        }

        return File.ReadAllBytes(target);
    }

    private async Task<List<int>> GetFileTypesAsync()
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        using var reader = await dbClient.ExecuteDataReaderAsync(
            System.Data.CommandType.Text, "SELECT fileType FROM fileversiontable ORDER BY fileversionID", null);
        var result = new List<int>();
        while (await reader.ReadAsync())
        {
            result.Add(Convert.ToInt32(reader["fileType"]));
        }

        return result;
    }
}
