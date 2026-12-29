// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;

namespace Brightbits.BSH.Cli;

/// <summary>
/// The engine services for one data folder.
/// </summary>
public sealed class BackupSession
{
    private const string DatabaseFileName = "backupservicehome.bshdb";

    public required IConfigurationManager Configuration { get; init; }

    public required IQueryManager Queries { get; init; }

    public required IBackupService Backups { get; init; }

    // The engine never backs up this folder.
    public static string DefaultDataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Alexosoft",
        "Backup Service Home 3");

    public static bool Exists(string dataFolder) => File.Exists(Path.Combine(dataFolder, DatabaseFileName));

    public static async Task<BackupSession> OpenAsync(string dataFolder)
    {
        var database = new DbClientFactory();
        await database.InitializeAsync(Path.Combine(dataFolder, DatabaseFileName));

        var configuration = new ConfigurationManager(database);
        await configuration.InitializeAsync();
        await new DbMigrationService(database, configuration).InitializeAsync();

        var storageFactory = new StorageFactory(configuration);
        var queries = new QueryManager(database, configuration, storageFactory);
        return new BackupSession
        {
            Configuration = configuration,
            Queries = queries,
            Backups = new BackupService(
                configuration,
                queries,
                database,
                storageFactory,
                new NoSnapshotClient(),
                new FileCollectorServiceFactory(),
                new VersionQueryRepository(),
                new BackupMutationRepository(database)),
        };
    }

    /// <summary>
    /// Keeps a second process, for example a scheduled backup, from using the same backups.
    /// </summary>
    public static IDisposable Lock(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        try
        {
            return new FileStream(Path.Combine(dataFolder, "bsh.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex) when (ex is not (DirectoryNotFoundException or PathTooLongException))
        {
            throw new CliException("Another backup or restore is running.");
        }
    }
}
