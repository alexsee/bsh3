// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading.Tasks;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// The query decides which stored files are deleted from the medium when a file is removed from selected backups.
/// </summary>
public class DeleteSelectedVersionsQueryTests
{
    private EngineJobTestContext context;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("delete-selected");

        // The first content is linked by backups 1 and 2, the second one only by backup 3.
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 1, "01-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 2, "02-01-2021 00-00-00");
        await JobSeedHelper.SeedVersionAsync(context.DbFactory, 3, "03-01-2021 00-00-00");
        await SeedFileAsync(fileVersionId: 10, versionId: 1);
        await SeedFileAsync(fileVersionId: 10, versionId: 2, filePackage: 1);
        await SeedFileAsync(fileVersionId: 20, versionId: 3);
    }

    [TearDown]
    public async Task Cleanup()
    {
        await context.DisposeAsync();
    }

    [TestCase(new[] { 1, 2 }, new long[] { 10 })]
    [TestCase(new[] { 3 }, new long[] { 20 })]
    [TestCase(new[] { 1, 2, 3 }, new long[] { 10, 20 })]
    public async Task FileOnlyInSelectedBackupsIsDeleted(int[] versionIds, long[] expected)
    {
        Assert.That(await GetFilesToDeleteAsync(versionIds), Is.EquivalentTo(expected));
    }

    [TestCase(new[] { 2 }, new long[0])]
    [TestCase(new[] { 2, 3 }, new long[] { 20 })]
    public async Task FileInAnotherBackupIsKept(int[] versionIds, long[] expected)
    {
        Assert.That(await GetFilesToDeleteAsync(versionIds), Is.EquivalentTo(expected));
    }

    [Test]
    public async Task DamagedLinkWithoutAFileDoesNotKeepOtherFiles()
    {
        await context.DbFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (NULL, 1)");

        Assert.That(await GetFilesToDeleteAsync([2, 3]), Is.EqualTo(new long[] { 20 }));
    }

    [Test]
    public async Task DamagedLinkWithoutABackupKeepsItsFile()
    {
        await context.DbFactory.ExecuteNonQueryAsync("INSERT INTO filelink (fileversionID, versionID) VALUES (20, NULL)");

        Assert.That(await GetFilesToDeleteAsync([1, 2, 3]), Is.EqualTo(new long[] { 10 }));
    }

    private Task SeedFileAsync(int fileVersionId, int versionId, int filePackage = -1)
    {
        return JobSeedHelper.SeedFileForVersionAsync(
            context.DbFactory, 1, fileVersionId, versionId, "report.txt", TestPath.Native(@"\docs\"), 1, "", filePackage);
    }

    private async Task<List<long>> GetFilesToDeleteAsync(int[] versionIds)
    {
        var result = new List<long>();
        using var dbClient = context.DbFactory.CreateDbClient();
        using var reader = await context.VersionQueryRepository.GetFileVersionsExclusiveToVersionsForDeleteSingleAsync(dbClient, 1, versionIds);
        while (await reader.ReadAsync())
        {
            result.Add(reader.GetInt64(reader.GetOrdinal("fileversionid")));
        }

        return result;
    }
}
