// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;

namespace Brightbits.BSH.Engine.Repo;

public class VersionQueryRepository : IVersionQueryRepository
{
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

    public Task<bool> IsDirectoryUsedByOtherVersionsAsync(DbClient dbClient, long versionId) => ExistsAsync(
        dbClient,
        "SELECT 1 FROM fileversiontable f " +
        "INNER JOIN filelink l ON l.fileversionID = f.fileversionID " +
        "WHERE f.filePackage = @version AND l.versionID <> @version " +
        "UNION ALL SELECT 1 FROM versiontable a INNER JOIN versiontable b ON b.versionDate = a.versionDate " +
        "WHERE a.versionID = @version AND b.versionID <> @version",
        ("version", versionId));

    public Task<bool> IsVersionDateUsedAsync(DbClient dbClient, string versionDate) => ExistsAsync(
        dbClient, "SELECT 1 FROM versiontable WHERE versionDate = @versionDate", ("versionDate", versionDate));

    private static async Task<bool> ExistsAsync(DbClient dbClient, string query, params (string, object)[] parameters) =>
        Convert.ToInt32(await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT EXISTS (" + query + ")", parameters)) == 1;

    public async Task<bool> HaveSameContentAsync(DbClient dbClient, long versionId, long otherVersionId)
    {
        const string files = "SELECT fileversionID FROM filelink WHERE versionID = ";
        const string folders = "SELECT folderid FROM folderlink WHERE versionid = ";

        var differs = await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "SELECT EXISTS (" + files + "@version EXCEPT " + files + "@other) " +
            "OR EXISTS (" + files + "@other EXCEPT " + files + "@version) " +
            "OR EXISTS (" + folders + "@version EXCEPT " + folders + "@other) " +
            "OR EXISTS (" + folders + "@other EXCEPT " + folders + "@version)",
            [("version", versionId), ("other", otherVersionId)]);
        return Convert.ToInt32(differs) == 0;
    }

