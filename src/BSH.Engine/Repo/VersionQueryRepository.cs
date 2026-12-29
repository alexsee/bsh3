// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Utils;

namespace Brightbits.BSH.Engine.Repo;

public class VersionQueryRepository : IVersionQueryRepository
{
    // A damaged database can contain files without a backup, so their folder is unknown. They cannot be
    // restored, and an empty folder name would stand for the whole medium.
    private const string KnownFolder = "fileFolder <> '' ";

    public async Task<string> GetLastVersionDateAsync(DbClient dbClient)
    {
        var result = await dbClient.ExecuteScalarAsync("SELECT versionDate FROM versiontable WHERE versionStatus <> 2 ORDER BY versionID DESC LIMIT 1");
        return result?.ToString();
    }

    public async Task<IReadOnlyList<(long VersionId, string VersionDate)>> GetUnfinishedVersionsAsync(DbClient dbClient)
    {
        var result = new List<(long, string)>();
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT versionID, versionDate FROM versiontable WHERE versionStatus = 2 ORDER BY versionID DESC",
            null);
        while (await reader.ReadAsync())
        {
            result.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        await reader.CloseAsync();
        return result;
    }

    public Task<bool> HasFilesMissingInAsync(DbClient dbClient, long versionId, long? otherVersionId) => ExistsAsync(
        dbClient,
        "SELECT fileversionID FROM filelink WHERE versionID = @version " +
        "EXCEPT SELECT fileversionID FROM filelink WHERE versionID = @other",
        ("version", versionId), ("other", otherVersionId ?? -1));

    public Task<bool> IsFolderUsedByOtherVersionsAsync(DbClient dbClient, long versionId, string folder) => ExistsAsync(
        dbClient,
        "SELECT 1 FROM fileversiontable f WHERE f.fileFolder = @folder AND (f.filePackage <> @version " +
        "OR EXISTS (SELECT 1 FROM filelink l WHERE l.fileversionID = f.fileversionID AND l.versionID <> @version))",
        ("version", versionId), ("folder", folder));

    public Task<bool> IsVersionDateUsedAsync(DbClient dbClient, string versionDate) => ExistsAsync(
        dbClient,
        "SELECT 1 FROM versiontable WHERE versionDate = @versionDate " +
        "UNION ALL SELECT 1 FROM fileversiontable WHERE fileFolder = @versionDate",
        ("versionDate", versionDate));

    private static async Task<bool> ExistsAsync(DbClient dbClient, string query, params (string, object)[] parameters) =>
        Convert.ToInt32(await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT EXISTS (" + query + ")", parameters)) == 1;

    public async Task<bool> HaveSameContentAsync(DbClient dbClient, long versionId, long otherVersionId, IReadOnlyCollection<string> ignoredRoots)
    {
        var files = "SELECT fileversionID FROM filelink WHERE ";
        var folders = "SELECT folderid FROM folderlink WHERE ";
        if (ignoredRoots.Count > 0)
        {
            const string ignored = "EXISTS (SELECT 1 FROM json_each(@ignoredRoots) r WHERE ";
            files += "fileversionID NOT IN (SELECT f.fileversionID FROM fileversiontable f INNER JOIN filetable t ON t.fileID = f.fileID " +
                "WHERE " + ignored + DeleteContentFilter.MatchDirectoryPrefix("t.filePath", "r.value") + ")) AND ";
            folders += "folderid NOT IN (SELECT id FROM foldertable " +
                "WHERE " + ignored + DeleteContentFilter.MatchDirectoryPrefix("folder || " + PlatformPath.SqlSeparator, "r.value") + ")) AND ";
        }

        files += "versionID = ";
        folders += "versionID = ";

        var differs = await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "SELECT EXISTS (" + files + "@version EXCEPT " + files + "@other) " +
            "OR EXISTS (" + files + "@other EXCEPT " + files + "@version) " +
            "OR EXISTS (" + folders + "@version EXCEPT " + folders + "@other) " +
            "OR EXISTS (" + folders + "@other EXCEPT " + folders + "@version)",
            [
                ("version", versionId),
                ("other", otherVersionId),
                ("ignoredRoots", JsonSerializer.Serialize(ignoredRoots.Select(DeleteContentFilter.DirectoryPrefix)))
            ]);
        return Convert.ToInt32(differs) == 0;
    }

