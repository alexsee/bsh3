// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Serilog;

namespace Brightbits.BSH.Engine.Database;

public class DbMigrationService : IDbMigrationService
{
    private readonly IDbClientFactory dbClientFactory;
    private readonly IConfigurationManager configurationManager;

    public DbMigrationService(IDbClientFactory dbClientFactory, IConfigurationManager configurationManager)
    {
        this.dbClientFactory = dbClientFactory;
        this.configurationManager = configurationManager;
    }

    public async Task InitializeAsync()
    {
        var dbVersion = SchemaCompatibility.ParseSupportedVersion(configurationManager.DBVersion);
        if (dbVersion < SchemaCompatibility.SupportedSchemaVersion)
        {
            await CheckpointAsync();
            DatabaseFileBackup.CreateTimestampedCopy(dbClientFactory.DatabaseFile, DateTime.Now);
        }

        using var dbClient = dbClientFactory.CreateDbClient();

        if (string.IsNullOrEmpty(configurationManager.DBVersion))
        {
            configurationManager.DBVersion = "1";
        }

        if (configurationManager.DBVersion == "1")
        {
            await dbClient.ExecuteNonQueryAsync("ALTER TABLE versiontable ADD versionSources TEXT");
            await dbClient.ExecuteNonQueryAsync("CREATE TABLE folderjunctiontable (junction TEXT PRIMARY KEY, folder TEXT);");
            configurationManager.DBVersion = "2";
        }

        if (configurationManager.DBVersion == "2")
        {
            await dbClient.ExecuteNonQueryAsync("DROP INDEX IF EXISTS fileHash");
            await dbClient.ExecuteNonQueryAsync("DROP INDEX IF EXISTS filePath");
            await dbClient.ExecuteNonQueryAsync("DROP INDEX IF EXISTS fileName");

            await dbClient.ExecuteNonQueryAsync("CREATE UNIQUE INDEX fileTableIndex ON filetable (fileName, filePath)");
            await dbClient.ExecuteNonQueryAsync("CREATE INDEX fileverstionIndex ON fileversiontable (fileSize, fileDateModified)");
            configurationManager.DBVersion = "3";
        }

        if (configurationManager.DBVersion == "3")
        {
            await dbClient.ExecuteNonQueryAsync("CREATE TABLE foldertable (id INTEGER PRIMARY KEY, folder TEXT)");
            await dbClient.ExecuteNonQueryAsync("CREATE TABLE folderlink (folderid NUMERIC, versionid NUMERIC)");
            await dbClient.ExecuteNonQueryAsync("CREATE UNIQUE INDEX folderTableIndex ON foldertable (folder ASC)");
            configurationManager.DBVersion = "4";
        }

        if (configurationManager.DBVersion == "4")
        {
            // materialize the rows first so the reader is closed before updating
            var fileVersions = new List<(int FileVersionId, DateTime FileDateCreated, DateTime FileDateModified)>();
            using (var sqlRead = await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT fileversionid, filedatecreated, filedatemodified FROM fileversiontable", null))
            {
                while (await sqlRead.ReadAsync())
                {
                    fileVersions.Add((
                        sqlRead.GetInt32(sqlRead.GetOrdinal("fileversionid")),
                        sqlRead.GetDateTime(sqlRead.GetOrdinal("filedatecreated")),
                        sqlRead.GetDateTime(sqlRead.GetOrdinal("filedatemodified"))));
                }
            }

            using (var dbClient2 = dbClientFactory.CreateDbClient())
            {
                dbClient2.BeginTransaction();

                foreach (var fileVersion in fileVersions)
                {
                    var parameters = new (string, object)[] {
                        ("fileversionid", fileVersion.FileVersionId),
                        ("filedatecreated", fileVersion.FileDateCreated),
                        ("filedatemodified", fileVersion.FileDateModified)
                    };

                    await dbClient2.ExecuteNonQueryAsync(CommandType.Text, "UPDATE fileversiontable SET filedatecreated = @filedatecreated, filedatemodified = @filedatemodified WHERE fileversionid = @fileversionid", parameters);
                }

                dbClient2.CommitTransaction();
            }

            configurationManager.DBVersion = "5";
        }

        if (configurationManager.DBVersion == "5")
        {
            await dbClient.ExecuteNonQueryAsync("ALTER TABLE fileversiontable ADD longfilename TEXT");
            configurationManager.DBVersion = "6";
        }

        if (configurationManager.DBVersion == "6")
        {
            await dbClient.ExecuteNonQueryAsync("CREATE INDEX filePackageIndex ON fileversiontable (filePackage)");
            configurationManager.DBVersion = "7";
        }

        if (configurationManager.DBVersion == "7")
        {
            // set timezone
            await dbClient.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileDateModified = fileDateModified || 'Z', fileDateCreated = fileDateCreated || 'Z' WHERE fileDateModified NOT LIKE '%Z'");
            configurationManager.DBVersion = "8";
        }

        if (configurationManager.DBVersion == "8")
        {
            await dbClient.ExecuteNonQueryAsync("PRAGMA journal_mode=WAL;");
            configurationManager.DBVersion = "9";
        }

        if (configurationManager.DBVersion == "9")
        {
            await dbClient.ExecuteNonQueryAsync("CREATE INDEX IF NOT EXISTS fileIdIndex ON fileversiontable (fileID)");
            await dbClient.ExecuteNonQueryAsync("CREATE INDEX IF NOT EXISTS filelinkVersionIndex ON filelink (versionID)");
            await dbClient.ExecuteNonQueryAsync("CREATE INDEX IF NOT EXISTS filelinkFileVersionIndex ON filelink (fileversionID)");
            configurationManager.DBVersion = "10";
        }

        if (configurationManager.DBVersion == "10")
        {
            // Existing rows stay empty, because their start is unknown. The column can already exist if
            // the application stopped before it saved the new schema version.
            var columnExists = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM pragma_table_info('versiontable') WHERE name = 'versionValidSince'");
            if (Convert.ToInt32(columnExists) == 0)
            {
                await dbClient.ExecuteNonQueryAsync("ALTER TABLE versiontable ADD versionValidSince VARCHAR(255)");
            }

            configurationManager.DBVersion = "11";
        }

        if (configurationManager.DBVersion == "11")
        {
            // Every step can run again if the application stopped before it saved the new schema version.
            var columnExists = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM pragma_table_info('fileversiontable') WHERE name = 'fileFolder'");
            if (Convert.ToInt32(columnExists) == 0)
            {
                await dbClient.ExecuteNonQueryAsync("ALTER TABLE fileversiontable ADD fileFolder TEXT");
            }

            await dbClient.ExecuteNonQueryAsync(
                "UPDATE fileversiontable SET fileFolder = (SELECT versionDate FROM versiontable WHERE versionID = filePackage) WHERE fileFolder IS NULL");

            // Schema 11 kept the names of other folders in extra rows. Their negative status is the ID of
            // the backup that owns the files.
            await dbClient.ExecuteNonQueryAsync(
                "UPDATE fileversiontable SET filePackage = (SELECT -versionStatus FROM versiontable WHERE versionID = filePackage) " +
                "WHERE filePackage IN (SELECT versionID FROM versiontable WHERE versionStatus < 0)");

            // They stay as deleted backups, so their folders are still cleaned up.
            await dbClient.ExecuteNonQueryAsync("UPDATE versiontable SET versionStatus = 1 WHERE versionStatus < 0");
            configurationManager.DBVersion = "12";
        }

        if (configurationManager.DBVersion == "12")
        {
            // Releases that only know schema 12 cannot read the new file types and would write a fast password
            // hash again. Every step can run again if the application stopped before it saved the new version.
            var hasOldHash = configurationManager.Encrypt == 1 || !string.IsNullOrEmpty(configurationManager.EncryptPassMD5);
            if (configurationManager.Encrypt != 1)
            {
                configurationManager.EncryptPassMD5 = "";
            }

            hasOldHash |= await PasswordHashCleanup.ReplaceFileHashesAsync(dbClient, configurationManager.EncryptPassMD5);
            if (hasOldHash)
            {
                await PasswordHashCleanup.TryVacuumAsync(dbClient);
            }

            configurationManager.DBVersion = "13";
        }
    }

    private async Task CheckpointAsync()
    {
        try
        {
            using var dbClient = dbClientFactory.CreateDbClient();
            await dbClient.ExecuteNonQueryAsync("PRAGMA wal_checkpoint(TRUNCATE);");
        }
        catch (Exception ex)
        {
            // The file copy still runs, including any WAL sidecar.
            Log.Warning(ex, "DbMigrationService.CheckpointAsync ignored an exception.");
        }
    }
}
