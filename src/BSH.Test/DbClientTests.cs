// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using NUnit.Framework;

namespace BSH.Test;

public class DbClientTests
{
    private string databaseFile;

    [SetUp]
    public void SetUp()
    {
        databaseFile = Path.Combine(Path.GetTempPath(), $"bsh-db-client-{Guid.NewGuid():N}.db");
    }

    [TearDown]
    public void TearDown()
    {
        SQLiteConnection.ClearAllPools();
        File.Delete(databaseFile);
    }

    [Test]
    public async Task ExecuteNonQueryAppliesParametersOnEachCall()
    {
        using var dbClient = CreateDbClient();
        await dbClient.ExecuteNonQueryAsync("CREATE TABLE entries (value TEXT)");

        const string insert = "INSERT INTO entries (value) VALUES (@value)";
        await dbClient.ExecuteNonQueryAsync(CommandType.Text, insert, new (string, object)[] { ("value", "first") });
        await dbClient.ExecuteNonQueryAsync(CommandType.Text, insert, new (string, object)[] { ("value", "second") });

        using var values = dbClient.ExecuteDataSet(CommandType.Text, "SELECT value FROM entries ORDER BY rowid", null);

        Assert.That(values.Tables[0].Rows[0]["value"], Is.EqualTo("first"));
        Assert.That(values.Tables[0].Rows[1]["value"], Is.EqualTo("second"));
    }

    [Test]
    public async Task ExecuteNonQueryAfterRollbackCommitsNewWork()
    {
        using var dbClient = CreateDbClient();
        await dbClient.ExecuteNonQueryAsync("CREATE TABLE entries (value TEXT)");

        const string insert = "INSERT INTO entries (value) VALUES (@value)";
        dbClient.BeginTransaction();
        await dbClient.ExecuteNonQueryAsync(CommandType.Text, insert, new (string, object)[] { ("value", "rolled back") });
        dbClient.RollbackTransaction();

        await dbClient.ExecuteNonQueryAsync(CommandType.Text, insert, new (string, object)[] { ("value", "committed") });

        Assert.That(await dbClient.ExecuteScalarAsync("SELECT value FROM entries"), Is.EqualTo("committed"));
    }

