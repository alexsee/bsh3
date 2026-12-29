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
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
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
    private DateTime now;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("unfinished");
        sourceDir = Path.Combine(context.RootDir, "source");
        backupDir = Path.Combine(context.RootDir, "backup");
        password = null;
        now = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Local);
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
    public async Task NewPasswordAfterInterruption_NewBackupRestoresWithIt()
    {
        context.ConfigurationManager.Encrypt = 1;
        password = "old password";
        await InterruptAsync(2);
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
        await InterruptAsync(1);
        Write("new.txt", "new content");
        await BackupAsync(advanceClock: false);

        await AssertAllVersionsIntactAsync("after a restart in the same second");
    }

    [Test]
    public async Task ContinuedBackup_ShowsItsNewFiles()
    {
        await BackupAsync();
        Directory.CreateDirectory(Path.Combine(sourceDir, "sub"));
        Write(Path.Combine("sub", "d.txt"), "new file");
        await InterruptAsync(4);
        await BackupAsync();

        var version = await context.QueryManager.GetLastBackupAsync();
        Assert.That(await context.QueryManager.GetChangedChildFoldersAsync(version.Id, @"\source\"), Is.EquivalentTo(new[] { "sub" }));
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
            AdvanceClock();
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
        AdvanceClock();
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
        AdvanceClock();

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

    [Test]
    public async Task EncryptionEnabledAfterInterruption_NewBackupHasNoReadableFiles([Values] bool fullBackupAfterPlainOne)
    {
        if (fullBackupAfterPlainOne)
        {
            await BackupAsync();
            Write("a.txt", "changed secret of a");
        }

        await InterruptAsync(3);

        // SettingsViewModel.ChangeModeTypeAsync / ucConfig.cmdEncrypt_Click: only the settings change.
        context.ConfigurationManager.Encrypt = 1;
        password = "password";
        var (state, _) = await BackupAsync(fullBackup: fullBackupAfterPlainOne);

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        var version = (await context.QueryManager.GetLastBackupAsync()).Id;
        var readable = await CountAsync("filelink l JOIN fileversiontable f ON f.fileversionID = l.fileversionID " +
            $"WHERE l.versionID = {version} AND f.fileType <> 8");
        Assert.That(readable, Is.Zero, "Files stored without encryption in a backup made with encryption. On the medium: " +
            string.Join(", ", CopiedPaths().Select(path => Path.GetFileName(path) + " = '" + (path.EndsWith(".enc", StringComparison.Ordinal) ? "encrypted" : File.ReadAllText(path)) + "'")));
    }

    [Test]
    public async Task DriveUnpluggedWhileCopying_IncompleteFilesAreNotReused([Values("compressed", "plain")] string kind)
    {
        Write("a.txt", string.Join(" ", Enumerable.Range(0, 5000)));
        context.ConfigurationManager.Compression = kind == "compressed" ? 1 : 0;
        File.Delete(Path.Combine(sourceDir, "b.txt"));
        File.Delete(Path.Combine(sourceDir, "c.txt"));
        var secondSource = Path.Combine(context.RootDir, "second");
        Directory.CreateDirectory(secondSource);
        for (var i = 0; i < 8; i++)
        {
            File.WriteAllText(Path.Combine(secondSource, $"d{i}.txt"), "more files " + new string('x', 50));
        }

        // a.txt is copied, then the drive is gone. The remaining files fail for longer than the delay.
        var unplugged = false;
        AdvanceClock();
        var storage = Storage((method, args) =>
        {
            if (method.StartsWith("CopyFileToStorage", StringComparison.Ordinal) && !((string)args[0]).EndsWith("a.txt", StringComparison.Ordinal))
            {
                unplugged = true;
                Thread.Sleep(100);
                throw new IOException("The device is not connected.");
            }
        });
        ((StorageProxy)(object)storage).Override = method => unplugged && method == "CanWriteToStorage" ? false : null;
        using (var job = Job(storage, delay: TimeSpan.FromMilliseconds(200)))
        {
            job.SourceFolder = sourceDir + "|" + secondSource;
            await job.BackupAsync(CancellationToken.None);
        }

        // The write cache was lost with the drive: half of the data never arrived.
        var stored = CopiedPaths().Single();
        var data = File.ReadAllBytes(stored);
        if (kind == "compressed")
        {
            File.WriteAllBytes(stored, data[..(data.Length / 2)]);
        }
        else
        {
            // CopyFile sets the final size before it writes the data.
            Array.Clear(data, data.Length / 2, data.Length - (data.Length / 2));
            File.WriteAllBytes(stored, data);
        }

        await TestContext.Out.WriteLineAsync("saved entries after unplugging: " + await CountAsync("fileversiontable"));
        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        var restored = await RestoredFilesAsync((await context.QueryManager.GetLastBackupAsync()).Id);
        Assert.That(restored.TryGetValue("a.txt", out var content) && content == File.ReadAllText(Path.Combine(sourceDir, "a.txt")), Is.True,
            "The backup reported success, but a.txt cannot be restored from it. Restored length: " + (content?.Length.ToString() ?? "nothing"));
    }

    [Test]
    public async Task DeletingTheBackupThatReusedFiles_RemovesThemFromTheMedium()
    {
        await PrepareReusedFileOfKeptUnfinishedBackupAsync();

        Assert.That(CopiedFiles(), Does.Not.Contain("d.txt"),
            "The only backup with d.txt was deleted, but the file stays on the medium. Usable entries without a finished backup: " +
            await CountAsync("fileversiontable f WHERE fileStatus = 1 AND NOT EXISTS (SELECT 1 FROM filelink l JOIN versiontable v ON v.versionID = l.versionID WHERE l.fileversionID = f.fileversionID AND v.versionStatus = 0)"));
    }

    [Test]
    public async Task FolderOfAReusedFile_IsDeletedWithFilesThatHaveNoEntry()
    {
        await InterruptAsync(stopAtFile: 2);
        var folder = Directory.GetDirectories(backupDir).Single();

        // A crash can leave a copied file without an entry.
        await File.WriteAllTextAsync(Path.Combine(folder, "unknown.txt"), "copied before a crash");
        await BackupAsync();
        Assert.That(File.Exists(Path.Combine(folder, "unknown.txt")), Is.True, "This folder contains reused files.");

        // Deleting single files does not delete folders. The next deletion must still find this one.
        using (var job = new DeleteSingleJob(Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository))
        {
            await job.DeleteSingleAsync("", @"\source\");
        }

        await DeleteAllVisibleAsync();

        Assert.That(Directory.GetDirectories(backupDir), Is.Empty);
    }

    [Test]
    public async Task FileWithoutAKnownFolder_IsCopiedAgainAndNeverDeletesTheWholeMedium()
    {
        await BackupAsync();
        var damaged = (await context.QueryManager.GetLastBackupAsync()).Id;

        // The migration leaves the folder empty if the backup of a file is missing in a damaged database.
        await SqlAsync("UPDATE fileversiontable SET fileFolder = NULL WHERE fileversionID = (SELECT MIN(fileversionID) FROM fileversiontable)");
        AdvanceClock();
        await BackupAsync();
        await AssertRestoreAsync();

        await DeleteAsync(damaged);

        await AssertRestoreAsync();
    }

    [Test]
    public async Task LeftoverFolderDeletedAfterItsFilesWereReused_NextBackupIsComplete()
    {
        await PrepareReusedFileOfKeptUnfinishedBackupAsync();

        // The app shows one backup. The user removes the other, unknown folder in Explorer.
        var known = (await context.QueryManager.GetLastBackupAsync()).CreationDate.ToString("dd-MM-yyyy HH-mm-ss");
        foreach (var folder in Directory.GetDirectories(backupDir).Where(folder => Path.GetFileName(folder) != known))
        {
            Directory.Delete(folder, true);
        }

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertAllVersionsIntactAsync("after the next backup");
        await AssertRestoreAsync();
    }

    /// <summary>
    /// An unfinished backup copied d.txt. The next backup reuses it, but one source is missing, so the
    /// unfinished backup is kept. Then the user deletes the newer backup. An older one still exists.
    /// </summary>
    private async Task PrepareReusedFileOfKeptUnfinishedBackupAsync()
    {
        await BackupAsync();
        Write("d.txt", "new file d");
        await InterruptAsync(4);
        AdvanceClock();
        using (var job = Job(Storage()))
        {
            job.SourceFolder = sourceDir + "|" + Path.Combine(context.RootDir, "missing");
            await job.BackupAsync(CancellationToken.None);
        }

        Assert.That(context.QueryManager.GetVersions(), Has.Count.EqualTo(2));
        await DeleteAsync((await context.QueryManager.GetLastBackupAsync()).Id);
        Assert.That(context.QueryManager.GetVersions(), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DisablingEncryption_IsNotBlockedByHiddenFiles()
    {
        context.ConfigurationManager.Encrypt = 1;
        password = "password";
        await BackupAsync();
        var known = Directory.GetDirectories(backupDir).Single();
        Write("d.txt", "new file");
        await InterruptAsync(4);
        foreach (var folder in Directory.GetDirectories(backupDir).Where(folder => folder != known))
        {
            Directory.Delete(folder, true);
        }

        var report = new JobReportStub();
        using (var job = new EditJob(Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository) { Password = password })
        {
            job.AddObserver(report);
            await job.EditAsync();
            Assert.That(context.ConfigurationManager.Encrypt, Is.Zero,
                $"All files of visible backups are decrypted, but the job reported {report.ReportedStates[^1]} for: " +
                string.Join(", ", job.FileErrorList.Select(error => error.File.FileName)));
        }
    }

    [Test]
    public async Task FileHistoryOfReusedFile_RowIsMarkedAsVisibleBackup()
    {
        await InterruptAsync(3);
        await BackupAsync();
        var history = (await context.QueryManager.GetVersionsByFileAsync("a.txt", @"\source\")).Single();
        var version = await context.QueryManager.GetLastBackupAsync();
        Assert.That(history.FilePackage, Is.EqualTo(version.Id));
        // frmFileProperties enables "Change" (open this backup) only for status 0.
        Assert.That(history.VersionStatus, Is.EqualTo("0"), "The backup is visible, but its history entry says it is not.");
    }

    [Test]
    public async Task ChangingTheTargetWithOnlyAnUnfinishedBackup_LeavesNothingOnTheOldTarget()
    {
        await InterruptAsync(3);
        var oldTarget = backupDir;
        await DeleteAllVisibleAsync();
        backupDir = Path.Combine(context.RootDir, "other-medium");
        Directory.CreateDirectory(backupDir);
        context.ConfigurationManager.BackupFolder = backupDir;
        await BackupAsync();
        await AssertAllVersionsIntactAsync("on the new target");

        Assert.That(Directory.GetFiles(oldTarget, "*.txt", SearchOption.AllDirectories), Is.Empty,
            $"Files stay on the old target. Unfinished entries that could still remove them: {await CountAsync("versiontable WHERE versionStatus = 2")}");
    }

    [Test]
    public async Task SeveralInterruptions_AllBackupsStayCompleteAndDeletable([Values] bool encrypt, [Values] bool cleanupFails)
    {
        context.ConfigurationManager.Encrypt = encrypt ? 1 : 0;
        password = encrypt ? "password" : null;
        await InterruptAsync(1);
        await InterruptAsync(2);
        Write("b.txt", "b changed between the interruptions");
        await InterruptAsync(2);
        IStorageProvider Failing() => cleanupFails ? Storage((method, _) =>
        {
            if (method.StartsWith("DeleteDirectory", StringComparison.Ordinal) || method.StartsWith("DeleteFile", StringComparison.Ordinal))
            {
                throw new IOException("cleanup fails");
            }
        }) : null;
        var copies = await CountAsync("fileversiontable");
        await BackupAsync(Failing());
        await AssertRestoreAsync();
        await BackupAsync(Failing());
        await AssertRestoreAsync();
        Write("c.txt", "c changed later");
        await BackupAsync(Failing());
        await AssertRestoreAsync();
        var versions = context.QueryManager.GetVersions();
        Assert.That(versions, Has.Count.EqualTo(2), $"copies before: {copies}");
        await DeleteAsync(versions[1].Id);
        await AssertRestoreAsync();
        await BackupAsync();
        await AssertRestoreAsync();
        await DeleteAllVisibleAsync();
        Assert.That(CopiedFiles(), Is.Empty);
        await BackupAsync();
        await AssertRestoreAsync();
    }

    [Test]
    public async Task ImportedDatabaseWithEntriesOfRemovedUnfinishedFiles_NextBackupIsComplete()
    {
        await BackupAsync();
        Write("a.txt", "second content of a");
        await BackupAsync();
        Write("d.txt", "file that only the interrupted backup copied");
        await InterruptAsync(4);
        await DeleteAsync(context.QueryManager.GetVersions(false)[0].Id);
        await CancelAsync(1);
        var staging = Path.Combine(context.RootDir, "import.db");
        File.Copy(Path.Combine(backupDir, "backup.bshdb"), staging);
        await ReplaceDatabaseAsync(staging);
        Assert.That(await CountAsync("fileversiontable WHERE fileStatus = 2"), Is.EqualTo(1), "The import must contain the removed file.");
        context.ConfigurationManager.SourceFolder = sourceDir;
        context.ConfigurationManager.BackupFolder = backupDir;

        var (state, _) = await BackupAsync();

        Assert.That(state, Is.EqualTo(JobState.FINISHED));
        await AssertAllVersionsIntactAsync("after import and backup");
        await AssertRestoreAsync();
    }

    [Test]
    [Category("Smoke")]
    public async Task StopDuringARefresh_KeepsTheBackupUsable()
    {
        await BackupAsync();
        var before = await context.QueryManager.GetLastBackupAsync();

        // The backup has its new date, but the database on the medium still has the old one.
        var stopped = Storage((method, _) =>
        {
            if (method == "UploadDatabaseFile")
            {
                throw new IOException("The application stopped.");
            }
        });
        Assert.ThrowsAsync<DatabaseFileNotUpdatedException>(() => BackupAsync(stopped));

        var refreshed = context.QueryManager.GetVersions().Single();
        Assert.That(refreshed.Id, Is.EqualTo(before.Id));
        Assert.That(refreshed.CreationDate, Is.GreaterThan(before.CreationDate), "The stop must happen after the date was changed.");
        await AssertAllVersionsIntactAsync("after the stop");
        await AssertRestoreAsync();

        // The cleanup of a later interrupted backup must not touch the folder of the good backup.
        Write("d.txt", "new file");
        await InterruptAsync(4);
        await CancelAsync(1);
        await AssertAllVersionsIntactAsync("after the cleanup of an interrupted backup");

        await DeleteAllVisibleAsync();
        Assert.That(Directory.GetDirectories(backupDir), Is.Empty);
    }

    [Test]
    public async Task RefreshedBackups_GetTheNewDateAndKeepTheirFiles()
    {
        await BackupAsync();
        var first = await context.QueryManager.GetLastBackupAsync();
        await BackupAsync();
        await BackupAsync();

        var refreshed = context.QueryManager.GetVersions().Single();
        Assert.Multiple(() =>
        {
            Assert.That(refreshed.Id, Is.EqualTo(first.Id));
            Assert.That(refreshed.CreationDate, Is.GreaterThan(first.CreationDate));
            Assert.That(refreshed.Size, Is.GreaterThan(0));
        });
        Assert.That((await context.QueryManager.GetFilesByVersionAsync(refreshed.Id, @"\source\")).Select(file => file.FilePackage),
            Is.All.EqualTo(refreshed.Id));

        Write("a.txt", "changed content");
        await BackupAsync();
        await DeleteAsync(refreshed.Id);
        await AssertAllVersionsIntactAsync("after deleting the refreshed backup");
        await AssertRestoreAsync();
    }

    [Test]
    public async Task FailedDatabaseUpdateDuringARefresh_KeepsTheBackupUsable()
    {
        await BackupAsync();
        var before = await context.QueryManager.GetLastBackupAsync();
        await SqlAsync("CREATE TRIGGER failingUpdate BEFORE UPDATE OF versionDate ON versiontable BEGIN SELECT RAISE(ABORT, 'disk I/O error'); END");

        await BackupAsync();

        Assert.That((await context.QueryManager.GetLastBackupAsync()).CreationDate, Is.EqualTo(before.CreationDate));
        await AssertAllVersionsIntactAsync("after the failed update");
        await AssertRestoreAsync();
        await SqlAsync("DROP TRIGGER failingUpdate");
        await BackupAsync();
        Assert.That((await context.QueryManager.GetLastBackupAsync()).CreationDate, Is.GreaterThan(before.CreationDate));
        await AssertRestoreAsync();
    }

    [Test]
    [Category("Smoke")]
    public async Task FileThatCannotBeDeleted_KeepsTheBackupUntilALaterDeletion()
    {
        await BackupAsync();
        Write("a.txt", "second, longer content of a");
        Write("b.txt", "second, longer content of b");
        await BackupAsync();
        var older = context.QueryManager.GetVersions(false)[0].Id;
        var failing = Storage((method, args) =>
        {
            if (method == "DeleteFileFromStorage" && ((string)args[0]).EndsWith("a.txt", StringComparison.Ordinal))
            {
                throw new IOException("The file is locked.");
            }
        });

        Assert.That(await DeleteAsync(older, failing), Is.EqualTo(JobState.ERROR));

        // c.txt is shared. b.txt is deleted, and only the locked file is left in the older backup.
        var remaining = await context.QueryManager.GetFilesByVersionAsync(older, @"\source\");
        Assert.That(context.QueryManager.GetVersions().Single(version => version.Id == older).HasUnusableFiles, Is.True);
        Assert.That(remaining.Select(file => (file.FileName, file.FileStatus)), Is.EqualTo(new[] { ("a.txt", "0") }));
        Assert.That(await RestoredContentsAsync("a.txt"), Does.Contain("content of a.txt"));
        Assert.That(double.Parse(context.ConfigurationManager.BackupSize), Is.EqualTo(StoredSize()));
        await AssertAllVersionsIntactAsync("after the failed deletion");
        await AssertRestoreAsync();

        Assert.That(await DeleteAsync(older), Is.EqualTo(JobState.FINISHED));

        Assert.That(context.QueryManager.GetVersions(), Has.Count.EqualTo(1));
        Assert.That(CopiedFiles(), Is.EquivalentTo(new[] { "a.txt", "b.txt", "c.txt" }));
        Assert.That(double.Parse(context.ConfigurationManager.BackupSize), Is.EqualTo(StoredSize()));
        await AssertRestoreAsync();
    }

    [Test]
    public async Task DeletingAllBackupsWithALockedFile_LeavesOnlyThatFile()
    {
        await BackupAsync();
        Write("a.txt", "second, longer content of a");
        await BackupAsync();
        IStorageProvider Failing() => Storage((method, args) =>
        {
            if (method == "DeleteFileFromStorage" && ((string)args[0]).EndsWith("a.txt", StringComparison.Ordinal))
            {
                throw new IOException("The file is locked.");
            }
        });
        foreach (var version in context.QueryManager.GetVersions(false))
        {
            await DeleteAsync(version.Id, Failing());
        }

        Assert.That(context.QueryManager.GetVersions(), Has.Count.EqualTo(2));
        Assert.That(CopiedFiles(), Is.EqualTo(new[] { "a.txt", "a.txt" }), "The shared files are not needed anymore.");

        // The remaining files must not end up in a new backup.
        await BackupAsync();
        await AssertRestoreAsync();
        Assert.That(await CountAsync("filelink l JOIN fileversiontable f ON f.fileversionID = l.fileversionID WHERE f.fileStatus = 0"), Is.EqualTo(2));

        await DeleteAllVisibleAsync();
        Assert.That(CopiedFiles(), Is.Empty);
        Assert.That(context.QueryManager.GetVersions(), Is.Empty);
    }

    [Test]
    [Category("Smoke")]
    public async Task MediumRemovedDuringADeletion_OnlyForgetsDeletedFiles()
    {
        await BackupAsync();
        var version = (await context.QueryManager.GetLastBackupAsync()).Id;
        var unplugged = backupDir + "-unplugged";
        var deletions = 0;
        var storage = Storage((method, _) =>
        {
            if (method == "DeleteFileFromStorage" && ++deletions == 2)
            {
                Directory.Move(backupDir, unplugged);
            }
        });

        Assert.ThrowsAsync<DatabaseFileNotUpdatedException>(() => DeleteAsync(version, storage));

        Directory.Move(unplugged, backupDir);
        Assert.That(context.QueryManager.GetVersions().Select(item => item.Id), Is.EqualTo(new[] { version }));
        Assert.That(await CountAsync("filelink"), Is.EqualTo(2));
        Assert.That(CopiedFiles(), Has.Length.EqualTo(2));

        Assert.That(await DeleteAsync(version), Is.EqualTo(JobState.FINISHED));
        Assert.That(context.QueryManager.GetVersions(), Is.Empty);
        Assert.That(CopiedFiles(), Is.Empty);
    }

    [Test]
    [Category("Smoke")]
    public async Task CanceledDeletion_DoesNotLetRetentionRemoveAnOlderCompleteBackup()
    {
        await BackupAsync();
        Write("a.txt", "second, longer content of a");
        Write("b.txt", "second, longer content of b");
        await BackupAsync();
        var older = context.QueryManager.GetVersions(false)[0].Id;
        var newer = context.QueryManager.GetVersions(false)[1].Id;

        Assert.That(await CancelDeletionAsync(newer, afterDeletedFiles: 1), Is.EqualTo(JobState.CANCELED));
        Assert.That(context.QueryManager.GetVersions().Single(version => version.Id == newer).HasUnusableFiles, Is.True);

        // Both backups are from the same day, so automatic retention keeps only one.
        var deleted = new List<string>();
        var runner = new ScheduledBackupRunner(
            context.ConfigurationManager,
            context.QueryManager,
            async version =>
            {
                deleted.Add(version);
                await DeleteAsync(version);
                return new JobSessionResult { Started = true };
            },
            _ => Task.CompletedTask);
        await runner.RemoveOldBackupsAsync(new SchedulePolicy(new ScheduleSettings { RetentionMode = ScheduleRetentionMode.Automatic }));

        Assert.That(deleted, Does.Not.Contain(older));
        Assert.That((await RestoredFilesAsync(older)).Keys, Is.EquivalentTo(new[] { "a.txt", "b.txt", "c.txt" }));

        // The next backup must not rely on the files that are left.
        await BackupAsync();
        await AssertRestoreAsync();
    }

    [Test]
    public async Task DeletionCanceledAfterItsLastFile_IsFinished()
    {
        await BackupAsync();
        Write("a.txt", "second, longer content of a");
        await BackupAsync();
        var newer = context.QueryManager.GetVersions()[0].Id;

        // Only a.txt belongs to this backup alone. The others are shared, so nothing could mark it as incomplete.
        Assert.That(await CancelDeletionAsync(newer, afterDeletedFiles: 1), Is.EqualTo(JobState.FINISHED));

        Assert.That(context.QueryManager.GetVersions().Select(version => version.Id), Does.Not.Contain(newer));
    }

    [TestCase("", "")]
    [TestCase("zip", ".zip")]
    [TestCase("enc", ".enc")]
    public async Task FinishedBackup_WritesRecentFilesToTheDiskFirst(string storedAs, string extension)
    {
        if (storedAs == "zip")
        {
            context.ConfigurationManager.Compression = 1;
            context.ConfigurationManager.ExcludeCompression = "";
            foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
            {
                Write(name, new string('x', 100) + name);
            }
        }
        else if (storedAs == "enc")
        {
            password = "secret";
            context.ConfigurationManager.Encrypt = 1;
        }

        var flushed = new List<string>();
        var visibleDuringFlush = 0;
        var storage = Storage((method, args) =>
        {
            if (method == "FlushToDisk")
            {
                flushed.Add(Path.GetFileName(((string)args[0]).Replace('\\', '/')));
                visibleDuringFlush += context.QueryManager.GetVersions().Count;
            }
        });

        Assert.That((await BackupWithRecentFilesAsync(storage)).State, Is.EqualTo(JobState.FINISHED));

        Assert.That(flushed, Is.EquivalentTo(new[] { "a.txt" + extension, "b.txt" + extension, "c.txt" + extension }));
        Assert.That(visibleDuringFlush, Is.Zero);
        await AssertRestoreAsync();
    }

    [Test]
    public async Task FileThatCannotBeWrittenToTheDisk_IsReportedAndCopiedAgain()
    {
        var storage = Storage((method, args) =>
        {
            if (method == "FlushToDisk" && ((string)args[0]).EndsWith("b.txt", StringComparison.Ordinal))
            {
                throw new IOException("The disk is damaged.");
            }
        });

        Assert.That(await BackupWithRecentFilesAsync(storage), Is.EqualTo((JobState.ERROR, 1)));
        var version = (await context.QueryManager.GetLastBackupAsync()).Id;
        Assert.That((await RestoredFilesAsync(version)).Keys, Is.EquivalentTo(new[] { "a.txt", "c.txt" }));

        Assert.That((await BackupAsync()).State, Is.EqualTo(JobState.FINISHED));
        await AssertRestoreAsync();
    }

    [Test]
    public async Task MediumRemovedBeforeRecentFilesAreOnTheDisk_DoesNotFinishTheBackup()
    {
        var unplugged = backupDir + "-unplugged";
        var storage = Storage((method, _) =>
        {
            if (method == "FlushToDisk" && Directory.Exists(backupDir))
            {
                Directory.Move(backupDir, unplugged);
            }
        });

        Assert.That((await BackupWithRecentFilesAsync(storage)).State, Is.EqualTo(JobState.ERROR));

        Assert.That(context.QueryManager.GetVersions(), Is.Empty);
        Directory.Move(unplugged, backupDir);
        await BackupAsync();
        await AssertRestoreAsync();
    }

    [Test]
    public async Task FlushToDisk_KeepsTheFileAndItsAttributes()
    {
        await BackupAsync();
        var path = CopiedPaths()[0];
        var content = await File.ReadAllTextAsync(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        using var storage = new FileSystemStorage(context.ConfigurationManager);

        storage.FlushToDisk(Path.GetRelativePath(backupDir, path));

        Assert.That(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly), Is.True);
        Assert.That(await File.ReadAllTextAsync(path), Is.EqualTo(content));
        File.SetAttributes(path, FileAttributes.Normal);
        await using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.That(() => storage.FlushToDisk(Path.GetRelativePath(backupDir, path)), Throws.Nothing, "A file in use is not lost.");
        }

        Assert.That(() => storage.FlushToDisk("missing.txt"), Throws.InstanceOf<IOException>());
    }

    private double StoredSize() => CopiedPaths().Sum(path => new FileInfo(path).Length);

    /// <summary>Gives the next backup a later date, and files written from now on a later modification time.</summary>
    private void AdvanceClock() => now = now.AddMinutes(1);

    private void Write(string name, string content)
    {
        var path = Path.Combine(sourceDir, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTime(path, now);
    }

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
        if (context.ConfigurationManager.Encrypt == 1 && !BackupPassword.IsCorrect(context.ConfigurationManager, password))
        {
            BackupPassword.EnableEncryption(context.ConfigurationManager, password);
        }

        var job = new BackupJob(storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
            new FileCollectorServiceFactory(), new VssClientMock(), context.VersionQueryRepository,
            context.BackupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "Review",
            Description = "",
            Password = password,
            ProgressDelay = delay,
            Clock = () => now,
        };
        return job;
    }

    private static void StopAt(BackupJob job, int number, Action stop)
    {
        var files = 0;
        job.AddObserver(new JobReportStub { OnReportFileProgress = _ => { if (++files == number) { stop(); } } });
    }

    private async Task<(JobState State, int Errors)> BackupAsync(
        IStorageProvider storage = null, bool fullBackup = false, bool advanceClock = true, Action prepare = null, TimeSpan delay = default)
    {
        if (advanceClock)
        {
            AdvanceClock();
        }

        prepare?.Invoke();
        using var job = Job(storage ?? Storage(), delay);
        job.FullBackup = fullBackup;
        var report = new JobReportStub();
        job.AddObserver(report);
        await job.BackupAsync(CancellationToken.None);
        return (report.ReportedStates[^1], job.FileErrorList.Count);
    }

    /// <summary>All copied files are too new to be on the disk for sure.</summary>
    private Task<(JobState State, int Errors)> BackupWithRecentFilesAsync(IStorageProvider storage) =>
        BackupAsync(storage, delay: TimeSpan.FromHours(1));

    private async Task InterruptAsync(int stopAtFile, TimeSpan delay = default)
    {
        AdvanceClock();
        using var interruption = new CancellationTokenSource();
        using var job = Job(Storage(), delay: delay);
        job.InterruptToken = interruption.Token;
        StopAt(job, stopAtFile, interruption.Cancel);
        await job.BackupAsync(interruption.Token);
    }

    private async Task CancelAsync(int stopAtFile)
    {
        AdvanceClock();
        using var cancellation = new CancellationTokenSource();
        using var job = Job(Storage());
        StopAt(job, stopAtFile, cancellation.Cancel);
        await job.BackupAsync(cancellation.Token);
    }

    private async Task<JobState> DeleteAsync(string version, IStorageProvider storage = null, CancellationToken token = default)
    {
        using var job = new DeleteJob(storage ?? Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository)
        { Version = version };
        var report = new JobReportStub();
        job.AddObserver(report);
        await job.DeleteAsync(token);
        return report.ReportedStates[^1];
    }

    private async Task<JobState> CancelDeletionAsync(string version, int afterDeletedFiles)
    {
        using var cancellation = new CancellationTokenSource();
        var deletions = 0;
        var storage = Storage((method, _) =>
        {
            if (method == "DeleteFileFromStorage" && ++deletions == afterDeletedFiles)
            {
                cancellation.Cancel();
            }
        });
        return await DeleteAsync(version, storage, cancellation.Token);
    }

    private async Task DeleteAllVisibleAsync()
    {
        if (context.QueryManager.GetVersions().Count == 0)
        {
            // JobSessionRunner.RunBatchDeleteAsync without versions.
            await DeleteAsync(null);
        }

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
            "SELECT v.versionID AS version, f.fileFolder AS dir, t.filePath AS path, t.fileName AS name, f.fileSize AS size FROM versiontable v " +
            "JOIN filelink l ON l.versionID = v.versionID JOIN fileversiontable f ON f.fileversionID = l.fileversionID " +
            "JOIN filetable t ON t.fileID = f.fileID WHERE v.versionStatus = 0", null);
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

/// <summary>Runs callbacks before and after every call to the storage.</summary>
public class StorageProxy : DispatchProxy
{
    public object Target { get; set; }
    public Action<string, object[]> Before { get; set; }
    public Action<string> After { get; set; }

    /// <summary>Returns a result to use instead of calling the storage, or null.</summary>
    public Func<string, object> Override { get; set; }

    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        Before?.Invoke(targetMethod.Name, args);
        if (Override?.Invoke(targetMethod.Name) is { } result)
        {
            return result;
        }

        try
        {
            var returned = targetMethod.Invoke(Target, args);
            After?.Invoke(targetMethod.Name);
            return returned;
        }
        catch (TargetInvocationException ex)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
