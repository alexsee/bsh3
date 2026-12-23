// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test.Integration;

/// <summary>
/// Files that a delete job cannot remove from the medium disappear for the user, and later jobs remove them (#841).
/// </summary>
[Category("Smoke")]
public class LeftoverFileTests
{
    private const string Password = "password";

    private EngineJobTestContext context;
    private string sourceDir;
    private string backupDir;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("leftover");
        sourceDir = Path.Combine(context.RootDir, "source");
        backupDir = Path.Combine(context.RootDir, "backup");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(backupDir);
        context.ConfigurationManager.BackupFolder = backupDir;
        context.ConfigurationManager.SourceFolder = sourceDir;
    }

    [TearDown]
    public async Task Cleanup() => await context.DisposeAsync();

    [Test]
    public async Task MediumRemovedDuringDelete_LaterJobRemovesOnlyTheLeftovers(
        [Values] bool entireBackup, [Values("backup", "delete", "delete file")] string laterJob)
    {
        // The second backup still uses shared.txt in the folder of the first one.
        Write("shared.txt", "shared");
        Write("sub/a.txt", "old a");
        Write("sub/b.txt", "old b");
        Write("sub/c.txt", "old c");
        var first = await BackupAsync();
        File.Delete(Path.Combine(sourceDir, "sub", "a.txt"));
        File.Delete(Path.Combine(sourceDir, "sub", "b.txt"));
        File.Delete(Path.Combine(sourceDir, "sub", "c.txt"));
        Write("later.txt", "later");
        var second = await BackupAsync();

        var unplugged = backupDir + "-unplugged";
        var deletions = 0;
        var storage = Storage((method, _) =>
        {
            if (IsFileDeletion(method) && ++deletions == 2)
            {
                Directory.Move(backupDir, unplugged);
            }
        });
        var report = new JobReportStub();
        Assert.ThrowsAsync<DatabaseFileNotUpdatedException>(() => entireBackup
            ? DeleteAsync(first, storage, report)
            : DeleteSingleAsync("", @"\source\sub\", storage, report));
        Directory.Move(unplugged, backupDir);

        Assert.That(report.ReportedStates[^1], Is.EqualTo(JobState.ERROR));
        Assert.That(context.QueryManager.GetVersions().Select(version => version.Id),
            Is.EquivalentTo(entireBackup ? new[] { second } : [first, second]));
        var leftovers = StoredFiles().Except(["shared.txt", "later.txt"]).ToArray();
        Assert.That(leftovers, Has.Length.EqualTo(2));
        await AssertHiddenAsync(leftovers[0], first);

        switch (laterJob)
        {
            case "backup":
                await BackupAsync();
                break;
            case "delete":
                await DeleteAsync(second);
                break;
            default:
                await DeleteSingleAsync("later.txt", @"\source\");
                break;
        }

        Assert.That(StoredFiles(), Is.EquivalentTo((laterJob, entireBackup) switch
        {
            ("backup", _) => new[] { "shared.txt", "later.txt" },
            ("delete", true) => [],
            _ => ["shared.txt"]
        }));
        Assert.That(await CountAsync("fileversiontable"), Is.EqualTo(StoredFiles().Length));
        Assert.That(await CountAsync("filetable"), Is.EqualTo(StoredFiles().Length));
        if (laterJob != "delete" || !entireBackup)
        {
            Assert.That(await RestoreAsync("shared.txt"), Is.EqualTo("shared"));
        }
    }

    [Test]
    public async Task LeftoverIsNeitherReusedNorForgottenWhileItCannotBeDeleted([Values] bool entireBackup)
    {
        Write("a.txt", "content of a");
        var first = await BackupAsync();
        IStorageProvider Locked() => Storage((method, _) =>
        {
            if (IsFileDeletion(method) || method == "DeleteDirectory")
            {
                throw new UnauthorizedAccessException("locked");
            }
        });
        var report = new JobReportStub();
        await (entireBackup ? DeleteAsync(first, Locked(), report) : DeleteSingleAsync("a.txt", @"\source\", Locked(), report));
        Assert.That(report.ReportedStates[^1], Is.EqualTo(JobState.ERROR));

        // The source did not change, but the backup needs its own copy.
        await BackupAsync(Locked());

        Assert.That(StoredFiles(), Is.EqualTo(new[] { "a.txt", "a.txt" }));
        Assert.That(await CountAsync("fileversiontable WHERE filePackage < 0"), Is.EqualTo(1));

        // Deleting the same file again must not forget the older leftover either.
        report = new JobReportStub();
        await DeleteSingleAsync("a.txt", @"\source\", Locked(), report);
        Assert.That(report.ReportedStates[^1], Is.EqualTo(JobState.ERROR));
        Assert.That(await CountAsync("fileversiontable WHERE filePackage < 0"), Is.EqualTo(2));

        await BackupAsync();

        Assert.That(StoredFiles(), Is.EqualTo(new[] { "a.txt" }));
        Assert.That(await RestoreAsync("a.txt"), Is.EqualTo("content of a"));
    }

    [Test]
    public async Task DecryptedFileAtThePathOfALeftover_IsKept()
    {
        // "note.txt" is stored as "note.txt.enc", where the decrypted "note.txt.enc" belongs.
        context.ConfigurationManager.Encrypt = 1;
        Write("note.txt", "deleted by the user");
        Write("note.txt.enc", "still needed");
        await BackupAsync();
        IStorageProvider Locked() => Storage((method, args) =>
        {
            if (IsFileDeletion(method) && ((string)args[0]).EndsWith("note.txt", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("locked");
            }
        });
        await DeleteSingleAsync("note.txt", @"\source\", Locked());

        using (var job = new EditJob(Locked(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository) { Password = Password })
        {
            await job.EditAsync();
            Assert.That(job.FileErrorList, Is.Empty);
        }

        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
        File.Delete(Path.Combine(sourceDir, "note.txt"));
        await BackupAsync();

        Assert.That(await CountAsync("fileversiontable"), Is.EqualTo(1));
        Assert.That(await RestoreAsync("note.txt.enc"), Is.EqualTo("still needed"));
    }

    [Test]
    public async Task Ftp_FailedDeletionIsRetriedByALaterJob([Values] bool entireBackup)
    {
        const string date = "01-01-2021 00-00-00";
        var files = new ConcurrentDictionary<string, byte[]>
        {
            ["/backups/backup.bshv"] = "0"u8.ToArray(),
            [$"/backups/{date}/docs/a.txt"] = "a"u8.ToArray(),
            [$"/backups/{date}/docs/shared.txt"] = "shared"u8.ToArray()
        };
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 1, date);
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 2, "02-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 3, "03-01-2021 00-00-00");
        await JobSeedHelper.SeedFileForVersionAsync(context.DbFactory, 1, 1, 1, "a.txt", @"\docs\", 3, "");
        await JobSeedHelper.SeedFileForVersionAsync(context.DbFactory, 2, 2, 1, "shared.txt", @"\docs\", 3, "");
        await context.DbFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (2, 2)");
        var locked = true;
        await using var server = new VersionMarkerFtpServer(Encoding.UTF8.GetBytes("0"), sessionCount: 4)
        {
            Files = files,
            Intercept = command => locked && command.StartsWith("DELE", StringComparison.Ordinal) && command.EndsWith("a.txt", StringComparison.Ordinal)
                ? "450 File busy"
                : null
        };
        FtpStorage FtpStorage() => new(
            "127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", encryption: false, currentStorageVersion: 0);

        await (entireBackup ? DeleteAsync("1", FtpStorage()) : DeleteSingleAsync("a.txt", @"\docs\", FtpStorage()));
        Assert.That(files.Keys, Does.Contain($"/backups/{date}/docs/a.txt"));
        Assert.That(await CountAsync("filelink WHERE fileversionID = 1"), Is.Zero);

        locked = false;
        files["/backups/backup.bshv"] = "0"u8.ToArray();
        await DeleteAsync("3", FtpStorage());

        Assert.That(files.Keys, Does.Not.Contain($"/backups/{date}/docs/a.txt"));
        Assert.That(files.Keys, Does.Contain($"/backups/{date}/docs/shared.txt"));
        Assert.That(await CountAsync("fileversiontable"), Is.EqualTo(1));
    }

    [Test]
    public async Task RefreshedBackup_MovesItsLeftoversToTheNewFolder()
    {
        Write("a.txt", "a");
        Write("b.txt", "b");
        await BackupAsync();
        IStorageProvider Locked() => Storage((method, _) =>
        {
            if (IsFileDeletion(method))
            {
                throw new UnauthorizedAccessException("locked");
            }
        });
        foreach (var name in new[] { "a.txt", "b.txt" })
        {
            await DeleteSingleAsync(name, @"\source\", Locked());
            File.Delete(Path.Combine(sourceDir, name));
        }

        // Without files in the source, the last backup only gets a new date and folder name.
        var before = Directory.GetDirectories(backupDir).Single();
        await BackupAsync(Locked());
        Assert.That(Directory.GetDirectories(backupDir).Single(), Is.Not.EqualTo(before));
        Assert.That(StoredFiles(), Has.Length.EqualTo(2));

        await BackupAsync();

        Assert.That(StoredFiles(), Is.Empty);
        Assert.That(await CountAsync("fileversiontable"), Is.Zero);
    }

    [Test]
    public async Task ManyLeftoversInOneFolder_AreFoundQuickly()
    {
        const int count = 20000;
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 1, "01-01-2021 00-00-00");
        using var dbClient = context.DbFactory.CreateDbClient();
        const string numbers = "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 20000) ";
        await dbClient.ExecuteNonQueryAsync("INSERT INTO filetable (fileID, fileName, filePath) " + numbers + @"SELECT i, 'f' || i, '\docs\' FROM n");
        await dbClient.ExecuteNonQueryAsync(
            "INSERT INTO fileversiontable (fileversionID, fileStatus, fileType, filePackage, fileID, longfilename) " + numbers + "SELECT i, 0, 1, -1, i, '' FROM n");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var files = context.VersionQueryRepository.GetLeftoverFiles(dbClient);

        Assert.That(files.Tables[0].Rows, Has.Count.EqualTo(count));
        // Comparing every leftover with every file of its folder takes more than a minute.
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(15)));
    }

    private static bool IsFileDeletion(string method) => method.StartsWith("DeleteFileFromStorage", StringComparison.Ordinal);

    private async Task AssertHiddenAsync(string fileName, string version)
    {
        const string folder = @"\source\sub\";
        var query = context.QueryManager;
        Assert.That(await query.GetVersionsByFileAsync(fileName, folder), Is.Empty);
        Assert.That(await query.SearchFilesByVersionAsync(version, fileName), Is.Empty);
        Assert.That(await query.HasChangesOrNewAsync(folder, version), Is.False);
        Assert.That(await query.GetChangedChildFoldersAsync(version, @"\source\"), Is.Empty);
        Assert.That(await query.GetNumberOfFilesAsync(), Is.EqualTo(2));
    }

    private void Write(string name, string content)
    {
        var path = Path.Combine(sourceDir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content);
    }

    private string[] StoredFiles() =>
        [.. Directory.GetDirectories(backupDir).SelectMany(dir => Directory.GetFiles(dir, "*", SearchOption.AllDirectories)).Select(Path.GetFileName)];

    private IStorageProvider Storage(Action<string, object[]> before = null)
    {
        var proxy = DispatchProxy.Create<IStorageProvider, StorageProxy>();
        var hook = (StorageProxy)(object)proxy;
        hook.Target = new FileSystemStorage(context.ConfigurationManager);
        hook.Before = before;
        return proxy;
    }

    /// <summary>Runs a backup and returns the ID of the latest one.</summary>
    private async Task<string> BackupAsync(IStorageProvider storage = null)
    {
        // Every backup gets its own folder, named by the second it starts.
        await Task.Delay(1100);
        using var job = new BackupJob(storage ?? Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            new FileCollectorServiceFactory(), new VssClientMock(), context.VersionQueryRepository, context.BackupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "Test",
            Description = "",
            Password = Password
        };
        await job.BackupAsync(CancellationToken.None);
        Assert.That(job.FileErrorList, Is.Empty);
        return (await context.QueryManager.GetLastBackupAsync()).Id;
    }

    private async Task DeleteAsync(string version, IStorageProvider storage = null, JobReportStub report = null)
    {
        using var job = new DeleteJob(storage ?? Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository)
        { Version = version };
        job.AddObserver(report ?? new JobReportStub());
        await job.DeleteAsync();
    }

    private async Task DeleteSingleAsync(string fileName, string path, IStorageProvider storage = null, JobReportStub report = null)
    {
        using var job = new DeleteSingleJob(storage ?? Storage(), context.DbFactory, context.QueryManager, context.ConfigurationManager,
            context.VersionQueryRepository, context.BackupMutationRepository);
        job.AddObserver(report ?? new JobReportStub());
        await job.DeleteSingleAsync(fileName, path);
    }

    private async Task<string> RestoreAsync(string fileName)
    {
        var destination = Path.Combine(context.RootDir, "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        using var job = new RestoreJob(new FileSystemStorage(context.ConfigurationManager), context.DbFactory,
            context.QueryManager, context.ConfigurationManager, context.VersionQueryRepository)
        {
            Version = int.Parse((await context.QueryManager.GetLastBackupAsync()).Id),
            File = @"\",
            Destination = destination,
            FileOverwrite = FileOverwrite.Overwrite,
            Password = Password
        };
        await job.RestoreAsync(CancellationToken.None);
        return File.ReadAllText(Directory.GetFiles(destination, fileName, SearchOption.AllDirectories).Single());
    }

    private async Task<int> CountAsync(string table)
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        return Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM " + table));
    }
}
