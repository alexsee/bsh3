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
    private const string Extension = ".bshdb";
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

        var snapshot = new DatabaseSnapshot(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + Extension));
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

    /// <summary>
    /// Deletes snapshots that a crash left in the temporary folder. They contain the whole database.
    /// </summary>
    public static void DeleteForgotten()
    {
        try
        {
            foreach (var file in new DirectoryInfo(Path.GetTempPath()).EnumerateFiles("????????.???" + Extension))
            {
                // A recent one can belong to a running job of another process.
                if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                {
                    TryDelete(file.FullName);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Forgotten database snapshots could not be searched.");
        }
    }

    public void Dispose() => TryDelete(FilePath);

    /// <summary>
    /// Deletes a temporary database together with the files that SQLite keeps next to it.
    /// </summary>
    internal static void TryDelete(string databaseFile)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try
            {
                File.Delete(databaseFile + suffix);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not delete temporary database file {TemporaryFile}.", databaseFile + suffix);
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
