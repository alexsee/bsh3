// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Services.FileCollector;

namespace Brightbits.BSH.Engine.Database;

public static class BackupDatabaseImport
{
    public static void DownloadFromStorage(IStorageProvider storage, string destination)
    {
        var databaseFile = storage.FindDatabaseFile()
            ?? throw new FileNotFoundException("There is no backup database on the backup medium.");
        var stagingFile = Path.Combine(Path.GetDirectoryName(destination), Path.GetRandomFileName());
        try
        {
            if (!storage.CopyFileFromStorage(stagingFile, databaseFile))
            {
                throw new IOException("The backup database could not be downloaded.");
            }

            DbClientFactory.ClosePool();
            File.Delete(destination + "-wal");
            File.Delete(destination + "-shm");
            File.Move(stagingFile, destination, overwrite: true);
        }
        finally
        {
            File.Delete(stagingFile);
        }
    }

    /// <summary>
    /// Moves the sources of an imported backup to their folders on this computer. This updates the
    /// saved versions, the configured sources and the exclusions that contain a full path.
    /// </summary>
    public static async Task RemapSourcesAsync(
        IDbClientFactory dbClientFactory,
        IConfigurationManager configurationManager,
        IEnumerable<VersionDetails> versions,
        IReadOnlyCollection<(string OriginalPath, string NewPath)> remaps)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        await RemapVersionSourcesAsync(dbClientFactory, versions, remaps);

        configurationManager.ExcludeFolder = ExclusionPath.RemapRules(configurationManager.ExcludeFolder, remaps);
        configurationManager.ExcludeFile = ExclusionPath.RemapRules(configurationManager.ExcludeFile, remaps);
        configurationManager.SourceFolder = string.Join("|", remaps.Select(remap => remap.NewPath));
    }

    public static async Task RemapVersionSourcesAsync(
        IDbClientFactory dbClientFactory,
        IEnumerable<VersionDetails> versions,
        IEnumerable<(string OriginalPath, string NewPath)> remaps)
    {
        var mappings = remaps
            .Where(remap => !string.IsNullOrWhiteSpace(remap.OriginalPath))
            .Select(remap => (Prefix: remap.OriginalPath.TrimEnd('\\'), remap.NewPath, Changed: remap.OriginalPath != remap.NewPath))
            .OrderByDescending(remap => remap.Prefix.Length)
            .ToArray();
        if (!mappings.Any(remap => remap.Changed))
        {
            return;
        }

        using var dbClient = dbClientFactory.CreateDbClient();
        dbClient.BeginTransaction();
        foreach (var version in versions)
        {
            var originalSources = version.Sources ?? "";
            var remappedSources = string.Join("|", originalSources.Split('|')
                .Select(source => RemapSource(source, mappings)));
            if (remappedSources != originalSources)
            {
                await dbClient.ExecuteNonQueryAsync(
                    CommandType.Text,
                    "UPDATE versiontable SET versionSources = @sources WHERE versionID = @versionId",
                    [("sources", remappedSources), ("versionId", version.Id)]);
            }
        }

        dbClient.CommitTransaction();
    }

    public static Task ConvertFileTypesForLocalImportAsync(IDbClientFactory dbClientFactory)
    {
        return RemapFileTypesAsync(
            dbClientFactory,
            [
                (FileTypeKind.StoredCopy, FileTypeKind.RegularCopy),
                (FileTypeKind.StoredCompressed, FileTypeKind.Compressed),
                (FileTypeKind.StoredEncrypted, FileTypeKind.Encrypted),
                (FileTypeKind.StoredAuthenticated, FileTypeKind.Authenticated)
            ]);
    }

    public static Task ConvertFileTypesForFtpImportAsync(IDbClientFactory dbClientFactory)
    {
        return RemapFileTypesAsync(
            dbClientFactory,
            [
                (FileTypeKind.RegularCopy, FileTypeKind.StoredCopy),
                (FileTypeKind.Compressed, FileTypeKind.StoredCompressed),
                (FileTypeKind.Encrypted, FileTypeKind.StoredEncrypted),
                (FileTypeKind.Authenticated, FileTypeKind.StoredAuthenticated)
            ]);
    }

    public static async Task ClearBackupHistoryAsync(IDbClientFactory dbClientFactory)
    {
        ArgumentNullException.ThrowIfNull(dbClientFactory);

        using var dbClient = dbClientFactory.CreateDbClient();
        dbClient.BeginTransaction();
        await ClearBackupHistoryAsync(dbClient);
        dbClient.CommitTransaction();
    }

    /// <summary>
    /// Clears the history inside the caller's transaction.
    /// </summary>
    internal static async Task ClearBackupHistoryAsync(DbClient dbClient)
    {
        await dbClient.ExecuteNonQueryAsync("DELETE FROM versiontable");
        await dbClient.ExecuteNonQueryAsync("DELETE FROM filelink");
        await dbClient.ExecuteNonQueryAsync("DELETE FROM fileversiontable");
        await dbClient.ExecuteNonQueryAsync("DELETE FROM filetable");
        await dbClient.ExecuteNonQueryAsync("DELETE FROM folderlink");
        await dbClient.ExecuteNonQueryAsync("DELETE FROM foldertable");
    }

    private static async Task RemapFileTypesAsync(
        IDbClientFactory dbClientFactory,
        (FileTypeKind From, FileTypeKind To)[] mappings)
    {
        ArgumentNullException.ThrowIfNull(dbClientFactory);

        using var dbClient = dbClientFactory.CreateDbClient();
        dbClient.BeginTransaction();
        foreach (var (from, to) in mappings)
        {
            await dbClient.ExecuteNonQueryAsync(
                CommandType.Text,
                "UPDATE fileversiontable SET fileType = @to WHERE fileType = @from",
                [("to", (int)to), ("from", (int)from)]);
        }

        dbClient.CommitTransaction();
    }

    private static string RemapSource(string source, (string Prefix, string NewPath, bool Changed)[] mappings)
    {
        var path = source.TrimEnd('\\');
        foreach (var (prefix, newPath, changed) in mappings)
        {
            if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return changed ? newPath : source;
            }

            if (path.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return changed ? newPath.TrimEnd('\\') + source[prefix.Length..] : source;
            }
        }

        return source;
    }
}
