// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Storage;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

/// <summary>
/// Moves the configuration to a new, empty backup medium. The new target and the empty history are
/// prepared in a copy of the database. The local database changes only after that copy is on the new medium.
/// </summary>
internal sealed class MediumSwitch
{
    private static readonly ILogger _logger = Log.ForContext<MediumSwitch>();

    private readonly IConfigurationManager configurationManager;
    private readonly IDbClientFactory dbClientFactory;
    private readonly IStorageFactory storageFactory;

    public MediumSwitch(IConfigurationManager configurationManager, IDbClientFactory dbClientFactory, IStorageFactory storageFactory)
    {
        this.configurationManager = configurationManager;
        this.dbClientFactory = dbClientFactory;
        this.storageFactory = storageFactory;
    }

    public async Task RunAsync(Action<IConfigurationManager> applyTarget)
    {
        using var snapshot = DatabaseSnapshot.Create(dbClientFactory.DatabaseFile);
        var newDatabase = new DbClientFactory();
        await newDatabase.InitializeAsync(snapshot.FilePath);

        var newConfiguration = new ConfigurationManager(newDatabase);
        await newConfiguration.InitializeAsync();

        var settingsBefore = ReadSettings(newDatabase);
        applyTarget(newConfiguration);
        var changedSettings = ReadSettings(newDatabase)
            .Where(setting => !settingsBefore.TryGetValue(setting.Key, out var value) || value != setting.Value)
            .ToList();
        await BackupDatabaseImport.ClearBackupHistoryAsync(newDatabase);

        using var storage = storageFactory.CreateStorageProvider(newConfiguration);
        storage.Open();
        storage.UploadDatabaseFile(snapshot.FilePath);

        try
        {
            await SaveLocallyAsync(changedSettings);
        }
        catch
        {
            // The medium was empty before. A leftover database would make a retry fail.
            TryDeleteUploadedDatabase(storage);
            throw;
        }

        await configurationManager.InitializeAsync();
    }

    private static Dictionary<string, string> ReadSettings(DbClientFactory database)
    {
        using var dbClient = database.CreateDbClient();
        using var settings = dbClient.ExecuteDataSet(CommandType.Text, "SELECT confProperty, confValue FROM configuration", null);
        return settings.Tables[0].Rows.Cast<DataRow>().ToDictionary(row => row[0].ToString(), row => row[1].ToString());
    }

    /// <summary>
    /// Saves the target and clears the history in one transaction, because an empty history
    /// must never be combined with the old medium.
    /// </summary>
    private async Task SaveLocallyAsync(IEnumerable<KeyValuePair<string, string>> changedSettings)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        dbClient.BeginTransaction();
        foreach (var (property, value) in changedSettings)
        {
            await dbClient.ExecuteNonQueryAsync(
                CommandType.Text,
                "INSERT OR REPLACE INTO configuration (confProperty, confValue) VALUES (@property, @value)",
                [("property", property), ("value", value)]);
        }

        await BackupDatabaseImport.ClearBackupHistoryAsync(dbClient);
        dbClient.CommitTransaction();
    }

    private static void TryDeleteUploadedDatabase(IStorageProvider storage)
    {
        try
        {
            storage.DeleteFileFromStorage(BackupDatabaseFile.Name);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not delete the uploaded database after the medium switch failed.");
        }
    }
}
