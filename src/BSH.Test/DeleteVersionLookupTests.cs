// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// The delete dialog lists the active backups that contain each selected file or folder.
/// The query stops early, so rows that do not count must not hide a backup.
/// </summary>
public class DeleteVersionLookupTests
{
    private string databaseDirectory;
    private DbClientFactory factory;
    private QueryManager queryManager;

    [SetUp]
    public async Task Setup()
    {
        databaseDirectory = Directory.CreateTempSubdirectory("bsh-test-delete-versions-").FullName;
        factory = await TestDatabase.CreateAsync(Path.Combine(databaseDirectory, "testdb.db"));
        queryManager = new QueryManager(factory, new FakeConfigurationManager(), null);

        // Backups 1 and 2 are active, 3 and 4 are inactive, 8 and 9 do not exist.
        for (var versionId = 1; versionId <= 4; versionId++)
        {
            await JobSeedHelper.SeedVersionAsync(
                factory, versionId, $"0{versionId}-01-2021 00-00-00", versionStatus: versionId <= 2 ? 0 : 1);
        }

        await factory.ExecuteNonQueryAsync(TestPath.Native("""
            INSERT INTO filetable (fileID, fileName, filePath) VALUES
                (1, 'a.txt', '\docs\'), (2, 'b.txt', '\docs\'), (3, 'c.txt', '\docs\sub\'), (4, 'd.txt', '\other\');
            INSERT INTO fileversiontable (fileversionID, fileID) VALUES (1, 1), (2, 2), (3, 3), (4, 4);
            """));
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(databaseDirectory);
    }

    // The query reads the links of file 1 first. In each case they alone could use up the limit of two rows.
    [TestCase("(1, 3), (1, 4)", TestName = "InactiveBackupsDoNotHideActiveBackups")]
    [TestCase("(1, 8), (1, 9)", TestName = "LinksToMissingBackupsDoNotHideActiveBackups")]
    [TestCase("(1, 1), (1, 1), (1, 1)", TestName = "DuplicateLinksDoNotHideActiveBackups")]
    public async Task FolderFindsEveryActiveBackup(string linksOfFirstFile)
    {
        await LinkFilesAsync($"{linksOfFirstFile}, (2, 1), (3, 2)");

        Assert.That(await GetVersionsAsync(new DeleteContentTarget(null, TestPath.Native(@"\docs\"))), Is.EqualTo(new[] { "2,1" }));
    }

    [Test]
    public async Task EachTargetFindsItsOwnBackups()
    {
        await LinkFilesAsync("(1, 1), (1, 1), (1, 2), (1, 3), (1, 9), (2, 1), (2, 4), (3, 2), (3, 8), (4, 1), (4, 2), (4, 3)");
        await JobSeedHelper.SeedEmptyFolderAsync(factory, 1, 1, TestPath.Native(@"\docs\sub\empty"));
        await JobSeedHelper.SeedEmptyFolderAsync(factory, 1, 3, TestPath.Native(@"\docs\sub\empty"));

        var versions = await GetVersionsAsync(
            new(null, TestPath.Native(@"\docs\")), new("b.txt", TestPath.Native(@"\docs\")), new("missing.txt", TestPath.Native(@"\docs\")),
            new(null, TestPath.Native(@"\docs\sub\")), new("c.txt", TestPath.Native(@"\docs\sub\")), new("d.txt", TestPath.Native(@"\other\")));

        Assert.That(versions, Is.EqualTo(new[] { "2,1", "1", "", "2,1", "2", "2,1" }));
    }

    [Test]
    public async Task FindsNothingWithoutActiveBackups()
    {
        await LinkFilesAsync("(1, 1), (1, 3)");
        await factory.ExecuteNonQueryAsync("UPDATE versiontable SET versionStatus = 1");

        Assert.That(await GetVersionsAsync(new DeleteContentTarget(null, TestPath.Native(@"\docs\"))), Is.EqualTo(new[] { "" }));
    }

    private Task LinkFilesAsync(string links) =>
        factory.ExecuteNonQueryAsync($"INSERT INTO filelink (fileversionID, versionID) VALUES {links}");

    private async Task<string[]> GetVersionsAsync(params DeleteContentTarget[] targets)
    {
        var versions = await queryManager.GetAvailableVersionsForDeleteAsync(targets);
        return versions.Select(items => string.Join(",", items.Select(item => item.Id))).ToArray();
    }
}