    [Test]
    public async Task ExecuteDataReaderCanRepeatSameSql()
    {
        using var dbClient = CreateDbClient();
        await dbClient.ExecuteNonQueryAsync("CREATE TABLE entries (value TEXT)");
        await dbClient.ExecuteNonQueryAsync(CommandType.Text, "INSERT INTO entries (value) VALUES (@value)", new (string, object)[] { ("value", "first") });

        const string select = "SELECT value FROM entries";
        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, select, null))
        {
            Assert.That(await reader.ReadAsync(), Is.True);
            Assert.That(reader.GetString(0), Is.EqualTo("first"));
        }

        using var secondReader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, select, null);
        Assert.That(await secondReader.ReadAsync(), Is.True);
        Assert.That(secondReader.GetString(0), Is.EqualTo("first"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OpenReadersKeepWorkingNextToOtherCommands(bool useAsync)
    {
        using var dbClient = CreateDbClient();
        await CreateNumbersAsync(dbClient);

        using var first = await OpenNumbersReaderAsync(dbClient, 1, useAsync);
        Assert.That(first.Read(), Is.True);
        using (var second = await OpenNumbersReaderAsync(dbClient, 3, useAsync))
        {
            Assert.That(second.Read(), Is.True);
            Assert.That(second.GetInt32(0), Is.EqualTo(3));
            Assert.That(second.Read(), Is.False);
        }

        // A command that is no longer referenced must not take the statement of the open reader with it.
        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.That(first.GetInt32(0), Is.EqualTo(1));
        Assert.That(first.Read(), Is.True);
        Assert.That(first.GetInt32(0), Is.EqualTo(2));
        Assert.That(first.Read(), Is.True);
        Assert.That(first.GetInt32(0), Is.EqualTo(3));
        Assert.That(first.Read(), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReaderCanBeDisposedAfterClient(bool useAsync)
    {
        var dbClient = CreateDbClient();
        await CreateNumbersAsync(dbClient);
        var reader = await OpenNumbersReaderAsync(dbClient, 1, useAsync);
        Assert.That(reader.Read(), Is.True);

        dbClient.Dispose();

        Assert.DoesNotThrow(() => reader.Dispose());
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RollbackWithOpenReaderUndoesChanges(bool useAsync)
    {
        using var dbClient = CreateDbClient();
        await CreateNumbersAsync(dbClient);

        dbClient.BeginTransaction();
        await dbClient.ExecuteNonQueryAsync("DELETE FROM numbers WHERE value = 3");
        using (var reader = await OpenNumbersReaderAsync(dbClient, 1, useAsync))
        {
            Assert.That(reader.Read(), Is.True);
            dbClient.RollbackTransaction();
        }

        Assert.That(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM numbers"), Is.EqualTo(3));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ClosedReadersFreeTheirStatements(bool useAsync)
    {
        using var dbClient = CreateDbClient();
        dbClient.KeepConnectionOpen();
        await CreateNumbersAsync(dbClient);

        // SQLite counts its memory for the whole process, so any open connection can report it.
        using var connection = new SQLiteConnection("Data Source=:memory:");
        connection.Open();

        await ReadNumbersAsync(dbClient, 100, useAsync);
        var before = connection.MemoryUsed;
        await ReadNumbersAsync(dbClient, 2000, useAsync);

        // A prepared statement needs more than 1 KB, so 2000 of them would exceed this limit.
        Assert.That(connection.MemoryUsed - before, Is.LessThan(500_000));
    }

    [Test]
    public async Task DisposeRollsBackUncommittedTransaction()
    {
        using (var dbClient = CreateDbClient())
        {
            await dbClient.ExecuteNonQueryAsync("CREATE TABLE entries (value TEXT)");

            dbClient.BeginTransaction();
            await dbClient.ExecuteNonQueryAsync(CommandType.Text, "INSERT INTO entries (value) VALUES (@value)", new (string, object)[] { ("value", "uncommitted") });
        }

        using var verifyClient = CreateDbClient();
        Assert.That(await verifyClient.ExecuteScalarAsync("SELECT COUNT(*) FROM entries"), Is.EqualTo(0));
    }

    [Test]
    public async Task DisposeSurvivesFailingRollback()
    {
        using var dbClient = CreateDbClient();
        await dbClient.ExecuteNonQueryAsync("CREATE TABLE entries (value TEXT)");
        dbClient.BeginTransaction();

        // break the underlying connection so the best-effort rollback in Dispose fails
        var connection = (SQLiteConnection)typeof(DbClient)
            .GetField("_connection", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(dbClient);
        connection.Close();

        Assert.DoesNotThrow(() => dbClient.Dispose());
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExecuteDataReaderPropagatesSqlErrorsAndAllowsSubsequentReads(bool useAsync)
    {
        using var dbClient = CreateDbClient();

        if (useAsync)
        {
            Assert.ThrowsAsync<SQLiteException>(async () => await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT * FROM missing_table", null));
        }
        else
        {
            Assert.Throws<SQLiteException>(() => dbClient.ExecuteDataReader(CommandType.Text, "SELECT * FROM missing_table", null));
        }

        using var reader = useAsync
            ? await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT 42", null)
            : dbClient.ExecuteDataReader(CommandType.Text, "SELECT 42", null);
        Assert.That(reader.Read(), Is.True);
        Assert.That(reader.GetInt32(0), Is.EqualTo(42));
    }

    private static async Task CreateNumbersAsync(DbClient dbClient)
    {
        await dbClient.ExecuteNonQueryAsync("CREATE TABLE numbers (value INTEGER)");
        await dbClient.ExecuteNonQueryAsync("INSERT INTO numbers (value) VALUES (1), (2), (3)");
    }

    private static async Task<IDataReader> OpenNumbersReaderAsync(DbClient dbClient, int minimum, bool useAsync)
    {
        const string select = "SELECT value FROM numbers WHERE value >= @minimum ORDER BY value";
        var parameters = new (string, object)[] { ("minimum", minimum) };

        return useAsync
            ? await dbClient.ExecuteDataReaderAsync(CommandType.Text, select, parameters)
            : dbClient.ExecuteDataReader(CommandType.Text, select, parameters);
    }

    private static async Task ReadNumbersAsync(DbClient dbClient, int count, bool useAsync)
    {
        for (var i = 0; i < count; i++)
        {
            using var reader = await OpenNumbersReaderAsync(dbClient, 1, useAsync);
            Assert.That(reader.Read(), Is.True);
        }
    }

    private DbClient CreateDbClient()
    {
        return new DbClient($"Data Source={databaseFile};Mode=ReadWriteCreate;Pooling=False;");
    }
}