    public async Task<int> CountRestoreFilesByPathAsync(DbClient dbClient, int versionId, string filePath)
    {
        var parameters = new (string, object)[]
        {
            ("version", versionId),
            ("folderPrefix", DeleteContentFilter.DirectoryPrefix(filePath))
        };

        var result = await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "SELECT COUNT(*) FROM filetable, fileversiontable, filelink " +
            "WHERE filelink.fileversionID = fileversiontable.fileversionID " +
            "AND fileversiontable.fileID = filetable.fileID " +
            "AND filelink.versionID = @version " +
            "AND " + DeleteContentFilter.MatchDirectoryPrefix("filetable.filePath"),
            parameters);

        return Convert.ToInt32(result ?? 0);
    }

    public async Task<DbDataReader> GetRestoreSingleFileAsync(DbClient dbClient, int versionId, string fileName, string filePath)
    {
        var parameters = new (string, object)[]
        {
            ("version", versionId),
            ("fileName", fileName),
            ("filePath", filePath)
        };

        // CROSS JOIN makes SQLite start with the file instead of reading every file of the backup.
        // Without ORDER BY that start would return another version if the backup links the file more than once.
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT " +
            "fileversiontable.*, filetable.* " +
            "FROM filetable " +
            "CROSS JOIN fileversiontable ON fileversiontable.fileID = filetable.fileID " +
            "CROSS JOIN filelink ON filelink.fileversionID = fileversiontable.fileversionID " +
            "WHERE filelink.versionID = @version " +
            "AND " + KnownFolder +
            "AND filetable.fileName = @fileName " +
            "AND filetable.filePath = @filePath " +
            "ORDER BY filelink.rowid LIMIT 1",
            parameters);
    }

    public async Task<DbDataReader> GetRestoreFilesByPathAsync(DbClient dbClient, int versionId, string filePath)
    {
        var parameters = new (string, object)[]
        {
            ("version", versionId),
            ("folderPrefix", DeleteContentFilter.DirectoryPrefix(filePath))
        };

        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT filetable.*, fileversiontable.* " +
            "FROM filetable, fileversiontable, filelink " +
            "WHERE " + KnownFolder +
            "AND filelink.fileversionID = fileversiontable.fileversionID " +
            "AND fileversiontable.fileID = filetable.fileID " +
            "AND filelink.versionID = @version " +
            "AND " + DeleteContentFilter.MatchDirectoryPrefix("filetable.filePath"),
            parameters);
    }

    public async Task<DbDataReader> GetRestoreFoldersByPathAsync(DbClient dbClient, int versionId, string filePath)
    {
        var parameters = new (string, object)[]
        {
            ("version", versionId),
            ("folderPrefix", DeleteContentFilter.DirectoryPrefix(filePath))
        };

        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT folder FROM foldertable, folderlink " +
            "WHERE foldertable.id = folderlink.folderid " +
            "AND folderlink.versionid = @version " +
            "AND " + DeleteContentFilter.ForFolders,
            parameters);
    }

    public DataSet GetFilesToDeleteForVersion(DbClient dbClient, int versionId)
    {
        var parameters = new (string, object)[]
        {
            ("version", versionId)
        };

        return dbClient.ExecuteDataSet(
            CommandType.Text,
            "SELECT b.fileName, b.filePath, c.fileversionid, c.fileStatus, c.fileType, c.fileFolder, c.longfilename " +
            "FROM filelink a, filetable b, fileversiontable c " +
            "WHERE " + KnownFolder + "AND a.versionID = @version AND NOT EXISTS " +
            "   (SELECT 1 FROM filelink o WHERE o.fileversionID = a.fileversionID AND o.versionID <> @version) " +
            "AND a.fileversionid = c.fileversionid " +
            "AND c.fileid = b.fileid",
            parameters);
    }

    public async Task<DbDataReader> GetOrphanedFoldersAsync(DbClient dbClient, long? deletedVersionId, IReadOnlyCollection<string> folders)
    {
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            // A backup with a new date keeps its first date, which is the name of its folder.
            "SELECT COALESCE(versionValidSince, versionDate) AS folder FROM versiontable WHERE @version IS NULL OR versionID = @version " +
            "UNION SELECT value FROM json_each(@folders) " +
            "EXCEPT SELECT fileFolder FROM fileversiontable",
            [("version", deletedVersionId), ("folders", JsonSerializer.Serialize(folders))]);
    }

    public async Task<IReadOnlyList<int>> GetFileIdsForDeleteSingleAsync(DbClient dbClient, string fileFilter, string pathFilter)
    {
        var (predicate, parameters) = DeleteContentFilter.ForFiles(fileFilter, pathFilter);
        var sql = "SELECT ft.fileID FROM fileTable AS ft WHERE " + predicate;

        var result = new List<int>();
        using var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, sql, parameters);

        while (await reader.ReadAsync())
        {
            result.Add(reader.GetInt32(0));
        }

        await reader.CloseAsync();
        return result;
    }

    public async Task<DbDataReader> GetFileVersionsForDeleteSingleAsync(DbClient dbClient, int fileId)
    {
        var parameters = new (string, object)[]
        {
            ("fileId", fileId)
        };

        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT * FROM fileVersionTable AS fvt " +
            "INNER JOIN fileTable AS ft ON " +
            "  ft.fileID = fvt.fileID " +
            "WHERE " + KnownFolder + "AND fvt.fileID = @fileId",
            parameters);
    }

    public async Task<DbDataReader> GetFileVersionsExclusiveToVersionsForDeleteSingleAsync(
        DbClient dbClient,
        int fileId,
        IReadOnlyList<int> versionIds)
    {
        ArgumentNullException.ThrowIfNull(versionIds);
        if (versionIds.Count == 0)
        {
            throw new ArgumentException("At least one version ID is required.", nameof(versionIds));
        }

        var (inClause, inParameters) = SqlParameterBuilder.BuildInClause("v", versionIds);
        var parameters = SqlParameterBuilder.Combine([("fileId", fileId)], inParameters);

        // Physical payloads that are linked only within the target version set (no remaining outside links).
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT DISTINCT ft.fileName, ft.filePath, fvt.fileversionid, fvt.fileStatus, fvt.fileType, fvt.fileFolder, fvt.longfilename " +
            "FROM filelink AS fl " +
            "INNER JOIN fileversiontable AS fvt ON fl.fileversionID = fvt.fileversionID " +
            "INNER JOIN filetable AS ft ON fvt.fileID = ft.fileID " +
            "WHERE " + KnownFolder + "AND fvt.fileID = @fileId " +
            "AND fl.versionID IN (" + inClause + ") " +
            // A link without a backup (damaged database) also keeps the file.
            "AND NOT EXISTS (" +
            "  SELECT 1 FROM filelink o WHERE o.fileversionID = fvt.fileversionID " +
            "  AND (o.versionID IS NULL OR o.versionID NOT IN (" + inClause + "))" +
            ")",
            parameters);
    }

    public async Task<DbDataReader> GetEditableFilesAsync(DbClient dbClient)
    {
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT ft.fileName, ft.filePath, fvt.fileversionid, fvt.fileStatus, fvt.fileType, fvt.fileFolder, fvt.longfilename, fvt.fileSize " +
            "FROM fileversiontable AS fvt " +
            "INNER JOIN filetable AS ft ON ft.fileID = fvt.fileID " +
            "INNER JOIN versiontable AS vt ON vt.versionID = fvt.filePackage " +
            // Backups after the decryption do not reuse encrypted files of unfinished backups.
            "WHERE fvt.fileType IN (5, 6) AND vt.versionStatus <> 2 " +
            "ORDER BY fvt.fileversionid",
            null);
    }

    public async Task<DbDataReader> GetCompressedFilesOfEncryptedVersionsAsync(DbClient dbClient)
    {
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT ft.fileName, ft.filePath, fvt.fileFolder, fvt.longfilename " +
            "FROM fileversiontable AS fvt " +
            "INNER JOIN filetable AS ft ON ft.fileID = fvt.fileID " +
            "WHERE " + KnownFolder + "AND fvt.fileType IN (2, 4) " +
            "AND fvt.filePackage IN (SELECT filePackage FROM fileversiontable WHERE fileType IN (5, 6))",
            null);
    }

    public async Task<double> GetTotalBackupFileSizeAsync(DbClient dbClient)
    {
        var result = await dbClient.ExecuteScalarAsync("SELECT COALESCE(SUM(fileSize), 0) FROM fileversiontable");
        return Convert.ToDouble(result);
    }
}
