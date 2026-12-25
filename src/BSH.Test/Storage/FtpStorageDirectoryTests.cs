// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using FluentFTP;
using FluentFTP.Exceptions;
using NUnit.Framework;

namespace BSH.Test.Storage;

/// <summary>
/// Covers how <see cref="FtpStorage"/> creates the directories of uploaded files.
/// </summary>
public class FtpStorageDirectoryTests
{
    private readonly ConcurrentDictionary<string, byte[]> files = new();
    private readonly HashSet<string> directories = [];
    private readonly List<string> commands = [];
    private string localFile;
    private string dropConnectionAt;
    private string rejectUploadOf;

    [SetUp]
    public void SetUp()
    {
        files.Clear();
        commands.Clear();
        directories.Clear();
        directories.UnionWith(["/", "/backups"]);
        dropConnectionAt = null;
        rejectUploadOf = null;
        localFile = Path.Combine(Path.GetTempPath(), "bsh-ftp-directory-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(localFile, "content");
    }

    [TearDown]
    public void TearDown()
    {
        File.Delete(localFile);
    }

    [Test]
    public async Task DirectoryIsCheckedAndCreatedOnlyForItsFirstFile()
    {
        await using var server = CreateServer();
        using var storage = OpenStorage(server);

        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\a.txt"), Is.True);
        Assert.That(commands.Where(IsMakeDirectory), Is.EqualTo(new[] { "MKD /backups/v1", "MKD /backups/v1/Docs" }));

        commands.Clear();
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\b.txt"), Is.True);
        Assert.That(storage.CopyFileToStorageCompressed(localFile, @"v1\Docs\c.txt"), Is.True);
        Assert.That(storage.CopyFileToStorageEncrypted(localFile, @"v1\Docs\d.txt", "password"), Is.True);
        Assert.That(commands.Where(IsDirectoryCommand), Is.Empty);

        // Many servers treat names that differ only in case as two directories.
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\docs\a.txt"), Is.True);
        Assert.That(commands.Where(IsMakeDirectory), Is.EqualTo(new[] { "MKD /backups/v1/docs" }));

        Assert.That(files.Keys, Is.EquivalentTo(new[]
        {
            "/backups/v1/Docs/a.txt", "/backups/v1/Docs/b.txt", "/backups/v1/Docs/c.txt.zip",
            "/backups/v1/Docs/d.txt.enc", "/backups/v1/docs/a.txt"
        }));
    }

    [Test]
    public async Task DirectoryDeletedOnTheServerIsCreatedAgain()
    {
        await using var server = CreateServer();
        using var storage = OpenStorage(server);
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\a.txt"), Is.True);

        directories.RemoveWhere(directory => directory.StartsWith("/backups/v1", StringComparison.Ordinal));

        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\b.txt"), Is.True);
        Assert.That(ReadRemoteFile("/backups/v1/Docs/b.txt"), Is.EqualTo("content"));
    }

    [Test]
    public async Task DeleteDirectoryAndOpenForgetKnownDirectories([Values] bool reopen)
    {
        await using var server = CreateServer(sessionCount: 2);
        using var storage = OpenStorage(server);
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\a.txt"), Is.True);

        if (reopen)
        {
            storage.Dispose();
            storage.Open();
        }
        else
        {
            storage.DeleteDirectory("other");
        }

        commands.Clear();
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\b.txt"), Is.True);
        Assert.That(commands, Has.Some.EqualTo("CWD /backups/v1/Docs"));
    }

    [Test]
    public async Task RejectedUploadIsReportedAndTheDirectoryIsCheckedAgain()
    {
        await using var server = CreateServer();
        using var storage = OpenStorage(server);
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\a.txt"), Is.True);

        rejectUploadOf = "/backups/v1/Docs/b.txt";
        commands.Clear();
        var exception = Assert.Throws<FtpException>(() => storage.CopyFileToStorage(localFile, @"v1\Docs\b.txt"));
        Assert.That(exception.InnerException, Is.InstanceOf<FtpCommandException>());
        Assert.That(commands.Count(command => command == "STOR " + rejectUploadOf), Is.EqualTo(2));

        commands.Clear();
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\c.txt"), Is.True);
        Assert.That(commands, Has.Some.EqualTo("CWD /backups/v1/Docs"));
    }

    [Test]
    public async Task UploadContinuesAfterAReconnect(
        [Values("SIZE", "PASV", "STOR")] string lostAt, [Values] bool directoryIsGone)
    {
        await using var server = CreateServer(sessionCount: 2);
        using var storage = OpenStorage(server);
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\a.txt"), Is.True);

        commands.Clear();
        dropConnectionAt = lostAt;
        if (directoryIsGone)
        {
            directories.RemoveWhere(directory => directory.StartsWith("/backups/v1", StringComparison.Ordinal));
        }

        // The file that loses the connection fails, the next one must not.
        Assert.That(TryUpload(storage, @"v1\Docs\b.txt"), Is.False);
        Assert.That(storage.CopyFileToStorage(localFile, @"v1\Docs\c.txt"), Is.True);

        Assert.That(commands, Has.Some.StartsWith("USER"), "The client must have connected again.");
        Assert.That(ReadRemoteFile("/backups/v1/Docs/c.txt"), Is.EqualTo("content"));
    }

    private bool TryUpload(FtpStorage storage, string remoteFile)
    {
        try
        {
            return storage.CopyFileToStorage(localFile, remoteFile);
        }
        catch (FtpException)
        {
            return false;
        }
    }

    private VersionMarkerFtpServer CreateServer(int sessionCount = 1)
    {
        return new VersionMarkerFtpServer([7], sessionCount: sessionCount)
        {
            Files = files,
            ReportsSizes = true,
            Intercept = command =>
            {
                commands.Add(command);
                if (dropConnectionAt != null && command.StartsWith(dropConnectionAt, StringComparison.Ordinal))
                {
                    dropConnectionAt = null;
                    return VersionMarkerFtpServer.DropConnection;
                }

                var argument = command[(command.IndexOf(' ') + 1)..];
                switch (command.Split(' ')[0])
                {
                    case "CWD":
                        return directories.Contains(argument) ? null : "550 Directory not found";
                    case "MKD":
                        directories.Add(argument);
                        return "257 Directory created";
                    case "STOR" when argument == rejectUploadOf || !directories.Contains(argument[..argument.LastIndexOf('/')]):
                        return "550 Upload rejected";
                    default:
                        return null;
                }
            }
        };
    }

    private static FtpStorage OpenStorage(VersionMarkerFtpServer server)
    {
        var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        // A lost connection must not wait for the normal timeout of one minute.
        var field = typeof(FtpStorage).GetField("ftpClient", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var config = ((FtpClient)field.GetValue(storage)!).Config;
        config.ConnectTimeout = config.ReadTimeout = 1000;
        config.DataConnectionConnectTimeout = config.DataConnectionReadTimeout = 1000;
        return storage;
    }

    private static bool IsMakeDirectory(string command)
    {
        return command.StartsWith("MKD", StringComparison.Ordinal);
    }

    private static bool IsDirectoryCommand(string command)
    {
        return IsMakeDirectory(command) || command.StartsWith("CWD", StringComparison.Ordinal);
    }

    private string ReadRemoteFile(string path)
    {
        return Encoding.UTF8.GetString(files[path]);
    }
}
