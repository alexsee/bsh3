// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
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
/// Runs random sequences of backups, deletions, retention, and decryption. Many jobs are canceled, stopped,
/// crash, or cannot delete a file. After every step, each backup is restored and compared with the files that
/// the source had at that time. A failure prints its seed and the steps, and the same seed repeats them.
/// </summary>
/// <remarks>
/// Not covered: FTP, changing or moving the medium, removing it during a job, and power loss.
/// </remarks>
public class RandomOperationsTests
{
    private const string Password = "secret";

    private enum Disturbance { None, Cancel, Interrupt, Crash, FailedDeletion }

    /// <summary>What a backup must contain. It is damaged after a deletion that was not completed.</summary>
    private sealed record Backup(Dictionary<string, string> Files)
    {
        public bool Damaged { get; set; }
    }

    private readonly Dictionary<string, Backup> backups = [];
    private readonly List<string> steps = [];
    private EngineJobTestContext context;
    private Random random;
    private string sourceDir;
    private string backupDir;
    private DateTime now;
    private int fileCounter;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("random");
        sourceDir = Path.Combine(context.RootDir, "source");
        backupDir = Path.Combine(context.RootDir, "backup");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(backupDir);
        context.ConfigurationManager.SourceFolder = sourceDir;
        context.ConfigurationManager.BackupFolder = backupDir;
        backups.Clear();
        steps.Clear();
        fileCounter = 0;

