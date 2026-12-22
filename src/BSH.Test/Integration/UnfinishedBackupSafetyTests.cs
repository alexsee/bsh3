// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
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
/// Backups must stay complete, whatever happens between an unfinished backup and the next one.
/// </summary>
public class UnfinishedBackupSafetyTests
{
    private EngineJobTestContext context;
    private string sourceDir;
    private string backupDir;
    private string password;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("unfinished");
        sourceDir = Path.Combine(context.RootDir, "source");
        backupDir = Path.Combine(context.RootDir, "backup");
        password = null;
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(backupDir);
        context.ConfigurationManager.BackupFolder = backupDir;
        context.ConfigurationManager.SourceFolder = sourceDir;
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
        {
            Write(name, "content of " + name);
        }
    }

    [TearDown]
    public async Task Cleanup() => await context.DisposeAsync();

    [Test]
    public async Task TransientDeleteErrorDuringUnchangedBackup_KeepsTheGoodBackup()
    {
        await BackupAsync();
        var failures = 1;
        var storage = Storage((method, _) =>
        {
            if (method == "DeleteDirectory" && failures-- > 0)
            {
                throw new IOException("The network name is no longer available.");
            }
        });
        var (state, _) = await BackupAsync(storage);
        await TestContext.Out.WriteLineAsync("second backup reported " + state);

        await AssertAllVersionsIntactAsync("after the unchanged backup");
        await AssertRestoreAsync();
    }

    [Test]
    public async Task DeletingTheOnlyVisibleBackup_NextBackupStillCreatesOne()
    {
        await BackupAsync();
        await InterruptAsync(3);
        await DeleteAllVisibleAsync();

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        Assert.That(await CountAsync("versiontable WHERE versionStatus = 0"), Is.EqualTo(1),
            "The job reported success, so a backup must exist. Files on medium: " + CopiedFiles().Length);
    }

    [Test]
    public async Task ChangingTheTargetInSettings_NewBackupIsCompleteOnTheNewTarget()
    {
        // SettingsViewModel / ucConfig: delete all visible backups, then apply the other target.
        await BackupAsync();
        Write("a.txt", "changed content of a, longer");
        await InterruptAsync(3);
        await DeleteAllVisibleAsync();
        backupDir = Path.Combine(context.RootDir, "other-medium");
        Directory.CreateDirectory(backupDir);
        context.ConfigurationManager.BackupFolder = backupDir;

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertAllVersionsIntactAsync("on the new medium");
        await AssertRestoreAsync();
    }

    [Test]
    public async Task NewPasswordAfterAllBackupsWereDeleted_NewBackupRestoresWithIt()
    {
        // SettingsViewModel.DisableEncryption on FTP: delete all visible backups, then clear the password.
        context.ConfigurationManager.Encrypt = 1;
        password = "old password";
        await InterruptAsync(2);
        await DeleteAllVisibleAsync();
        password = "new password";

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertRestoreAsync();
    }

    [Test]
    public async Task DatabaseOnMediumAfterCancel_ImportAndBackupIsComplete()
    {
        await BackupAsync();
        Write("d.txt", "file that only the interrupted backup copied");
        await InterruptAsync(4);
        // DeleteJob uploads the database.
        await DeleteAllVisibleAsync();
        // The user cancels the next backup, which removes the files of the interrupted one.
        await CancelAsync(1);

        // The computer is lost. The database is imported from the medium.
        var staging = Path.Combine(context.RootDir, "import.db");
        File.Copy(Path.Combine(backupDir, "backup.bshdb"), staging);
        await ReplaceDatabaseAsync(staging);
        context.ConfigurationManager.SourceFolder = sourceDir;
        context.ConfigurationManager.BackupFolder = backupDir;

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertAllVersionsIntactAsync("after import and backup");
        await AssertRestoreAsync();
    }

    [Test]
    public async Task LeftoverFolderDeletedByUser_NextBackupIsComplete([Values] bool fullBackup)
    {
        await InterruptAsync(2);
        // The app shows no backup, so the user removes the unknown folder in Explorer.
        foreach (var folder in Directory.GetDirectories(backupDir))
        {
            Directory.Delete(folder, true);
        }

        var (state, _) = await BackupAsync(fullBackup: fullBackup);

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertAllVersionsIntactAsync("after the next backup");
    }

    [Test]
    public async Task InterruptAndMediumLostWithUnwrittenCache_NextBackupHasGoodFiles()
    {
        // Undocking: the battery pause interrupts the job and the drive disappears together with its write cache.
        await InterruptAsync(2, delay: TimeSpan.FromSeconds(30));
        foreach (var file in CopiedPaths())
        {
            using var stream = new FileStream(file, FileMode.Truncate);
        }

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertRestoreAsync();
    }

    [Test]
    public async Task DeletingAllBackups_FreesTheMedium()
    {
        await BackupAsync();
        await InterruptAsync(3);

        await DeleteAllVisibleAsync();

        Assert.That(context.QueryManager.GetVersions(), Is.Empty);
        Assert.That(CopiedFiles(), Is.Empty, "The user deleted every backup, but their files are still on the medium.");
    }

    [Test]
    public async Task RestartInTheSameSecondAsAnInterruptedBackup_IsComplete()
    {
        // Saving settings stops and starts the backup system. The interrupted backup only linked unchanged files.
        await BackupAsync();
        var sameSecond = false;
        for (var attempt = 0; attempt < 10 && !sameSecond; attempt++)
        {
            await Task.Delay(1005 - DateTime.Now.Millisecond);
            var second = DateTime.Now.Second;
            await InterruptAsync(1, wait: false);
            Write("new.txt", "new content " + new string('x', attempt));
            await BackupAsync(wait: false);
            sameSecond = DateTime.Now.Second == second;
        }

        Assert.That(sameSecond, Is.True, "Both backups must start in the same second.");
        await AssertAllVersionsIntactAsync("after a restart in the same second");
    }

    [Test]
    public async Task ContinuedBackup_ShowsItsNewFiles()
    {
        await BackupAsync();
        Write("d.txt", "new file");
        await InterruptAsync(4);
        await BackupAsync();

        var version = await context.QueryManager.GetLastBackupAsync();
        Assert.That(await context.QueryManager.HasChangesOrNewAsync(@"\source\", version.Id), Is.True);
    }

    [Test]
    public async Task CancelWhileMediumIsGone_DoesNotForgetFilesOnTheMedium()
    {
        await InterruptAsync(2);
        var unplugged = backupDir + "-unplugged";
        using (var cancellation = new CancellationTokenSource())
        using (var job = Job(Storage((method, _) =>
        {
            // A drive that is gone cannot get a new folder, unlike the test folder.
            if (method.StartsWith("CopyFileToStorage", StringComparison.Ordinal) && !Directory.Exists(backupDir))
            {
                throw new DirectoryNotFoundException("The drive is gone.");
            }
        })))
        {
            await Task.Delay(1100);
            StopAt(job, 3, () =>
            {
                Directory.Move(backupDir, unplugged);
                cancellation.Cancel();
            });
            await job.BackupAsync(cancellation.Token);
        }

        if (Directory.Exists(backupDir))
        {
            Directory.Delete(backupDir, true);
        }

        Directory.Move(unplugged, backupDir);
        Assert.That(CopiedFiles().Length == 0 || await CountAsync("versiontable WHERE versionStatus = 2") > 0, Is.True,
            $"{CopiedFiles().Length} files stay on the medium and no entry is left to remove or reuse them.");
    }

    [Test]
    public async Task UnfinishedFiles_AreIgnoredByOlderReleases()
    {
        await InterruptAsync(2);

        // Older releases reuse every file with status 1 and would then not create a backup.
        Assert.That(await CountAsync("fileversiontable"), Is.EqualTo(2));
        Assert.That(await CountAsync("fileversiontable WHERE fileStatus = 1"), Is.Zero);

        await BackupAsync();
        Assert.That(await CountAsync("fileversiontable WHERE fileStatus = 1 AND fileHash = ''"), Is.EqualTo(3));
    }

    [Test]
    public async Task EncryptedOrCompressedFiles_AreReusedByTheNextBackup([Values] bool encrypt)
    {
        foreach (var length in new[] { 15, 16, 17 })
        {
            Write(length + ".txt", new string('x', length));
        }

        Write("long.txt", new string('y', 5000));
        context.ConfigurationManager.Encrypt = encrypt ? 1 : 0;
        context.ConfigurationManager.Compression = encrypt ? 0 : 1;
        password = "password";
        await InterruptAsync(7);

        var copies = 0;
        await BackupAsync(Storage((method, _) => copies += method.StartsWith("CopyFileToStorage", StringComparison.Ordinal) ? 1 : 0));

        Assert.That(copies, Is.Zero, "The interrupted backup copied all files.");
        await AssertRestoreAsync();
    }

    [Test]
    public async Task DeletingAllBackups_RemovesFilesThatOnlyTheInterruptedBackupCopied()
    {
        await BackupAsync();
        Write("d.txt", "new file");
        await InterruptAsync(4);

        await DeleteAllVisibleAsync();

        Assert.That(CopiedFiles(), Is.Empty);
        Assert.That(await CountAsync("versiontable WHERE versionStatus = 2"), Is.Zero);
    }

    [Test]
    public async Task FileHistoryOfReusedFile_RefersToTheVisibleBackup()
    {
        await InterruptAsync(3);
        await BackupAsync();

        var history = await context.QueryManager.GetVersionsByFileAsync("a.txt", @"\source\");
        var version = await context.QueryManager.GetLastBackupAsync();
        Assert.That(history.Select(file => file.FilePackage), Is.EqualTo(new[] { version.Id }), "The shells restore this version.");
        Assert.That(context.QueryManager.GetVersions().Single().Size, Is.GreaterThan(0));
    }

    [Test]
    public async Task LockedFileAfterDeletingNewestBackup_ReusedFilesAreNotDropped()
    {
        await BackupAsync();
        Write("a.txt", "second, much longer content of a");
        await BackupAsync();
        var newest = (await context.QueryManager.GetLastBackupAsync()).Id;
        await InterruptAsync(3);
        await DeleteAsync(newest);

        await BackupAsync(Storage((method, args) =>
        {
            if (method == "CopyFileToStorage" && ((string)args[0]).EndsWith("z.txt", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("locked");
            }
        }), prepare: () => Write("z.txt", "locked"));

        // The only copy of the second content of a.txt.
        var versions = await RestoredContentsAsync("a.txt");
        Assert.That(versions, Does.Contain("second, much longer content of a"));
    }

    [Test]
    public async Task OneSourceUnreadable_FileHistoryShowsTheReusedFile()
    {
        await InterruptAsync(3);
        await Task.Delay(1100);
        using (var job = Job(Storage()))
        {
            job.SourceFolder = sourceDir + "|" + Path.Combine(context.RootDir, "missing");
            await job.BackupAsync(CancellationToken.None);
        }

        Assert.That(context.QueryManager.GetVersions(), Has.Count.EqualTo(1));
        Assert.That(await context.QueryManager.GetVersionsByFileAsync("a.txt", @"\source\"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task MediumFullInTheMiddle_FreesSpaceAndKeepsFinishedBackups()
    {
        await BackupAsync();
        var finished = CopiedFiles().Length;
        Write("d.txt", "new file d");
        Write("e.txt", "new file e");
        await InterruptAsync(5);
        Write("f.txt", "new file f");
        await Task.Delay(1100);

        await BackupAsync(Storage((method, args) =>
        {
            if (method == "CopyFileToStorage")
            {
                var target = Path.Combine(backupDir, ((string)args[1]).Replace('\\', '/'));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllText(target, "part");
                throw new IOException("disk full", unchecked((int)0x80070070));
            }
        }));

        Assert.That(CopiedFiles(), Has.Length.EqualTo(finished));
        await AssertAllVersionsIntactAsync("after a full medium");
        await BackupAsync();
        await AssertRestoreAsync();
    }

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(sourceDir, name), content);

    private IStorageProvider Storage(Action<string, object[]> before = null)
    {
        var proxy = DispatchProxy.Create<IStorageProvider, StorageProxy>();
        var hook = (StorageProxy)(object)proxy;
        hook.Target = new FileSystemStorage(context.ConfigurationManager);
        hook.Before = before;
        return proxy;
    }

    private BackupJob Job(IStorageProvider storage, TimeSpan delay = default)
    {
        var job = new BackupJob(storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
            new FileCollectorServiceFactory(), new VssClientMock(), context.VersionQueryRepository,
            context.BackupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "Review",
            Description = "",
            Password = password,
            ProgressDelay = delay,
        };
        return job;
    }

    private static void StopAt(BackupJob job, int number, Action stop)
    {
        var files = 0;
        job.AddObserver(new JobReportStub { OnReportFileProgress = _ => { if (++files == number) { stop(); } } });
    }

    private async Task<(JobState State, int Errors)> BackupAsync(
        IStorageProvider storage = null, bool fullBackup = false, bool wait = true, Action prepare = null)
    {
        if (wait)
        {
            await Task.Delay(1100);
        }

        prepare?.Invoke();
        using var job = Job(storage ?? Storage());
        job.FullBackup = fullBackup;
        var report = new JobReportStub();
        job.AddObserver(report);
        await job.BackupAsync(CancellationToken.None);
        return (report.ReportedStates[^1], job.FileErrorList.Count);
    }

    private async Task InterruptAsync(int stopAtFile, bool wait = true, TimeSpan delay = default)
    {
        if (wait)
        {
            await Task.Delay(1100);
        }

        using var interruption = new CancellationTokenSource();
        using var job = Job(Storage(), delay: delay);
        job.InterruptToken = interruption.Token;
        StopAt(job, stopAtFile, interruption.Cancel);
        await job.BackupAsync(interruption.Token);
    }

    private async Task CancelAsync(int stopAtFile)
    {
        await Task.Delay(1100);
        using var cancellation = new CancellationTokenSource();
        using var job = Job(Storage());
        StopAt(job, stopAtFile, cancellation.Cancel);
        await job.BackupAsync(cancellation.Token);
    }

    private async Task DeleteAsync(string version)
    {
        using var job = new DeleteJob(Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository)
        { Version = version };
        await job.DeleteAsync();
    }

    private async Task DeleteAllVisibleAsync()
    {
        foreach (var version in context.QueryManager.GetVersions())
        {
            await DeleteAsync(version.Id);
        }
    }

    private async Task ReplaceDatabaseAsync(string file)
    {
        DbClientFactory.ClosePool();
        File.Delete(context.DbPath + "-wal");
        File.Delete(context.DbPath + "-shm");
        File.Move(file, context.DbPath, overwrite: true);
        await context.ConfigurationManager.InitializeAsync();
    }

    private async Task SqlAsync(string sql)
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        await dbClient.ExecuteNonQueryAsync(sql);
    }

    private async Task<int> CountAsync(string table)
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        return Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM " + table));
    }

    private string[] CopiedPaths() =>
        [.. Directory.GetDirectories(backupDir).SelectMany(dir => Directory.GetFiles(dir, "*", SearchOption.AllDirectories))];

    private string[] CopiedFiles() => [.. CopiedPaths().Select(Path.GetFileName)];

    /// <summary>Returns files of finished backups that are missing or have the wrong size (plain copies only).</summary>
    private async Task<List<string>> BrokenFilesAsync()
    {
        var broken = new List<string>();
        using var dbClient = context.DbFactory.CreateDbClient();
        using var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text,
            "SELECT v.versionID AS version, p.versionDate AS dir, t.filePath AS path, t.fileName AS name, f.fileSize AS size FROM versiontable v " +
            "JOIN filelink l ON l.versionID = v.versionID JOIN fileversiontable f ON f.fileversionID = l.fileversionID " +
            "LEFT JOIN versiontable p ON p.versionID = f.filePackage JOIN filetable t ON t.fileID = f.fileID WHERE v.versionStatus = 0", null);
        while (await reader.ReadAsync())
        {
            var path = Path.Combine(backupDir, reader["dir"] + reader["path"].ToString().Replace('\\', '/') + reader["name"]);
            if (!File.Exists(path) || new FileInfo(path).Length != Convert.ToInt64(reader["size"]))
            {
                broken.Add($"{reader["dir"]}{reader["path"]}{reader["name"]} (backup {reader["version"]})");
            }
        }

        await reader.CloseAsync();
        return broken;
    }

    private async Task AssertAllVersionsIntactAsync(string when)
    {
        Assert.That(context.QueryManager.GetVersions(), Is.Not.Empty, "No finished backup " + when);
        Assert.That(await BrokenFilesAsync(), Is.Empty, "Finished backup refers to missing files " + when);
    }

    private async Task<Dictionary<string, string>> RestoredFilesAsync(string version)
    {
        var destination = Path.Combine(context.RootDir, "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        using var job = new RestoreJob(new FileSystemStorage(context.ConfigurationManager), context.DbFactory,
            context.QueryManager, context.ConfigurationManager, context.VersionQueryRepository)
        {
            Version = int.Parse(version),
            File = @"\",
            Destination = destination,
            FileOverwrite = FileOverwrite.Overwrite,
            Password = password,
        };
        await job.RestoreAsync(CancellationToken.None);
        return Directory.GetFiles(destination, "*", SearchOption.AllDirectories)
            .ToDictionary(Path.GetFileName, File.ReadAllText);
    }

    private async Task<List<string>> RestoredContentsAsync(string name)
    {
        var contents = new List<string>();
        foreach (var version in context.QueryManager.GetVersions())
        {
            if ((await RestoredFilesAsync(version.Id)).TryGetValue(name, out var content))
            {
                contents.Add(content);
            }
        }

        return contents;
    }

    private async Task AssertRestoreAsync()
    {
        var version = await context.QueryManager.GetLastBackupAsync();
        Assert.That(version, Is.Not.Null, "There is no backup to restore.");
        var expected = Directory.GetFiles(sourceDir).ToDictionary(Path.GetFileName, File.ReadAllText);
        Assert.That(await RestoredFilesAsync(version.Id), Is.EquivalentTo(expected), "Restored files differ from the source.");
    }
}

/// <summary>Runs a callback before every call to the storage.</summary>
public class StorageProxy : DispatchProxy
{
    public object Target { get; set; }
    public Action<string, object[]> Before { get; set; }

    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        Before?.Invoke(targetMethod.Name, args);
        try
        {
            return targetMethod.Invoke(Target, args);
        }
        catch (TargetInvocationException ex)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
