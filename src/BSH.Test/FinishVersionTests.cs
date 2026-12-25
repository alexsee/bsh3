// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class FinishVersionTests
{
    private EngineJobTestContext context;

    [SetUp]
    public async Task Setup()
    {
        context = await EngineJobTestContext.CreateAsync("finish-version");
    }

    [TearDown]
    public async Task TearDown()
    {
        await context.DisposeAsync();
    }

    [Test]
    public async Task FinishVersionOnlyTakesSharedFilesFromUnfinishedBackups()
    {
        // Backup 1 is finished. Backups 2, 3 and 4 are unfinished, and backup 3 gets finished.
        // Backup 2 copied files 12 and 13, backup 3 copied file 14.
        await context.DbFactory.ExecuteNonQueryAsync(
            "INSERT INTO versiontable (versionID, versionStatus) VALUES (1, 0), (2, 2), (3, 2), (4, 2);" +
            "INSERT INTO fileversiontable (fileversionID, filePackage, fileStatus, fileHash) VALUES " +
            "(10, 1, 1, ''), (11, 1, 1, ''), (12, 2, 2, 'hash'), (13, 2, 2, 'hash'), (14, 3, 2, 'hash');" +
            "INSERT INTO filelink (versionID, fileversionID) VALUES " +
            "(1, 10), (1, 11), (2, 10), (2, 11), (2, 12), (2, 13), (3, 10), (3, 12), (3, 14), (4, 10), (4, 11), (4, 12)");

        using (var dbClient = context.DbFactory.CreateDbClient())
        {
            await context.BackupMutationRepository.FinishVersionAsync(dbClient, 3);
        }

        var links = await ReadRowsAsync("SELECT versionID, fileversionID FROM filelink ORDER BY versionID, fileversionID");
        var files = await ReadRowsAsync("SELECT fileversionID, filePackage, fileStatus, fileHash FROM fileversiontable ORDER BY fileversionID");
        var versions = await ReadRowsAsync("SELECT versionID, versionStatus FROM versiontable ORDER BY versionID");

        Assert.Multiple(() =>
        {
            Assert.That(links, Is.EqualTo(new[] { "1|10", "1|11", "2|11", "2|13", "3|10", "3|12", "3|14", "4|11" }));
            Assert.That(files, Is.EqualTo(new[] { "10|1|1|", "11|1|1|", "12|3|1|", "13|2|2|hash", "14|3|1|" }));
            Assert.That(versions, Is.EqualTo(new[] { "1|0", "2|2", "3|0", "4|2" }));
        });
    }

    private async Task<List<string>> ReadRowsAsync(string sql)
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        using var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, sql, null);
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(string.Join("|", values));
        }

        return rows;
    }
}
