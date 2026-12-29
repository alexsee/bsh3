// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Backs up and restores real folders with names and file types that are only possible on Linux and macOS.
/// </summary>
[Platform(Exclude = "Win")]
public class UnixFileSystemTests
{
    private const string Password = "sécret";

    private readonly TestClock clock = new();
    private EngineJobTestContext context;
    private string docs;

    [SetUp]
    public async Task SetUp()
    {
        context = await EngineJobTestContext.CreateAsync("unix");
        docs = Path.Combine(context.RootDir, "docs");
        context.ConfigurationManager.SourceFolder = docs;
        context.ConfigurationManager.BackupFolder = Path.Combine(context.RootDir, "backup");
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(context.ConfigurationManager.BackupFolder);
    }

    [TearDown]
    public async Task TearDown() => await context.DisposeAsync();

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task RestoresEveryFileOfEachBackup(bool compress, bool encrypt)
    {
        context.ConfigurationManager.Compression = compress ? 1 : 0;
        context.ConfigurationManager.Encrypt = encrypt ? 1 : 0;
        context.ConfigurationManager.EncryptPassMD5 = encrypt ? Hash.GetMD5Hash(Password) : "";

        // The source name is repeated below itself, and some names contain a Windows separator.
        Write("a.txt", "one");
        Write("sub/docs/a.txt", "two");
        Write("docs/docs/b.txt", "three");
        Write("grüße 日本 😀 '%_*\".txt", "four");
        Write(@"back\slash.txt", "five");
        Write(@"fol\der/a.txt", "six");
        Write(".hidden", "");
        Directory.CreateDirectory(Path.Combine(docs, "empty"));
        var first = Snapshot(docs);
        await BackupAsync();

        Write("a.txt", "changed");
        File.Delete(Path.Combine(docs, @"back\slash.txt"));
        var second = Snapshot(docs);
        await BackupAsync();

        Assert.That(Snapshot(await RestoreAsync(1)), Is.EqualTo(first));
        Assert.That(Snapshot(await RestoreAsync(2)), Is.EqualTo(second));
    }

    [Test]
    [Platform("Linux")]
    public async Task KeepsNamesThatDifferOnlyByCase()
    {
        Write("Readme", "upper");
        Write("readme", "lower");
        Write("Sub/a", "upper folder");
        Write("sub/a", "lower folder");
        await BackupAsync();

        Assert.That(Snapshot(await RestoreAsync(1)), Is.EqualTo(Snapshot(docs)));
        Assert.That(Snapshot(await RestoreAsync(1, "/docs/sub/")), Is.EqualTo(new[] { "sub/a: lower folder" }));
    }

    [Test]
    [CancelAfter(60_000)]
    public async Task LinksAndPipesAreSkipped(CancellationToken cancellationToken)
    {
        Write("a.txt", "one");
        File.CreateSymbolicLink(Path.Combine(docs, "link"), "a.txt");
        File.CreateSymbolicLink(Path.Combine(docs, "broken"), "missing");
        Directory.CreateSymbolicLink(Path.Combine(docs, "loop"), docs);
        using (var process = Process.Start("mkfifo", [Path.Combine(docs, "pipe")]))
        {
            await process.WaitForExitAsync(cancellationToken);
            Assert.That(process.ExitCode, Is.Zero);
        }

        await BackupAsync();

        Assert.That(Snapshot(await RestoreAsync(1)), Is.EqualTo(new[] { "a.txt: one" }));
    }

    [Test]
    public void FileDeletedDuringTheScanDoesNotMakeItsFolderUnreadable()
    {
        Write("a.txt", "one");
        Write("b.txt", "two");
        Write("c.txt", "three");
        var collector = new FileCollectorService();
        collector.FileExclusionHandlers.Add(new DeleteOtherFiles());

        var files = collector.GetLocalFileList(docs);

        Assert.That(files, Has.Count.EqualTo(1));
        Assert.That(collector.UnreadableFolders, Is.Empty);
    }

    private FileSystemStorage CreateStorage() => new(context.ConfigurationManager);

    private async Task BackupAsync()
    {
        clock.Advance();
        using var job = new BackupJob(
            CreateStorage(),
            context.DbFactory,
            context.QueryManager,
            context.ConfigurationManager,
            new FileCollectorServiceFactory(),
            new VssClientMock(),
            context.VersionQueryRepository,
            context.BackupMutationRepository)
        {
            SourceFolder = docs,
            Title = "",
            Description = "",
            Password = Password,
            Clock = clock.Now,
        };
        await job.BackupAsync(CancellationToken.None);
        Assert.That(job.FileErrorList, Is.Empty);
    }

    private async Task<string> RestoreAsync(int version, string path = "/")
    {
        var destination = Path.Combine(context.RootDir, "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        using var job = new RestoreJob(
            CreateStorage(), context.DbFactory, context.QueryManager, context.ConfigurationManager, context.VersionQueryRepository)
        {
            Version = version,
            File = path,
            Destination = destination,
            Password = Password,
        };
        await job.RestoreAsync(CancellationToken.None);
        Assert.That(job.FileErrorList, Is.Empty);
        return destination;
    }

    private void Write(string name, string content)
    {
        var file = Path.Combine(docs, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, content);
    }

    private static string[] Snapshot(string root) =>
    [
        .. new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Where(entry => entry is FileInfo || !Directory.EnumerateFileSystemEntries(entry.FullName).Any())
            .Select(entry => Path.GetRelativePath(root, entry.FullName) + ": "
                + (entry is FileInfo ? File.ReadAllText(entry.FullName) : "empty folder"))
            .Order(StringComparer.Ordinal)
    ];

    /// <summary>
    /// Deletes the files that the collector has listed but not read yet.
    /// </summary>
    private sealed class DeleteOtherFiles : IFileExclusion
    {
        public bool IsFileExcluded(FileTableRow file)
        {
            foreach (var other in Directory.GetFiles(file.FileRoot).Where(path => path != file.FileNamePath()))
            {
                File.Delete(other);
            }

            return false;
        }
    }
}