    public async Task<bool> HasOwnFilesAsync(DbClient dbClient, long versionId)
    {
        var result = await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            // Leftovers of failed deletions are in the same directory.
            "SELECT EXISTS (SELECT 1 FROM fileversiontable WHERE filePackage IN (@version, -@version))",
            [("version", versionId)]);
        return Convert.ToInt32(result) == 1;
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

        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT " +
            "fileversiontable.*, filetable.*, versiontable.versionDate " +
            "FROM filetable, fileversiontable, versiontable, filelink " +
            "WHERE filelink.fileversionID = fileversiontable.fileversionID " +
            "AND filelink.versionID = @version " +
            "AND fileversiontable.filePackage = versiontable.versionID " +
            "AND filetable.fileName = @fileName " +
            "AND filetable.filePath = @filePath " +
            "AND fileversiontable.fileID = filetable.fileID LIMIT 1",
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
            "SELECT filetable.*, versiontable.versionDate, fileversiontable.* " +
            "FROM filetable, versiontable, fileversiontable, filelink " +
            "WHERE filelink.fileversionID = fileversiontable.fileversionID " +
            "AND fileversiontable.fileID = filetable.fileID " +
            "AND filePackage = versiontable.versionID " +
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
            "SELECT b.fileName, b.filePath, c.fileversionid, c.fileStatus, c.fileType, c.filePackage, d.versionDate, c.longfilename " +
            "FROM filelink a, filetable b, fileversiontable c, versiontable d " +
            "WHERE a.versionID = @version AND NOT EXISTS " +
            "   (SELECT 1 FROM filelink o WHERE o.fileversionID = a.fileversionID AND o.versionID <> @version) " +
            "AND a.fileversionid = c.fileversionid " +
            "AND c.fileid = b.fileid " +
            "AND d.versionid = c.filepackage",
            parameters);
    }

    public Task<bool> HasLeftoverFilesAsync(DbClient dbClient) => ExistsAsync(
        dbClient, "SELECT 1 FROM fileversiontable AS c WHERE " + LeftoverFilter.Is("c"));

    public DataSet GetLeftoverFiles(DbClient dbClient)
    {
        var leftoverDates =
            "SELECT versionDate FROM versiontable WHERE versionID IN " +
            "(SELECT -filePackage FROM fileversiontable WHERE " + LeftoverFilter.Is("fileversiontable") + ")";

        return dbClient.ExecuteDataSet(
            CommandType.Text,
            "SELECT b.fileName, b.filePath, c.fileversionid, c.fileType, d.versionDate, c.longfilename, " +
            // Decrypting "x.enc" can reuse the path of the leftover "x", which is stored as "x.enc". Backups
            // of older releases can also share a date and therefore a directory. Long names are unique.
            "(COALESCE(c.longfilename, '') = '' AND " + StoredPath("b", "c", "d") + " COLLATE NOCASE IN " +
            "   (SELECT " + StoredPath("ob", "oc", "od") + " FROM versiontable od " +
            "   INNER JOIN fileversiontable oc ON oc.filePackage = od.versionID " +
            "   INNER JOIN filetable ob ON ob.fileID = oc.fileID " +
            "   WHERE od.versionDate IN (" + leftoverDates + ") AND COALESCE(oc.longfilename, '') = '')) AS pathInUse " +
            "FROM fileversiontable c " +
            "INNER JOIN filetable b ON b.fileID = c.fileID " +
            "INNER JOIN versiontable d ON d.versionID = -c.filePackage " +
            "WHERE " + LeftoverFilter.Is("c"),
            null);
    }

    private static string StoredPath(string file, string fileVersion, string version) =>
        $"({version}.versionDate || {file}.filePath || {file}.fileName || " +
        $"CASE WHEN {fileVersion}.fileType IN (2, 4) THEN '.zip' WHEN {fileVersion}.fileType IN (5, 6) THEN '.enc' ELSE '' END)";

    public async Task<DbDataReader> GetOrphanedVersionDatesAsync(DbClient dbClient)
    {
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            // Another backup with files can have the same date and therefore the same directory.
            "SELECT versiondate FROM versiontable WHERE versionid NOT IN (SELECT filepackage FROM fileversiontable) " +
            "AND NOT EXISTS (SELECT 1 FROM versiontable o INNER JOIN fileversiontable f ON f.filePackage = o.versionID " +
            "WHERE o.versionDate = versiontable.versionDate)",
            null);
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
            "INNER JOIN versionTable AS vt ON " +
            "  fvt.filePackage = vt.versionID " +
            "WHERE fvt.fileID = @fileId",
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
            "SELECT DISTINCT ft.fileName, ft.filePath, fvt.fileversionid, fvt.fileStatus, fvt.fileType, vt.versionDate, fvt.longfilename " +
            "FROM filelink AS fl " +
            "INNER JOIN fileversiontable AS fvt ON fl.fileversionID = fvt.fileversionID " +
            "INNER JOIN filetable AS ft ON fvt.fileID = ft.fileID " +
            "INNER JOIN versiontable AS vt ON fvt.filePackage = vt.versionID " +
            "WHERE fvt.fileID = @fileId " +
            "AND fl.versionID IN (" + inClause + ") " +
            "AND fvt.fileversionid NOT IN (" +
            "  SELECT fileversionid FROM filelink WHERE versionID NOT IN (" + inClause + ")" +
            ")",
            parameters);
    }

    public async Task<DbDataReader> GetEditableFilesAsync(DbClient dbClient)
    {
        return await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT ft.fileName, ft.filePath, fvt.fileversionid, fvt.fileType, vt.versionDate, fvt.longfilename, fvt.fileSize " +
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
            "SELECT ft.fileName, ft.filePath, vt.versionDate, fvt.longfilename " +
            "FROM fileversiontable AS fvt " +
            "INNER JOIN filetable AS ft ON ft.fileID = fvt.fileID " +
            "INNER JOIN versiontable AS vt ON vt.versionID = fvt.filePackage " +
            "WHERE fvt.fileType IN (2, 4) " +
            "AND fvt.filePackage IN (SELECT filePackage FROM fileversiontable WHERE fileType IN (5, 6))",
            null);
    }

    public async Task<double> GetTotalBackupFileSizeAsync(DbClient dbClient)
    {
        var result = await dbClient.ExecuteScalarAsync("SELECT COALESCE(SUM(fileSize), 0) FROM fileversiontable");
        return Convert.ToDouble(result);
    }
}
