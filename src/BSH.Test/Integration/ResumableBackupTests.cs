// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test.Integration;

/// <summary>
/// Covers backups that stop before they finish, and the backup that follows.
/// </summary>
[Category("Integration")]
[Category("Smoke")]
public class ResumableBackupTests
{
    private EngineJobTestContext context;
    private string sourceDir;
    private string backupDir;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("resume");
        sourceDir = Path.Combine(context.RootDir, "source");
        backupDir = Path.Combine(context.RootDir, "backup");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(backupDir);
        context.ConfigurationManager.BackupFolder = backupDir;
        context.ConfigurationManager.SourceFolder = sourceDir;

        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
        {
            WriteSourceFile(name, "content of " + name);
        }
    }

    [TearDown]
    public async Task Cleanup() => await context.DisposeAsync();

    [Test]
    public async Task AfterCrash_NextBackupReusesCopiedFilesAndRestores()
    {
        await CrashDuringThirdFileAsync();

        Assert.That(await context.QueryManager.GetLastBackupAsync(), Is.Null, "An unfinished backup must stay hidden.");
        var crashedDir = Directory.GetDirectories(backupDir).Single();

        // One of the files copied before the crash is no longer needed.
        var copied = CopiedFiles();
        Assert.That(copied, Has.Length.EqualTo(2));
        File.Delete(Path.Combine(sourceDir, copied[0]));
        await RunBackupAsync();

        var newDir = Directory.GetDirectories(backupDir).Single(directory => directory != crashedDir);
        Assert.That(FileNames(crashedDir), Is.EqualTo(new[] { copied[1] }), "The unneeded file should be removed.");
        Assert.That(FileNames(newDir), Has.Length.EqualTo(1), "Only the missing file should be copied.");
        Assert.That(await CountAsync("versiontable WHERE versionStatus = 0"), Is.EqualTo(1));
        Assert.That(await CountAsync("versiontable WHERE versionStatus = 2"), Is.Zero);

        await AssertRestoreMatchesSourceAsync();
    }

    [Test]
    public async Task AfterCrash_WhenAllFilesWereCopied_NextBackupIsFinished()
    {
        await RunBackupAsync();
        WriteSourceFile("a.txt", "a longer content than before");
        await InterruptAsync(CreateStorage(), stopAtFile: 3);

        await RunBackupAsync();

        Assert.That(await CountAsync("versiontable WHERE versionStatus = 0"), Is.EqualTo(2));
        await AssertRestoreMatchesSourceAsync();
    }

    [Test]
    public async Task Cancel_RemovesCopiedFilesOfAllUnfinishedBackups()
    {
        await CrashDuringThirdFileAsync();

        using var cancellation = new CancellationTokenSource();
        using var job = CreateBackupJob(CreateStorage());
        StopAtFile(job, 3, cancellation.Cancel);
        await job.BackupAsync(cancellation.Token);

        Assert.That(CopiedFiles(), Is.Empty);
        Assert.That(await CountAsync("versiontable"), Is.Zero);
        Assert.That(await CountAsync("fileversiontable"), Is.Zero);
        Assert.That(await CountAsync("filetable"), Is.Zero);
        Assert.That(context.ConfigurationManager.LastVersionDate, Is.Empty);
    }

    [Test]
    public async Task Interrupt_KeepsCopiedFilesForNextBackup()
    {
        await InterruptAsync(CreateStorage(), stopAtFile: 2);
        Assert.That(CopiedFiles(), Has.Length.EqualTo(2));
        Assert.That(await context.QueryManager.GetLastBackupAsync(), Is.Null);

        await RunBackupAsync();

        Assert.That(CopiedFiles(), Has.Length.EqualTo(3));
        await AssertRestoreMatchesSourceAsync();
    }

    [Test]
    public async Task FullBackup_ReusesOnlyFilesOfUnfinishedBackup()
    {
        await RunBackupAsync();
        await InterruptAsync(CreateStorage(), stopAtFile: 2, fullBackup: true);
        Assert.That(CopiedFiles(), Has.Length.EqualTo(5));

        await RunBackupAsync(fullBackup: true);

        Assert.That(CopiedFiles(), Has.Length.EqualTo(6));
        Assert.That(await CountAsync("versiontable WHERE versionStatus = 0"), Is.EqualTo(2));
    }

    [Test]
    public async Task DatabaseCanBeChangedWhileFilesAreCopied()
    {
        using var job = CreateBackupJob(CreateStorage());
        var written = 0;
        job.AddObserver(new JobReportStub
        {
            OnReportFileProgress = _ =>
            {
                using var connection = new SQLiteConnection($"Data Source={context.DbPath};Default Timeout=1");
                connection.Open();
                using var command = new SQLiteCommand("UPDATE configuration SET confValue = confValue", connection);
                command.ExecuteNonQuery();
                written++;
            }
        });

        await job.BackupAsync(CancellationToken.None);

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(written, Is.EqualTo(3));
    }

    [Test]
    public async Task UnchangedBackup_LeavesNoEntriesOfTheNewBackup()
    {
        await RunBackupAsync();
        await RunBackupAsync();

        Assert.That(await CountAsync("versiontable WHERE versionStatus >= 0"), Is.EqualTo(1));
        Assert.That(await CountAsync("filelink"), Is.EqualTo(3));
        await AssertRestoreMatchesSourceAsync();
    }

    [Test]
    public async Task InsufficientSpace_RemovesUnfinishedBackups()
    {
        var storage = new StorageMock();
        await InterruptAsync(storage, stopAtFile: 2);
        File.WriteAllBytes(Path.Combine(sourceDir, "large.bin"), new byte[1024 * 1024]);
        storage.FreeSpaceBytes = 1;

        using var job = CreateBackupJob(storage);
        await job.BackupAsync(CancellationToken.None);

        Assert.That(storage.DeletedDirectories, Has.Count.EqualTo(1));
        Assert.That(await CountAsync("versiontable"), Is.Zero);
    }

    [Test]
    public async Task UnfinishedBackupRemovedForSpace_LinksUnchangedFilesAndCopiesTheOthersAgain()
    {
        var storage = new FullUntilDirectoryDeletedStorage();
        using (var firstJob = CreateBackupJob(storage))
        {
            await firstJob.BackupAsync(CancellationToken.None);
        }

        WriteSourceFile("b.txt", "changed content of b.txt");
        await InterruptAsync(storage, stopAtFile: 3);
        Assert.That(await CountAsync("fileversiontable WHERE fileStatus = 2"), Is.EqualTo(1));
        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(4));

        await Task.Delay(1100);
        storage.IsFull = true;
        using var job = CreateBackupJob(storage);
        await job.BackupAsync(CancellationToken.None);

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(storage.DeletedDirectories, Has.Count.EqualTo(1));
        Assert.That(storage.CopyFileToStorageCalls, Is.EqualTo(5));
        var version = await context.QueryManager.GetLastBackupAsync();
        Assert.That(
            await CountAsync("filelink JOIN fileversiontable USING (fileversionID) WHERE fileStatus = 1 AND versionID = " + version.Id),
            Is.EqualTo(3));
        Assert.That(await CountAsync("filelink"), Is.EqualTo(6));
    }

    [Test]
    public async Task SourceListedTwice_CopiesEachFileOnce()
    {
        var twice = sourceDir + "|" + sourceDir;
        await RunBackupAsync(source: twice);
        Assert.That(CopiedFiles(), Has.Length.EqualTo(3));

        WriteSourceFile("b.txt", "changed content of b.txt");
        await RunBackupAsync(source: twice);

        Assert.That(CopiedFiles(), Has.Length.EqualTo(4));
        Assert.That(await CountAsync("fileversiontable"), Is.EqualTo(4));
        await AssertRestoreMatchesSourceAsync();
    }

    [Test]
    public async Task RemovedMedium_KeepsSavedFilesForNextBackup()
    {
        var storage = new StorageMock(canWrite: false, requireSourceExists: true);
        using var job = CreateBackupJob(storage);
        StopAtFile(job, 3, () => Directory.Delete(sourceDir, recursive: true));
        var report = new JobReportStub();
        job.AddObserver(report);

        await job.BackupAsync(CancellationToken.None);

        Assert.That(report.ReportedStates[^1], Is.EqualTo(JobState.ERROR));
        Assert.That(storage.DeletedDirectories, Is.Empty);
        Assert.That(await CountAsync("versiontable WHERE versionStatus = 2"), Is.EqualTo(1));
        Assert.That(await CountAsync("fileversiontable"), Is.EqualTo(2));
    }

    private static void StopAtFile(BackupJob job, int number, Action stop)
    {
        var files = 0;
        job.AddObserver(new JobReportStub
        {
            OnReportFileProgress = _ =>
            {
                if (++files == number)
                {
                    stop();
                }
            }
        });
    }

    /// <summary>
    /// Puts back the database and backup folder as they were while the third file was copied.
    /// </summary>
    private async Task CrashDuringThirdFileAsync()
    {
        var savedDatabase = Path.Combine(context.RootDir, "crash.db");
        var savedBackup = Path.Combine(context.RootDir, "crash");
        using (var job = CreateBackupJob(CreateStorage()))
        {
            StopAtFile(job, 3, () =>
            {
                using var connection = new SQLiteConnection($"Data Source={context.DbPath}");
                connection.Open();
                using var command = new SQLiteCommand($"VACUUM INTO '{savedDatabase}'", connection);
                command.ExecuteNonQuery();
                CopyDirectory(backupDir, savedBackup);
            });
            await job.BackupAsync(CancellationToken.None);
            Assert.That(job.FileErrorList, Is.Empty);
        }

        DbClientFactory.ClosePool();
        File.Delete(context.DbPath + "-wal");
        File.Delete(context.DbPath + "-shm");
        File.Move(savedDatabase, context.DbPath, overwrite: true);
        Directory.Delete(backupDir, recursive: true);
        Directory.Move(savedBackup, backupDir);
        await context.ConfigurationManager.InitializeAsync();
    }

    private async Task InterruptAsync(IStorageProvider storage, int stopAtFile, bool fullBackup = false)
    {
        // Backup folders are named by second.
        await Task.Delay(1100);
        using var interruption = new CancellationTokenSource();
        using var job = CreateBackupJob(storage);
        job.FullBackup = fullBackup;
        job.InterruptToken = interruption.Token;
        StopAtFile(job, stopAtFile, interruption.Cancel);
        await job.BackupAsync(interruption.Token);
    }

    private async Task RunBackupAsync(bool fullBackup = false, string source = null)
    {
        // Backup folders are named by second.
        await Task.Delay(1100);
        using var job = CreateBackupJob(CreateStorage());
        job.FullBackup = fullBackup;
        job.SourceFolder = source ?? sourceDir;
        await job.BackupAsync(CancellationToken.None);
        Assert.That(job.FileErrorList, Is.Empty);
    }

    private BackupJob CreateBackupJob(IStorageProvider storage) => new(
        storage,
        context.DbFactory,
        context.QueryManager,
        context.ConfigurationManager,
        new FileCollectorServiceFactory(),
        new VssClientMock(),
        context.VersionQueryRepository,
        context.BackupMutationRepository)
    {
        SourceFolder = sourceDir,
        Title = "Resume",
        Description = "",
        ProgressDelay = TimeSpan.Zero,
    };

    private async Task AssertRestoreMatchesSourceAsync()
    {
        var destination = Path.Combine(context.RootDir, "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        var version = await context.QueryManager.GetLastBackupAsync();
        using var job = new RestoreJob(
            CreateStorage(), context.DbFactory, context.QueryManager, context.ConfigurationManager, context.VersionQueryRepository)
        {
            Version = int.Parse(version.Id),
            File = @"\",
            Destination = destination,
            FileOverwrite = FileOverwrite.Overwrite,
        };
        await job.RestoreAsync(CancellationToken.None);

        Assert.That(job.FileErrorList, Is.Empty);
        Assert.That(FileNames(destination), Is.EqualTo(FileNames(sourceDir)));
        foreach (var file in Directory.GetFiles(destination, "*", SearchOption.AllDirectories))
        {
            Assert.That(File.ReadAllText(file), Is.EqualTo(File.ReadAllText(Path.Combine(sourceDir, Path.GetFileName(file)))));
        }
    }

    private async Task<int> CountAsync(string table)
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        return Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM " + table));
    }

    private FileSystemStorage CreateStorage() => new(context.ConfigurationManager);

    private void WriteSourceFile(string name, string content) => File.WriteAllText(Path.Combine(sourceDir, name), content);

    private string[] CopiedFiles() => [.. Directory.GetDirectories(backupDir).SelectMany(FileNames)];

    private static string[] FileNames(string directory) =>
        [.. Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order()];

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(file, target);
        }
    }

    private sealed class FullUntilDirectoryDeletedStorage : StorageMock, IStorageProvider
    {
        public bool IsFull { get; set; }

        // 0 means that the free space is unknown.
        long IStorageProvider.GetFreeSpace() => IsFull ? 1 : 0;

        bool IStorageProvider.DeleteDirectory(string remoteDirectory)
        {
            IsFull = false;
            return DeleteDirectory(remoteDirectory);
        }
    }
}
