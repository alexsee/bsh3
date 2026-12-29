// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Cli;
using Brightbits.BSH.Engine.Database;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Runs the commands on real folders, with names that are only possible on Linux and macOS.
/// </summary>
[Platform(Exclude = "Win")]
public class CommandsTests
{
    private const string Password = "sécret";
    private string folder;
    private string docs;
    private string target;

    [SetUp]
    public void SetUp()
    {
        folder = Directory.CreateTempSubdirectory("bsh-cli-").FullName;
        docs = Path.Combine(folder, "docs");
        target = Path.Combine(folder, "target");
        Directory.CreateDirectory(docs);
        Environment.SetEnvironmentVariable(Commands.PasswordVariable, Password);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(Commands.PasswordVariable, null);
        DbClientFactory.ClosePool();
        Directory.Delete(folder, recursive: true);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task RestoresEveryFileOfEachBackup(bool compress, bool encrypt)
    {
        // The source name is repeated below itself, and the last names contain a Windows separator.
        Write("a.txt", "one");
        Write("sub/docs/a.txt", "two");
        Write("docs/docs/b.txt", "three");
        Write("grüße 日本 😀 '%_*\".txt", "four");
        Write(@"back\slash.txt", "five");
        Write(@"fol\der/a.txt", "six");
        Write(".hidden", "");
        Directory.CreateDirectory(Path.Combine(docs, "empty"));
        await InitAsync(new InitOptions { Compress = compress, Encrypt = encrypt });
        var first = Snapshot(docs);
        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));

        Write("a.txt", "changed");
        File.Delete(Path.Combine(docs, @"back\slash.txt"));
        var second = Snapshot(docs);
        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));

        Assert.That(await RestoreAsync(1, "out1"), Is.EqualTo(ExitCode.Success));
        Assert.That(await RestoreAsync(2, "out2"), Is.EqualTo(ExitCode.Success));
        Assert.That(Snapshot(Path.Combine(folder, "out1", "docs")), Is.EqualTo(first));
        Assert.That(Snapshot(Path.Combine(folder, "out2", "docs")), Is.EqualTo(second));
    }

    [Test]
    [Platform("Linux")]
    public async Task KeepsNamesThatDifferOnlyByCase()
    {
        Write("Readme", "upper");
        Write("readme", "lower");
        Write("Sub/a", "upper folder");
        Write("sub/a", "lower folder");
        var expected = Snapshot(docs);
        await InitAsync(new InitOptions());

        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));
        Assert.That(await RestoreAsync(1, "out"), Is.EqualTo(ExitCode.Success));
        Assert.That(Snapshot(Path.Combine(folder, "out", "docs")), Is.EqualTo(expected));

        Assert.That(await RestoreAsync(1, "part", "/docs/sub"), Is.EqualTo(ExitCode.Success));
        Assert.That(Snapshot(Path.Combine(folder, "part")), Is.EqualTo(new[] { "docs/sub/a: lower folder" }));
    }

    [Test]
    [CancelAfter(60_000)]
    public async Task LinksAndPipesAreSkipped()
    {
        Write("a.txt", "one");
        File.CreateSymbolicLink(Path.Combine(docs, "link"), "a.txt");
        File.CreateSymbolicLink(Path.Combine(docs, "broken"), "missing");
        Directory.CreateSymbolicLink(Path.Combine(docs, "loop"), docs);
        using (var process = Process.Start("mkfifo", [Path.Combine(docs, "pipe")]))
        {
            await process.WaitForExitAsync();
            Assert.That(process.ExitCode, Is.Zero);
        }

        await InitAsync(new InitOptions());

        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));
        Assert.That(await RestoreAsync(1, "out"), Is.EqualTo(ExitCode.Success));
        Assert.That(Snapshot(Path.Combine(folder, "out", "docs")), Is.EqualTo(new[] { "a.txt: one" }));
    }

    [Test]
    public async Task ExcludedPathsAreNotStored()
    {
        Write("a.txt", "one");
        Write("cache/b.txt", "two");
        Write("skip.txt", "three");
        await InitAsync(new InitOptions { Excludes = [Path.Combine(docs, "cache") + "/", Path.Combine(docs, "skip.txt")] });

        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));
        Assert.That(await RestoreAsync(1, "out"), Is.EqualTo(ExitCode.Success));
        Assert.That(Snapshot(Path.Combine(folder, "out", "docs")), Is.EqualTo(new[] { "a.txt: one" }));
    }

    [Test]
    public async Task EmptyMountPointIsNotUsedAsTarget()
    {
        Write("a.txt", "one");
        await InitAsync(new InitOptions());
        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));
        Directory.Move(target, target + "-unmounted");
        Directory.CreateDirectory(target);

        Assert.ThrowsAsync<CliException>(BackupAsync);

        Assert.That(Directory.EnumerateFileSystemEntries(target), Is.Empty);
    }

    [Test]
    public void TargetInsideTheSourceIsRefusedAlsoThroughALink()
    {
        var link = Path.Combine(folder, "link");
        Directory.CreateSymbolicLink(link, docs);
        target = Path.Combine(link, "target");

        Assert.ThrowsAsync<CliException>(() => InitAsync(new InitOptions()));

        Assert.That(Directory.EnumerateFileSystemEntries(docs), Is.Empty);
    }

    [Test]
    public async Task ExistingFilesAreReplacedOnlyOnRequest()
    {
        Write("a.txt", "one");
        await InitAsync(new InitOptions());
        Assert.That(await BackupAsync(), Is.EqualTo(ExitCode.Success));
        Write("a.txt", "newer");

        await CreateCommands().RestoreAsync(new RestoreOptions { Version = 1 });
        Assert.That(await File.ReadAllTextAsync(Path.Combine(docs, "a.txt")), Is.EqualTo("newer"));

        await CreateCommands().RestoreAsync(new RestoreOptions { Version = 1, Overwrite = true });
        Assert.That(await File.ReadAllTextAsync(Path.Combine(docs, "a.txt")), Is.EqualTo("one"));
    }

    private Commands CreateCommands() => new(Path.Combine(folder, "data"), CancellationToken.None, CancellationToken.None);

    private Task<int> InitAsync(InitOptions options)
    {
        options.Sources = [docs + "/"];
        options.Target = target;
        return CreateCommands().InitAsync(options);
    }

    private Task<int> BackupAsync() => CreateCommands().BackupAsync(new BackupOptions());

    private Task<int> RestoreAsync(int version, string destination, string path = null) =>
        CreateCommands().RestoreAsync(new RestoreOptions
        {
            Version = version,
            Path = path,
            Destination = Path.Combine(folder, destination)
        });

    private void Write(string name, string content)
    {
        var file = Path.Combine(docs, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, content);
    }

    private static string[] Snapshot(string root)
    {
        return new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Where(entry => entry is FileInfo || !Directory.EnumerateFileSystemEntries(entry.FullName).Any())
            .Select(entry => Path.GetRelativePath(root, entry.FullName) + ": "
                + (entry is FileInfo ? File.ReadAllText(entry.FullName) : "empty folder"))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
