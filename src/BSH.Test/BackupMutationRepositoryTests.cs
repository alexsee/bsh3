// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class BackupMutationRepositoryTests
{
    private EngineJobTestContext context;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("mutation-repository");
    }

    [TearDown]
    public async Task TearDown()
    {
        await context.DisposeAsync();
    }

    [TestCase(new long[0])]
    [TestCase(new long[] { 3, 1, 2 })]
    [TestCase(new long[] { 5, 4, 5, 5 })]
    [TestCase(new long[] { 9007199254740993, long.MaxValue })]
    public async Task AddFileLinksKeepsOrderAndDuplicates(long[] fileVersionIds)
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        dbClient.BeginTransaction();
        await context.BackupMutationRepository.AddFileLinksAsync(dbClient, [8], 1);
        await context.BackupMutationRepository.AddFileLinksAsync(dbClient, fileVersionIds, 2);
        dbClient.CommitTransaction();

        var links = new List<(long, long)>();
        using (var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text, "SELECT fileversionID, versionID FROM filelink ORDER BY rowid", null))
        {
            while (await reader.ReadAsync())
            {
                links.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        var expected = fileVersionIds.Select(id => (id, 2L)).Prepend((8L, 1L));
        Assert.That(links, Is.EqualTo(expected));
    }

    [Test]
    public async Task AddFileLinksIsRolledBackWithItsTransaction()
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        dbClient.BeginTransaction();
        await context.BackupMutationRepository.AddFileLinksAsync(dbClient, [1, 2], 1);
        dbClient.RollbackTransaction();

        var count = await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT COUNT(*) FROM filelink", null);
        Assert.That(count, Is.EqualTo(0L));
    }
}
