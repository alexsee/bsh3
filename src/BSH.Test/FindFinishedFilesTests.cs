// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers the lookup of all files before a backup copies them.
/// </summary>
public class FindFinishedFilesTests
{
    private const string FolderPath = @"\docs\";

    private static readonly DateTime Modified = new(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc);

    private EngineJobTestContext context;
    private DbClient dbClient;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("find-finished-files");
        dbClient = context.DbFactory.CreateDbClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        dbClient.Dispose();
        await context.DisposeAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    [SetCulture("de-DE")]
    public async Task ReturnsTheSameAsTheSingleLookups(bool inTransaction)
    {
        dbClient.KeepConnectionOpen();
        var kinds = Enum.GetValues<DateTimeKind>();
        var files = new List<(string FileName, string FilePath, double FileSize, DateTime FileDateModified)>();
        foreach (var kind in kinds)
        {
            var modified = DateTime.SpecifyKind(Modified, kind);
            await AddFileAsync($"known-{kind}.txt", modified);
            await AddFileAsync($"known-{kind}.txt", modified);
            await AddFileAsync($"unfinished-{kind}.txt", modified, fileStatus: 2);
            foreach (var searchedKind in kinds)
            {
                var searched = DateTime.SpecifyKind(Modified, searchedKind);
                files.Add(($"known-{kind}.txt", FolderPath, 5, searched));
                files.Add(($"unknown-{kind}.txt", FolderPath, 5, searched));
                files.Add(($"known-{kind}.txt", FolderPath, 5, searched.AddSeconds(1)));
                files.Add(($"unfinished-{kind}.txt", FolderPath, 5, searched));
                files.Add(($"known-{kind}.txt", FolderPath, 5, searched.AddMilliseconds(400)));
                files.Add(($"known-{kind}.txt", FolderPath, 6, searched));
                files.Add(($"known-{kind}.txt", @"\other\", 5, searched));
            }
        }

        if (inTransaction)
        {
            // Only this transaction can see the file.
            dbClient.BeginTransaction();
            await AddFileAsync("new.txt", Modified);
            files.Add(("new.txt", FolderPath, 5, Modified));
        }

        var expected = new List<(long?, long?)>();
        foreach (var file in files)
        {
            var fileId = await context.BackupMutationRepository.GetFileIdAsync(dbClient, file.FileName, file.FilePath);
            expected.Add((fileId, fileId is { } id
                ? await context.BackupMutationRepository.GetMatchingFileVersionIdAsync(dbClient, id, file.FileSize, file.FileDateModified)
                : null));
        }

        var found = await context.BackupMutationRepository.FindFinishedFilesAsync(dbClient, files);

        Assert.That(found, Is.EqualTo(expected));
        Assert.That(found[0].FileVersionId, Is.EqualTo(2), "The newest match is used.");
        Assert.That(found[1], Is.EqualTo(((long?)null, (long?)null)));
        Assert.That(found[2].FileId, Is.Not.Null);
        Assert.That(found[2].FileVersionId, Is.Null);
        Assert.That(found[3].FileId, Is.Not.Null);
        Assert.That(found[3].FileVersionId, Is.Null);
        Assert.That(found[^1].FileVersionId, inTransaction ? Is.Not.Null : Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedLookupLeavesTheClientUsable(bool inTransaction)
    {
        dbClient.KeepConnectionOpen();
        foreach (var name in new[] { "a.txt", "broken.txt", "c.txt" })
        {
            await AddFileAsync(name, Modified);
        }

        // The view fails only for the second file, after the commands already ran for the first one.
        await dbClient.ExecuteNonQueryAsync("ALTER TABLE fileversiontable RENAME TO storedversions");
        await dbClient.ExecuteNonQueryAsync(
            "CREATE VIEW fileversiontable AS SELECT fileversionID, fileID, fileStatus, fileFolder, fileDateModified, " +
            "CASE WHEN fileID = 2 THEN abs(-9223372036854775807 - 1) ELSE fileSize END AS fileSize FROM storedversions");
        var files = new[] { "a.txt", "broken.txt", "c.txt" }.Select(name => (name, FolderPath, 5d, Modified)).ToList();
        if (inTransaction)
        {
            dbClient.BeginTransaction();
        }

        Assert.ThrowsAsync<SQLiteException>(
            async () => await context.BackupMutationRepository.FindFinishedFilesAsync(dbClient, files));

        // SQLite refuses these changes while a statement is still running.
        await dbClient.ExecuteNonQueryAsync("DROP VIEW fileversiontable");
        await dbClient.ExecuteNonQueryAsync("ALTER TABLE storedversions RENAME TO fileversiontable");
        dbClient.CommitTransaction();

        var found = await context.BackupMutationRepository.FindFinishedFilesAsync(dbClient, files);
        Assert.That(found.Select(file => file.FileVersionId), Is.EqualTo(new long?[] { 1, 2, 3 }));
    }

    [Test]
    public void ConnectionThatDoesNotStayOpenIsRejected()
    {
        Assert.ThrowsAsync<InvalidOperationException>(
            async () => await context.BackupMutationRepository.FindFinishedFilesAsync(dbClient, []));
    }

    private async Task AddFileAsync(string name, DateTime modified, int fileStatus = 1)
    {
        var repository = context.BackupMutationRepository;
        var fileId = await repository.GetFileIdAsync(dbClient, name, FolderPath)
            ?? await repository.CreateFileAsync(dbClient, name, FolderPath);
        await repository.AddFileVersionWithLinkAsync(dbClient, fileId, 1, 5, modified, modified, 1, "", "");
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE fileversiontable SET fileStatus = @status, fileFolder = '01-07-2026 10-00-00' WHERE fileversionID = (SELECT MAX(fileversionID) FROM fileversiontable)",
            [("status", fileStatus)]);
    }
}