        // Retention uses the current time, so all backups must be in the past.
        now = DateTime.Now.AddDays(-60);
    }

    [TearDown]
    public async Task Cleanup() => await context.DisposeAsync();

    [Test]
    public Task BackupsStayComplete([Range(1, 12)] int seed) => RunAsync(seed, stepCount: 20);

    [Test]
    [Explicit("Takes several minutes. Use it after larger changes to the jobs.")]
    public Task BackupsStayComplete_ManySeeds([Range(1000, 1199)] int seed) => RunAsync(seed, stepCount: 40);

    private async Task RunAsync(int seed, int stepCount)
    {
        random = new Random(seed);
        try
        {
            for (var step = 0; step < stepCount; step++)
            {
                await RunRandomStepAsync();
                await AssertBackupsAsync();
            }

            await AssertEverythingCanBeDeletedAsync();
        }
        catch
        {
            await TestContext.Out.WriteLineAsync($"Steps of seed {seed}:{Environment.NewLine}{string.Join(Environment.NewLine, steps)}");
            throw;
        }
    }

    private Task RunRandomStepAsync() => random.Next(100) switch
    {
        < 60 => BackupAsync(),
        < 75 => DeleteAsync(),
        < 84 => DeleteFileAsync(),
        < 92 => RunRetentionAsync(),
        _ => DecryptAsync(),
    };

    private async Task BackupAsync()
    {
        ChangeSource();
        ChangeStorageFormat();
        if (random.Next(4) != 0)
        {
            // Backup folders are named by second. The others must get the next free name.
            now = now.AddMinutes(random.Next(3) switch { 0 => random.Next(1, 60), 1 => random.Next(60, 600), _ => random.Next(600, 1800) });
        }

        var before = Versions();
        var undisturbed = await RunJobAsync("backup", async (storage, token, interruptToken, report) =>
        {
            using var job = new BackupJob(storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
                new FileCollectorServiceFactory(), new VssClientMock(), context.VersionQueryRepository, context.BackupMutationRepository)
            {
                Title = "Random",
                Description = "",
                SourceFolder = sourceDir,
                Password = Password,
                FullBackup = random.Next(8) == 0,
                InterruptToken = interruptToken,
                ProgressDelay = random.Next(4) == 0 ? TimeSpan.FromHours(1) : TimeSpan.Zero,
                Clock = () => now,
            };
            job.AddObserver(report);
            await job.BackupAsync(token);
            Assert.That(job.FileErrorList, Is.Empty);
        });

        var source = ReadFiles(sourceDir);
        foreach (var version in Versions())
        {
            var old = before.SingleOrDefault(other => other.Id == version.Id);
            if (old == null || old.CreationDate != version.CreationDate)
            {
                // An unchanged source only gives the last backup a new date. After this step, its content is
                // compared with the source.
                backups[version.Id] = new Backup(new Dictionary<string, string>(source));
            }
        }

        Assert.That(before.Select(version => version.Id).Except(Versions().Select(version => version.Id)), Is.Empty, "A backup removed another one.");
        if (undisturbed)
        {
            var newest = Versions()[0];
            Assert.That(backups[newest.Id].Files, Is.EquivalentTo(source));
            Assert.That(newest.HasUnusableFiles, Is.False);
        }
    }

    private async Task DeleteAsync()
    {
        if (Versions() is { Count: > 0 } versions)
        {
            await DeleteVersionAsync(Pick(versions).Id);
        }
    }

    private async Task DeleteVersionAsync(string version)
    {
        var undisturbed = await RunJobAsync("delete backup " + version, async (storage, token, _, report) =>
        {
            using var job = new DeleteJob(storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
                context.VersionQueryRepository, context.BackupMutationRepository)
            { Version = version };
            job.AddObserver(report);
            await job.DeleteAsync(token);
        });

        if (Versions().All(other => other.Id != version))
        {
            backups.Remove(version);
            return;
        }

        Assert.That(undisturbed, Is.False, "A deleted backup is still in the list.");

        // The job can stop before the first file, so this backup can still be complete.
        backups[version].Damaged = Versions().Single(other => other.Id == version).HasUnusableFiles
            || (await RestoreAsync(version)).Count < backups[version].Files.Count;
    }

    /// <summary>Deletes one file from all backups.</summary>
    private async Task DeleteFileAsync()
    {
        // Deleting the last marked file of a damaged backup by its name also removes the mark. That is not checked.
        var damagedFiles = backups.Values.Where(backup => backup.Damaged).SelectMany(backup => backup.Files.Keys).ToHashSet();
        var candidates = backups.Values.SelectMany(backup => backup.Files.Keys).Distinct().Except(damagedFiles).Order(StringComparer.Ordinal).ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        var file = Pick(candidates);
        var undisturbed = await RunJobAsync("delete file " + file, async (storage, token, _, report) =>
        {
            using var job = new DeleteSingleJob(storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
                context.VersionQueryRepository, context.BackupMutationRepository);
            job.AddObserver(report);
            await job.DeleteSingleAsync(Path.GetFileName(file), StoredFolder(file), null, token);
        });

        foreach (var (version, backup) in backups.Where(entry => entry.Value.Files.ContainsKey(file)))
        {
            var stored = (await context.QueryManager.GetFilesByVersionAsync(version, StoredFolder(file)))
                .SingleOrDefault(entry => entry.FileName == Path.GetFileName(file));
            if (stored == null)
            {
                backup.Files.Remove(file);
            }
            else
            {
                Assert.That(undisturbed, Is.False, "A deleted file is still in a backup.");
                backup.Damaged |= stored.FileStatus == "0";
            }
        }
    }

    private async Task RunRetentionAsync()
    {
        var settings = new ScheduleSettings
        {
            RetentionMode = random.Next(4) == 0 ? ScheduleRetentionMode.Interval : ScheduleRetentionMode.Automatic,
            RetentionInterval = random.Next(40, 60),
        };
        steps.Add("retention " + settings.RetentionMode);
        var complete = Versions().Where(version => !backups[version.Id].Damaged).ToList();
        var runner = new ScheduledBackupRunner(
            context.ConfigurationManager,
            context.QueryManager,
            async version =>
            {
                await DeleteVersionAsync(version);
                return new JobSessionResult { Started = true };
            },
            _ => Task.CompletedTask);
        await runner.RemoveOldBackupsAsync(new SchedulePolicy(settings));

        bool IsComplete(VersionDetails version) => backups.TryGetValue(version.Id, out var backup) && !backup.Damaged;
        if (settings.RetentionMode == ScheduleRetentionMode.Interval)
        {
            Assert.That(complete.Count == 0 || IsComplete(complete.MaxBy(version => version.CreationDate)), "Retention removed the newest complete backup.");
            return;
        }

        foreach (var removed in complete.Where(version => !IsComplete(version)))
        {
            Assert.That(complete.Any(version => IsComplete(version)
                && version.CreationDate > removed.CreationDate
                && WeekStart(version.CreationDate) == WeekStart(removed.CreationDate)), $"Retention removed backup {removed.Id} without a newer complete one.");
        }
    }

    private async Task DecryptAsync()
    {
        if (context.ConfigurationManager.Encrypt == 0)
        {
            return;
        }

        try
        {
            await RunJobAsync("decrypt", async (storage, token, _, report) =>
            {
                using var job = new EditJob(storage, context.DbFactory, context.QueryManager, context.ConfigurationManager,
                    context.VersionQueryRepository, context.BackupMutationRepository)
                { Password = Password };
                job.AddObserver(report);
                await job.EditAsync(token);
            });
        }
        catch (OperationCanceledException)
        {
            steps.Add("  canceled before the first file");
        }
    }

    /// <returns>False if a disturbance happened. It does not happen if the job ends before that point.</returns>
    private async Task<bool> RunJobAsync(string name, Func<IStorageProvider, CancellationToken, CancellationToken, JobReportStub, Task> runAsync)
    {
        var disturbance = random.Next(100) switch
        {
            < 45 => Disturbance.None,
            < 58 => Disturbance.Cancel,
            < 70 => name == "backup" ? Disturbance.Interrupt : Disturbance.Cancel,
            < 90 => Disturbance.Crash,
            _ => Disturbance.FailedDeletion,
        };
        steps.Add($"{name} ({disturbance})");

        using var cancellation = new CancellationTokenSource();
        using var interruption = new CancellationTokenSource();
        var stopAt = random.Next(1, disturbance == Disturbance.Crash ? 40 : 8);
        var position = 0;
        var disturbed = false;
        var savedState = Path.Combine(context.RootDir, "crash");
        var report = new JobReportStub();
        var storage = DispatchProxy.Create<IStorageProvider, StorageProxy>();
        var hook = (StorageProxy)(object)storage;
        hook.Target = new FileSystemStorage(context.ConfigurationManager);

        switch (disturbance)
        {
            case Disturbance.Cancel or Disturbance.Interrupt:
                report.OnReportFileProgress = _ =>
                {
                    if (++position == stopAt)
                    {
                        disturbed = true;
                        if (disturbance == Disturbance.Interrupt)
                        {
                            interruption.Cancel();
                        }

                        cancellation.Cancel();
                    }
                };
                break;

            case Disturbance.Crash:
                void SaveStateAt(string point)
                {
                    if (++position == stopAt)
                    {
                        disturbed = true;
                        steps.Add("  crash " + point);
                        SaveState(savedState);
                    }
                }

                hook.Before = (method, _) => SaveStateAt("before " + method);
                hook.After = method => SaveStateAt("after " + method);
                break;

            case Disturbance.FailedDeletion:
                hook.Before = (method, _) =>
                {
                    if (method.StartsWith("DeleteFileFromStorage", StringComparison.Ordinal) && random.Next(3) == 0)
                    {
                        disturbed = true;
                        steps.Add("  a file cannot be deleted");
                        throw new IOException("The file is locked.");
                    }
                };
                break;
        }

        await runAsync(storage, cancellation.Token, interruption.Token, report);

        if (disturbance == Disturbance.Crash && disturbed)
        {
            // Nothing that the job did after this point has happened.
            await LoadStateAsync(savedState);
        }

        return !disturbed;
    }

    private void SaveState(string folder)
    {
        TempDirectory.DeleteBestEffort(folder);
        CopyDirectory(backupDir, folder);
        File.Delete(folder + ".db");
        using var connection = new SQLiteConnection($"Data Source={context.DbPath}");
        connection.Open();
        using var command = new SQLiteCommand($"VACUUM INTO '{folder}.db'", connection);
        command.ExecuteNonQuery();
    }

    private async Task LoadStateAsync(string folder)
    {
        DbClientFactory.ClosePool();
        File.Delete(context.DbPath + "-wal");
        File.Delete(context.DbPath + "-shm");
        File.Move(folder + ".db", context.DbPath, overwrite: true);
        Directory.Delete(backupDir, recursive: true);
        Directory.Move(folder, backupDir);
        await context.ConfigurationManager.InitializeAsync();
    }

    private void ChangeSource()
    {
        for (var changes = random.Next(4); changes > 0; changes--)
        {
            var files = ReadFiles(sourceDir).Keys.Order(StringComparer.Ordinal).ToList();
            switch (random.Next(5))
            {
                case 0 when files.Count > 1:
                    File.Delete(Path.Combine(sourceDir, Pick(files)));
                    break;
                case 1 or 2 when files.Count > 1:
                    WriteSourceFile(Pick(files));
                    break;
                default:
                    // A source file can have the extension of an encrypted one.
                    WriteSourceFile(Path.Combine(
                        Pick(new[] { "", "sub", Path.Combine("sub", "deep") }),
                        "file" + random.Next(12) + Pick(new[] { ".txt", ".txt", ".txt", ".txt.enc" })));
                    break;
            }
        }

        if (ReadFiles(sourceDir).Count == 0)
        {
            WriteSourceFile("first.txt");
        }
    }

    private void WriteSourceFile(string file)
    {
        // Every content has its own size, because backups compare files by size and time.
        var path = Path.Combine(sourceDir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, $"{++fileCounter:0000}".PadRight(40 + fileCounter, 'x'));
        File.SetLastWriteTime(path, now);
    }

    private void ChangeStorageFormat()
    {
        if (random.Next(5) == 0)
        {
            context.ConfigurationManager.Compression = random.Next(2);
            steps.Add("compression " + context.ConfigurationManager.Compression);
        }

        if (random.Next(6) == 0 && context.ConfigurationManager.Encrypt == 0)
        {
            context.ConfigurationManager.Encrypt = 1;
            context.ConfigurationManager.EncryptPassMD5 = Hash.GetMD5Hash(Password);
            steps.Add("encryption on");
        }
    }

    private async Task AssertBackupsAsync()
    {
        var versions = Versions();
        Assert.That(versions.Select(version => version.Id), Is.EquivalentTo(backups.Keys));
        foreach (var version in versions)
        {
            var backup = backups[version.Id];
            var restored = await RestoreAsync(version.Id);
            if (backup.Damaged)
            {
                Assert.That(restored, Is.SubsetOf(backup.Files), $"Backup {version.Id} has wrong files.");
                Assert.That(version.HasUnusableFiles, Is.True, $"Backup {version.Id} is damaged but looks complete.");
            }
            else
            {
                Assert.That(restored, Is.EquivalentTo(backup.Files), $"Backup {version.Id} is not complete.");
            }
        }
    }

    private async Task AssertEverythingCanBeDeletedAsync()
    {
        // Without backups, the application runs one job without a version. It removes hidden files of unfinished backups.
        var versions = Versions().Select(version => version.Id).ToList();
        foreach (var version in versions.Count > 0 ? versions : [null])
        {
            using var job = new DeleteJob(new FileSystemStorage(context.ConfigurationManager), context.DbFactory, context.QueryManager,
                context.ConfigurationManager, context.VersionQueryRepository, context.BackupMutationRepository)
            { Version = version };
            await job.DeleteAsync();
        }

        Assert.That(Versions(), Is.Empty);
        Assert.That(
            Directory.GetDirectories(backupDir).SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)),
            Is.Empty,
            "Files are left after all backups were deleted.");
    }

    private async Task<Dictionary<string, string>> RestoreAsync(string version)
    {
        var destination = Path.Combine(context.RootDir, "restored");
        TempDirectory.DeleteBestEffort(destination);
        Directory.CreateDirectory(destination);
        using var job = new RestoreJob(new FileSystemStorage(context.ConfigurationManager), context.DbFactory,
            context.QueryManager, context.ConfigurationManager, context.VersionQueryRepository)
        {
            Version = int.Parse(version),
            File = TestPath.Native(@"\"),
            Destination = destination,
            FileOverwrite = FileOverwrite.Overwrite,
            Password = Password,
        };
        await job.RestoreAsync(CancellationToken.None);
        return ReadFiles(destination);
    }

    /// <summary>Newest first.</summary>
    private List<VersionDetails> Versions() => context.QueryManager.GetVersions();

    private T Pick<T>(IReadOnlyList<T> items) => items[random.Next(items.Count)];

    private string StoredFolder(string file) =>
        TestPath.Native($@"\{Path.GetFileName(sourceDir)}\{Path.GetDirectoryName(file).Replace('/', '\\')}").TrimEnd(Path.DirectorySeparatorChar) + TestPath.Native(@"\");

    private static DateTime WeekStart(DateTime date) => date.Date.AddDays(-(int)date.DayOfWeek);

    private static Dictionary<string, string> ReadFiles(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(folder, file), File.ReadAllText);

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
}
