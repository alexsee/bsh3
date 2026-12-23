// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;

namespace BSH.Test.Helpers;

/// <summary>
/// Provides new, empty backup databases for tests. The engine creates the schema once per test run,
/// and every test gets its own copy. Creating the schema takes about 20 separate disk commits, which
/// is slow on CI runners.
/// </summary>
public static class TestDatabase
{
    private static readonly Lazy<Task<byte[]>> Template = new(CreateTemplateAsync);

    /// <summary>
    /// Creates a new database at the given path and returns a factory for it.
    /// </summary>
    public static async Task<DbClientFactory> CreateAsync(string databaseFile)
    {
        var template = await Template.Value;
        Directory.CreateDirectory(Path.GetDirectoryName(databaseFile));

        // CreateNew: a test that expects a new database must not reuse an existing one.
        await using (var stream = new FileStream(databaseFile, FileMode.CreateNew, FileAccess.Write))
        {
            await stream.WriteAsync(template);
        }

        var factory = new DbClientFactory();
        await factory.InitializeAsync(databaseFile);
        return factory;
    }

    private static async Task<byte[]> CreateTemplateAsync()
    {
        var directory = Directory.CreateTempSubdirectory("bsh-test-template-").FullName;
        try
        {
            var databaseFile = Path.Combine(directory, "template.db");
            var factory = new DbClientFactory();
            await factory.InitializeAsync(databaseFile);

            // Move everything from the write-ahead log into the file that is copied.
            await factory.ExecuteNonQueryAsync("PRAGMA wal_checkpoint(TRUNCATE);");
            DbClientFactory.ClosePool();
            return await File.ReadAllBytesAsync(databaseFile);
        }
        finally
        {
            TempDirectory.DeleteBestEffort(directory);
        }
    }
}
