// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data.SQLite;
using System.IO;
using Serilog;

namespace Brightbits.BSH.Engine.Database;

/// <summary>
/// A temporary, self-contained copy of the live database. Recent changes can still be in the
/// <c>-wal</c> file while another connection is open, so copying the database file alone can miss them.
/// </summary>
internal sealed class DatabaseSnapshot : IDisposable
{
    private const int RetryMilliseconds = 100;

    private DatabaseSnapshot(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public static DatabaseSnapshot Create(string databaseFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFile);

        if (!File.Exists(databaseFile))
        {
            // Opening the connection would create an empty database.
            throw new FileNotFoundException("The database file does not exist.", databaseFile);
        }

        var snapshot = new DatabaseSnapshot(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".bshdb"));
        try
        {
            using var source = Open(databaseFile);
            using var target = Open(snapshot.FilePath);
            source.BackupDatabase(target, "main", "main", -1, null, RetryMilliseconds);
            return snapshot;
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try
            {
                File.Delete(FilePath + suffix);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not delete temporary database file {TemporaryFile}.", FilePath + suffix);
            }
        }
    }

    private static SQLiteConnection Open(string file)
    {
        var connection = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = file, Pooling = false }.ConnectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
