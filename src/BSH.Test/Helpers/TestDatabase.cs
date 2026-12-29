// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;

namespace BSH.Test.Helpers;

public static class TestDatabase
{
    private static readonly Lazy<Task<byte[]>> Template = new(CreateTemplateAsync);

    public static async Task<DbClientFactory> CreateAsync(string databaseFile)
    {
        var template = await Template.Value;
        Directory.CreateDirectory(Path.GetDirectoryName(databaseFile));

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
