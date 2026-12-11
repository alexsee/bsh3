// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Storage;
using Serilog;

namespace Brightbits.BSH.Engine;

public class QueryManager : IQueryManager
{
    private static readonly ILogger Logger = Log.ForContext<QueryManager>();
    private const string VersionNavigationFailureMessage = "Version navigation query failed.";
    private const string VersionsDescendingQuery = "SELECT v.*, (SELECT SUM(fileSize) FROM fileversiontable WHERE filepackage = v.versionid) AS versionSize FROM versiontable AS v WHERE v.versionStatus = 0 ORDER BY v.versionID DESC";
    private const string VersionsAscendingQuery = "SELECT v.*, (SELECT SUM(fileSize) FROM fileversiontable WHERE filepackage = v.versionid) AS versionSize FROM versiontable AS v WHERE v.versionStatus = 0 ORDER BY v.versionID ASC";

    private readonly IDbClientFactory dbClientFactory;

    private readonly IConfigurationManager configurationManager;

    private readonly IStorageFactory storageFactory;

    public QueryManager(IDbClientFactory dbClientFactory,
        IConfigurationManager configurationManager,
        IStorageFactory storageFactory)
    {
        this.dbClientFactory = dbClientFactory;
        this.configurationManager = configurationManager;
        this.storageFactory = storageFactory;
    }

    public Task<VersionChangeStatistics> GetVersionChangeStatisticsAsync(string versionId) => Task.Run(async () =>
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        using var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, """
            WITH current_files AS (
                SELECT DISTINCT f.fileID, f.fileSize, f.fileDateModified
                FROM filelink l JOIN fileversiontable f ON f.fileversionID = l.fileversionID
                WHERE l.versionID = @version
            ), previous_files AS (
                SELECT DISTINCT f.fileID, f.fileSize, f.fileDateModified
                FROM filelink l JOIN fileversiontable f ON f.fileversionID = l.fileversionID
                WHERE l.versionID = (
                    SELECT MAX(versionID) FROM versiontable
                    WHERE versionID < @version AND versionStatus = 0
                )
            )
            SELECT
                (SELECT COUNT(*) FROM current_files c
                 WHERE NOT EXISTS (SELECT 1 FROM previous_files p WHERE p.fileID = c.fileID)),
                (SELECT COUNT(*) FROM current_files c JOIN previous_files p ON p.fileID = c.fileID
                 WHERE c.fileSize IS NOT p.fileSize OR c.fileDateModified IS NOT p.fileDateModified),
                (SELECT COUNT(*) FROM previous_files p
                 WHERE NOT EXISTS (SELECT 1 FROM current_files c WHERE c.fileID = p.fileID))
            """, [("version", versionId)]);

        await reader.ReadAsync();
        return new VersionChangeStatistics(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    });

    /// <summary>
    /// Returns a the last version of the backup.
    /// </summary>
    /// <returns></returns>
    public async Task<VersionDetails> GetLastBackupAsync()
    {
        VersionDetails result = null;

        // obtain lastest backup
        using (var dbClient = dbClientFactory.CreateDbClient())
        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT * FROM versiontable WHERE versionStatus = 0 ORDER BY versionID DESC LIMIT 1", null))
        {
            if (await reader.ReadAsync())
            {
                result = VersionDetails.FromReader(reader);
            }

            await reader.CloseAsync();
        }

        return result;
    }

    /// <summary>
    /// Returns a the last version of the full backup.
    /// </summary>
    /// <returns></returns>
    public async Task<VersionDetails> GetLastFullBackupAsync()
    {
        VersionDetails result = null;

        // obtain last full backup
        using (var dbClient = dbClientFactory.CreateDbClient())
        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT * FROM versiontable WHERE versionStatus = 0 AND versionType = 2 ORDER BY versionID DESC LIMIT 1", null))
        {
            if (await reader.ReadAsync())
            {
                result = VersionDetails.FromReader(reader);
            }

            await reader.CloseAsync();
        }

        return result;
    }

    /// <summary>
    /// Returns all versions, ordered by date ascending (except if specified otherwise).
    /// </summary>
    /// <param name="desc"></param>
    /// <returns></returns>
    public List<VersionDetails> GetVersions(bool desc = true)
    {
        var result = new List<VersionDetails>();

        // obtain all backups
        using (var dbClient = dbClientFactory.CreateDbClient())
        using (var reader = dbClient.ExecuteDataReader(
            CommandType.Text,
            desc ? VersionsDescendingQuery : VersionsAscendingQuery
            , null))
        {
            while (reader.Read())
            {
                result.Add(VersionDetails.FromReaderDetailed(reader));
            }

            reader.Close();
        }

        return result;
    }

    /// <summary>
    /// Returns the number of active backups.
    /// </summary>
    /// <returns></returns>
    public async Task<int> GetNumberOfVersionsAsync()
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var result = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable WHERE versionStatus = 0");

        return Convert.ToInt32(result ?? 0);
    }

    /// <summary>
    /// Returns a the oldest version of the full backup.
    /// </summary>
    /// <returns></returns>
    public async Task<VersionDetails> GetOldestBackupAsync()
    {
        VersionDetails result = null;

        // obtain oldest backup
        using (var dbClient = dbClientFactory.CreateDbClient())
        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT * FROM versiontable WHERE versionStatus = 0 ORDER BY versionID ASC LIMIT 1", null))
        {
            if (await reader.ReadAsync())
            {
                result = VersionDetails.FromReader(reader);
            }

            await reader.CloseAsync();
        }

        return result;
    }

    /// <summary>
    /// Returns the version details for a given version id.
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public async Task<VersionDetails> GetVersionByIdAsync(string id)
    {
        VersionDetails result = null;

        // obtain lastest backup
        var parameters = new (string, object)[]
        {
            ("id", id)
        };

        using (var dbClient = dbClientFactory.CreateDbClient())
        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT * FROM versiontable WHERE versionID = @id", parameters))
        {
            if (await reader.ReadAsync())
            {
                result = VersionDetails.FromReader(reader);
            }

            await reader.CloseAsync();
        }

        return result;
    }

    /// <summary>
    /// Returns all folders in an backup.
    /// </summary>
    /// <param name="version"></param>
    /// <returns></returns>
    public async Task<List<string>> GetFolderListAsync(string version, string path)
    {
        var result = new List<string>();

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            // get folders from stored files
            var parameters = new (string, object)[]
            {
                ("path", path),
                ("version", version)
            };

            using (var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "SELECT DISTINCT filePath " +
                "FROM filelink " +
                "INNER JOIN fileversiontable ON " +
                "filelink.fileversionID = fileversiontable.fileversionID " +
                "INNER JOIN filetable ON " +
                "fileversiontable.fileID = filetable.fileID " +
                "AND filetable.filePath LIKE @path " +
                "WHERE filelink.versionID = @version",
                parameters))
            {
                while (await reader.ReadAsync())
                {
                    var folder = GetPathWithoutSlashes(reader.GetString("filePath"));
                    result.Add(folder);
                }
                await reader.CloseAsync();
            }

            // get empty folders
            using (var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "Select DISTINCT folder FROM foldertable, folderlink " +
                "WHERE folderlink.versionID = @version " +
                "AND folderlink.folderid = foldertable.id " +
                "AND foldertable.folder LIKE @path",
                parameters))
            {
                while (await reader.ReadAsync())
                {
                    var folder = GetPathWithoutSlashes(reader.GetString("folder"));
                    result.Add(folder);
                }
                await reader.CloseAsync();
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the previous version where the corresponding search string matches.
    /// </summary>
    /// <param name="startVersion"></param>
    /// <param name="searchString"></param>
    /// <returns></returns>
    public async Task<string> GetBackVersionWhereFileAsync(string startVersion, string searchString)
    {
        try
        {
            using var dbClient = dbClientFactory.CreateDbClient();
            var parameters = new (string, object)[]
            {
                ("startVersion", int.Parse(startVersion)),
                ("searchString", "%" + searchString + "%")
            };

            var result = await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT a.versionID FROM versiontable a " +
                "WHERE a.versionID < @startVersion " +
                "AND a.versionStatus = 0 " +
                "AND EXISTS (Select 1 FROM fileversiontable, filelink, filetable " +
                "WHERE fileversiontable.fileversionid = filelink.fileversionid " +
                "AND filelink.versionID = a.versionID " +
                "AND filetable.fileID = fileversiontable.fileID " +
                "AND (filetable.filePath LIKE @searchString OR filetable.fileName LIKE @searchString)) " +
                "ORDER BY versionID DESC LIMIT 1", parameters);

            if (result != null)
            {
                return result.ToString();
            }

            return null;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, VersionNavigationFailureMessage);
            return null;
        }
    }

    /// <summary>
    /// Returns the previous version where the corresponding path.
    /// </summary>
    /// <param name="startVersion"></param>
    /// <param name="searchString"></param>
    /// <returns></returns>
    public async Task<string> GetBackVersionWhereFilesInFolderAsync(string startVersion, string path)
    {
        try
        {
            path = GetPathWithSlashes(path);

            using var dbClient = dbClientFactory.CreateDbClient();
            var parameters = new (string, object)[]
            {
                ("startVersion", int.Parse(startVersion)),
                ("path", path)
            };

            var result = await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT a.versionID FROM versiontable a " +
                "WHERE a.versionID < @startVersion " +
                "AND a.versionStatus = 0 " +
                "AND EXISTS (SELECT 1 FROM fileversiontable, filelink, filetable " +
                "WHERE fileversiontable.fileversionID = filelink.fileversionID " +
                "AND filelink.versionID = a.versionID " +
                "AND filetable.fileID = fileversiontable.fileID " +
                "AND filetable.filePath = @path) " +
                "ORDER BY versionID DESC LIMIT 1", parameters);

            if (result != null)
            {
                return result.ToString();
            }

            return null;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, VersionNavigationFailureMessage);
            return null;
        }
    }

    /// <summary>
    /// Returns the succeeding version where the corresponding search string matches.
    /// </summary>
    /// <param name="startVersion"></param>
    /// <param name="searchString"></param>
    /// <returns></returns>
    public async Task<string> GetNextVersionWhereFileAsync(string startVersion, string searchString)
    {
        try
        {
            using var dbClient = dbClientFactory.CreateDbClient();
            var parameters = new (string, object)[]
            {
                ("startVersion", int.Parse(startVersion)),
                ("searchString", "%" + searchString + "%")
            };

            var result = await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT a.versionID FROM versiontable a " +
                "WHERE a.versionID > @startVersion " +
                "AND a.versionStatus = 0 " +
                "AND EXISTS (SELECT 1 FROM fileversiontable, filelink, filetable " +
                "WHERE fileversiontable.fileversionid = filelink.fileversionid " +
                "AND filelink.versionID = a.versionID " +
                "AND filetable.fileID = fileversiontable.fileID " +
                "AND (filetable.filePath LIKE @searchString OR filetable.fileName LIKE @searchString)) " +
                "ORDER BY versionID ASC LIMIT 1", parameters);

            if (result != null)
            {
                return result.ToString();
            }

            return null;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, VersionNavigationFailureMessage);
            return null;
        }
    }

    /// <summary>
    /// Returns the succeeding version where the corresponding path.
    /// </summary>
    /// <param name="startVersion"></param>
    /// <param name="searchString"></param>
    /// <returns></returns>
    public async Task<string> GetNextVersionWhereFilesInFolderAsync(string startVersion, string path)
    {
        try
        {
            path = GetPathWithSlashes(path);

            using var dbClient = dbClientFactory.CreateDbClient();
            var parameters = new (string, object)[]
            {
                ("startVersion", int.Parse(startVersion)),
                ("path", path)
            };

            var result = await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT a.versionID FROM versiontable a " +
                "WHERE a.versionID > @startVersion " +
                "AND a.versionStatus = 0 " +
                "AND EXISTS (SELECT 1 FROM fileversiontable, filelink, filetable " +
                "WHERE fileversiontable.fileversionid = filelink.fileversionid " +
                "AND filelink.versionID = a.versionID " +
                "AND filetable.fileID = fileversiontable.fileID " +
                "AND filetable.filePath = @path) " +
                "ORDER BY versionID ASC LIMIT 1", parameters);

            if (result != null)
            {
                return result.ToString();
            }

            return null;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, VersionNavigationFailureMessage);
            return null;
        }
    }

    /// <summary>
    /// Returns a list of all versions for a given file.
    /// </summary>
    /// <param name="fileName"></param>
    /// <param name="filePath"></param>
    /// <returns></returns>
    public async Task<List<FileTableRow>> GetVersionsByFileAsync(string fileName, string filePath)
    {
        var result = new List<FileTableRow>();

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            var fileSelectParameters = new (string, object)[] {
                ("fileName", fileName),
                ("filePath", filePath)
            };

            // get folders from stored files
            using var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "SELECT filetable.fileID AS fileID, fileName, filePath, fileSize, fileDateCreated, fileDateModified, filePackage, fileType, fileStatus, versionDate, versionStatus " +
                "FROM filetable, fileversiontable, versiontable " +
                "WHERE versiontable.versionID = fileversiontable.filePackage " +
                "AND filetable.fileID = fileversiontable.fileID " +
                "AND fileName = @fileName " +
                "AND filePath = @filePath",
                fileSelectParameters);
            while (await reader.ReadAsync())
            {
                result.Add(FileTableRow.FromReaderFileVersion(reader));
            }

            await reader.CloseAsync();
        }

        return result;
    }

    /// <summary>
    /// Returns a list of all files for the given version and path.
    /// </summary>
    /// <param name="version"></param>
    /// <param name="path"></param>
    /// <returns></returns>
    public async Task<List<FileTableRow>> GetFilesByVersionAsync(string version, string path)
    {
        var result = new List<FileTableRow>();

        // fix path
        path = GetPathWithSlashes(path);

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            var fileSelectParameters = new (string, object)[] {
                ("filePath", path),
                ("versionID", version)
            };

            // get folders from stored files
            using var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "SELECT " +
                "fileversiontable.fileStatus, " +
                "fileversiontable.fileType, " +
                "fileversiontable.fileDateModified, " +
                "fileversiontable.fileDateCreated, " +
                "fileversiontable.fileSize, " +
                "fileversiontable.filePackage, " +
                "fileversiontable.longfilename, " +
                "filetable.fileName, " +
                "filetable.filePath, " +
                "versiontable.versionDate, " +
                "filelink.versionID, " +
                "filetable.fileID " +
                "FROM " +
                "filelink " +
                "INNER JOIN fileversiontable On (filelink.fileversionID = fileversiontable.fileversionID) " +
                "INNER JOIN filetable On (fileversiontable.fileID = filetable.fileID) " +
                "INNER JOIN versiontable On (versiontable.versionID = fileversiontable.filePackage) " +
                "WHERE filelink.versionID = @versionID " +
                "And filePath = @filePath",
                fileSelectParameters);
            while (await reader.ReadAsync())
            {
                result.Add(FileTableRow.FromReaderFile(reader));
            }

            await reader.CloseAsync();
        }

        return result;
    }

    public async Task<List<FileTableRow>> SearchFilesByVersionAsync(string version, string searchTerm, int limit = 500)
    {
        var result = new List<FileTableRow>();

        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return result;
        }

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            var parameters = new (string, object)[] {
                ("versionID", version),
                ("searchTerm", "%" + searchTerm + "%"),
                ("limit", limit)
            };

            using var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "SELECT " +
                "fileversiontable.fileStatus, " +
                "fileversiontable.fileType, " +
                "fileversiontable.fileDateModified, " +
                "fileversiontable.fileDateCreated, " +
                "fileversiontable.fileSize, " +
                "fileversiontable.filePackage, " +
                "fileversiontable.longfilename, " +
                "filetable.fileName, " +
                "filetable.filePath, " +
                "versiontable.versionDate, " +
                "filelink.versionID, " +
                "filetable.fileID " +
                "FROM " +
                "filelink " +
                "INNER JOIN fileversiontable On (filelink.fileversionID = fileversiontable.fileversionID) " +
                "INNER JOIN filetable On (fileversiontable.fileID = filetable.fileID) " +
                "INNER JOIN versiontable On (versiontable.versionID = fileversiontable.filePackage) " +
                "WHERE filelink.versionID = @versionID " +
                "AND (filetable.fileName LIKE @searchTerm OR filetable.filePath LIKE @searchTerm) " +
                "ORDER BY filetable.filePath, filetable.fileName " +
                "LIMIT @limit",
                parameters);
            while (await reader.ReadAsync())
            {
                result.Add(FileTableRow.FromReaderFile(reader));
            }

            await reader.CloseAsync();
        }

        return result;
    }

    public async Task<FileDetails> GetFileDetailsAsync(string version, string fileName, string filePath)
    {
        var files = await GetFilesByVersionAsync(version, filePath);
        var file = files.Find(x => string.Equals(x.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        if (file == null)
        {
            return null;
        }

        return new FileDetails
        {
            Name = file.FileName,
            RestorePath = await GetFullRestoreFilePathAsync(file.FileName, file.FilePath, version),
            Type = GetFileTypeDisplayName(file.FileType),
            Size = file.FileSize,
            Created = file.FileDateCreated,
            Modified = file.FileDateModified,
            AvailableVersions = (await GetAvailableVersionsForDeleteAsync([new(file.FileName, GetPathWithSlashes(file.FilePath))]))[0]
        };
    }

    private async Task<string> GetFullRestoreFilePathAsync(string fileName, string filePath, string version)
    {
        var restoreFolder = await GetFullRestoreFolderAsync(filePath, version);
        return string.IsNullOrEmpty(restoreFolder)
            ? Path.Combine(GetPathWithoutSlashes(filePath), fileName)
            : Path.Combine(restoreFolder, fileName);
    }

    /// <summary>
    /// Returns the active backup versions containing each file or folder, in target order.
    /// A null file name identifies a folder.
    /// </summary>
    public async Task<IReadOnlyList<IReadOnlyList<VersionDetails>>> GetAvailableVersionsForDeleteAsync(
        IReadOnlyList<DeleteContentTarget> targets)
    {
        if (targets.Count == 0)
        {
            return [];
        }

        var versions = targets.Select(_ => new List<VersionDetails>()).ToArray();
        var keys = targets.Select(target => new[]
        {
            target.FileName,
            target.FileName == null ? DeleteContentFilter.DirectoryPrefix(target.Path) : target.Path
        });
        (string, object)[] parameters = [("targets", JsonSerializer.Serialize(keys))];
        var filePrefix = DeleteContentFilter.MatchDirectoryPrefix("ft.filePath", "t.path");
        var folderPrefix = DeleteContentFilter.MatchDirectoryPrefix("folders.folder || char(92)", "t.path");

        using var dbClient = dbClientFactory.CreateDbClient();
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            $"""
            WITH targets AS (
                SELECT key AS targetIndex, json_extract(value, '$[0]') AS fileName, json_extract(value, '$[1]') AS path
                FROM json_each(@targets)
            ), matchingFiles AS MATERIALIZED (
                SELECT t.targetIndex, ft.fileID
                FROM targets AS t CROSS JOIN filetable AS ft
                WHERE ft.fileName = t.fileName AND ft.filePath = t.path
                UNION
                SELECT t.targetIndex, ft.fileID
                FROM targets AS t CROSS JOIN filetable AS ft
                WHERE t.fileName IS NULL AND {filePrefix}
            ), matchingVersions AS (
                SELECT mf.targetIndex, fl.versionID
                FROM matchingFiles AS mf
                JOIN fileversiontable AS fv ON fv.fileID = mf.fileID
                JOIN filelink AS fl ON fl.fileversionID = fv.fileversionID
                UNION
                SELECT t.targetIndex, foldersLink.versionID
                FROM targets AS t CROSS JOIN folderlink AS foldersLink
                JOIN foldertable AS folders ON folders.id = foldersLink.folderID
                WHERE t.fileName IS NULL AND {folderPrefix}
            )
            SELECT mv.targetIndex, v.*
            FROM matchingVersions AS mv JOIN versiontable AS v ON v.versionID = mv.versionID
            WHERE v.versionStatus = 0
            ORDER BY v.versionID DESC
            """,
            parameters);

        while (await reader.ReadAsync())
        {
            versions[reader.GetInt32(0)].Add(VersionDetails.FromReader(reader));
        }

        await reader.CloseAsync();
        return versions;
    }

    private static string GetFileTypeDisplayName(string fileType)
    {
        return fileType.ToFileTypeKind() switch
        {
            FileTypeKind.RegularCopy => "Regular copy",
            FileTypeKind.Compressed or FileTypeKind.StoredCompressed => "Compressed",
            FileTypeKind.StoredCopy => "Stored copy",
            FileTypeKind.StoredEncrypted or FileTypeKind.Encrypted => "Encrypted",
            _ => "Unknown"
        };
    }

    /// <summary>
    /// Returns a local file path if the file is directly accessable, otherwise null.
    /// </summary>
    /// <param name="file"></param>
    /// <returns></returns>
    public string GetFileNameFromDrive(FileTableRow file)
    {
        // check if we can directly read file?
        if (file.FileType.ToFileTypeKind() == FileTypeKind.RegularCopy)
        {
            var folderPath = configurationManager.BackupFolder;
            folderPath = Path.Combine(folderPath, file.FileVersionDate.ToString("dd-MM-yyyy HH-mm-ss"));

            if (!string.IsNullOrEmpty(file.FileLongFileName))
            {
                return StoragePath.BuildLongFilePath(folderPath, file.FileLongFileName);
            }

            if (file.FilePath.StartsWith('\\'))
            {
                folderPath = Path.Combine(folderPath, file.FilePath[1..]);
            }
            else
            {
                folderPath = Path.Combine(folderPath, file.FilePath);
            }

            return Path.Combine(folderPath, file.FileName);
        }

        return null;
    }

    /// <summary>
    /// Returns a local file path; the file will be temporarily copied to local device.
    /// </summary>
    /// <param name="versionId"></param>
    /// <param name="fileName"></param>
    /// <param name="filePath"></param>
    /// <param name="password"></param>
    /// <param name="temp"></param>
    /// <returns></returns>
    public async Task<ValueTuple<string, bool>> GetFileNameFromDriveAsync(int versionId, string fileName, string filePath, string password)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        using var storage = storageFactory.GetCurrentStorageProvider();
        storage.Open();

        var temp = false;
        string result = null;

        var parameters = new (string, object)[]
        {
            ("versionId", versionId),
            ("fileName", fileName),
            ("filePath", filePath)
        };

        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text,
            "SELECT fileversiontable.*, filetable.*, versiontable.versionDate, versiontable.versionStatus " +
            "FROM filetable, fileversiontable, versiontable, filelink " +
            "WHERE filelink.fileversionID = fileversiontable.fileversionID " +
            "AND filelink.versionID = @versionId " +
            "AND fileversiontable.filePackage = versiontable.versionID " +
            "AND filetable.fileName = @fileName " +
            "AND filetable.filePath = @filePath " +
            "AND fileversiontable.fileID = filetable.fileID " +
            "LIMIT 1",
            parameters))
        {
            if (await reader.ReadAsync())
            {
                (result, temp) = ResolveFileFromStorage(reader, storage, password);
            }

            await reader.CloseAsync();
        }

        return (result, temp);
    }

    private (string result, bool temp) ResolveFileFromStorage(System.Data.Common.DbDataReader reader, IStorageProvider storage, string password)
    {
        var fileType = reader.GetInt32("fileType").ToFileTypeKind();
        if (fileType == FileTypeKind.RegularCopy)
        {
            return (GetFileNameFromDrive(FileTableRow.FromReaderFileVersion(reader)), false);
        }

        if (fileType == FileTypeKind.Unknown)
        {
            return (null, false);
        }

        var localFilePath = Path.Combine(Path.GetTempPath(), reader.GetString("fileName"));
        var remoteFilePath = StoragePath.BuildRemoteFilePath(reader);
        StoragePath.CopyFromStorageByType(storage, fileType, localFilePath, remoteFilePath, password);
        return (localFilePath, true);
    }

    /// <summary>
    /// Returns true if the given backup stored a new or modified file anywhere below the given path.
    /// The path is matched literally as a case-insensitive prefix.
    /// </summary>
    /// <param name="path"></param>
    /// <param name="versionId"></param>
    /// <returns></returns>
    public async Task<bool> HasChangesOrNewAsync(string path, string versionId)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[]
        {
            ("versionId", versionId),
            ("path", EscapeLikePattern(path) + "%")
        };
        var result = await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "SELECT COUNT(1) FROM fileversiontable, filetable WHERE filetable.fileID = fileversiontable.fileID AND fileversiontable.filePackage = @versionId AND filetable.filePath LIKE @path ESCAPE '" + LikeEscapeCharacter + "'",
            parameters);
        if (result == null)
        {
            return false;
        }

        return Convert.ToInt32(result) > 0;
    }

    /// <summary>
    /// Returns the names of the direct child folders of <paramref name="path"/> that contain at least
    /// one file, at any depth, that the given backup stored as new or modified.
    /// </summary>
    /// <param name="versionId"></param>
    /// <param name="path"></param>
    /// <returns>Child folder names, compared case-insensitively.</returns>
    public async Task<IReadOnlySet<string>> GetChangedChildFoldersAsync(string versionId, string path)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prefix = GetPathWithSlashes(path);

        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[]
        {
            ("versionId", versionId),
            ("prefix", prefix),
            ("pattern", EscapeLikePattern(prefix) + "%")
        };

        // One query per listing: strip the parent prefix and keep the first path segment of every
        // file stored by this backup below it. Files directly inside the parent have no segment left.
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT DISTINCT substr(remainder, 1, instr(remainder, '\\') - 1) AS childFolder " +
            "FROM (SELECT substr(filetable.filePath, length(@prefix) + 1) AS remainder " +
            "FROM fileversiontable " +
            "INNER JOIN filetable ON filetable.fileID = fileversiontable.fileID " +
            "WHERE fileversiontable.filePackage = @versionId " +
            "AND filetable.filePath LIKE @pattern ESCAPE '" + LikeEscapeCharacter + "') " +
            "WHERE instr(remainder, '\\') > 1",
            parameters);
        while (await reader.ReadAsync())
        {
            result.Add(reader.GetString("childFolder"));
        }

        await reader.CloseAsync();
        return result;
    }

    /// <summary>
    /// Returns the full restore folder name, given the folder and version.
    /// </summary>
    /// <param name="folder"></param>
    /// <param name="version"></param>
    /// <returns></returns>
    public async Task<string> GetFullRestoreFolderAsync(string folder, string version)
    {
        // correct path
        folder = GetPathWithSlashes(folder);

        // obtain source folders
        var sourcesInVersion = (await GetVersionByIdAsync(version)).Sources;
        if (string.IsNullOrEmpty(sourcesInVersion))
        {
            sourcesInVersion = configurationManager.SourceFolder;
        }

        // add destination folders
        var destFolders = sourcesInVersion.Split('|');

        foreach (var destination in destFolders)
        {
            var segments = destination.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var directoryName = segments[^1];

            if (folder.StartsWith("\\" + directoryName + "\\", StringComparison.OrdinalIgnoreCase))
            {
                var idx = folder.IndexOf("\\" + directoryName + "\\", StringComparison.OrdinalIgnoreCase);

                // path found
                var result = GetPathWithoutSlashes(Path.Combine(destination, folder[(idx + directoryName.Length + 2)..]));
                return result;
            }
        }

        return null;
    }

    public async Task<string> GetLocalizedPathAsync(string path)
    {
        try
        {
            // correct path
            path = GetPathWithoutSlashes(path);

            if (configurationManager.ShowLocalizedPath != "1")
            {
                return path;
            }

            // search path in database
            using (var dbClient = dbClientFactory.CreateDbClient())
            {
                var parameters = new (string, object)[]
                {
                    ("junction", "%" + path + "%")
                };

                using var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, "SELECT junction, folder FROM folderjunctiontable WHERE junction LIKE @junction", parameters);
                while (await reader.ReadAsync())
                {
                    var junction = reader.GetString("junction");
                    var folder = reader.GetString("folder");

                    if (path.Contains(junction, StringComparison.OrdinalIgnoreCase))
                    {
                        await reader.CloseAsync();

                        return path.Replace(junction, folder, StringComparison.OrdinalIgnoreCase);
                    }
                }

                await reader.CloseAsync();
            }

            return path;
        }
        catch
        {
            return path;
        }
    }

    public async Task<int> GetNumberOfFilesAsync()
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var result = await dbClient.ExecuteScalarAsync("SELECT COUNT(1) FROM filetable");
        if (result == null)
        {
            return 0;
        }

        return Convert.ToInt32(result);
    }

    public async Task<double> GetTotalFileSizeAsync()
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        // Sizes are recorded before encoding. Each stored file version has one row,
        // regardless of how many backups link to it.
        var result = await dbClient.ExecuteScalarAsync("SELECT COALESCE(SUM(fileSize), 0) FROM fileversiontable");
        return Convert.ToDouble(result);
    }

    private const string LikeEscapeCharacter = "!";

    /// <summary>
    /// Escapes SQL LIKE wildcards so the value matches literally with <c>ESCAPE '!'</c>.
    /// </summary>
    private static string EscapeLikePattern(string value)
    {
        return value
            .Replace(LikeEscapeCharacter, LikeEscapeCharacter + LikeEscapeCharacter)
            .Replace("%", LikeEscapeCharacter + "%")
            .Replace("_", LikeEscapeCharacter + "_");
    }

    private static string GetPathWithoutSlashes(string folder)
    {
        if (folder.StartsWith('\\'))
        {
            folder = folder[1..];
        }

        if (folder.EndsWith('\\'))
        {
            folder = folder[..^1];
        }

        return folder;
    }

    private static string GetPathWithSlashes(string folder)
    {
        if (!folder.StartsWith('\\'))
        {
            folder = "\\" + folder;
        }

        if (!folder.EndsWith('\\'))
        {
            folder += "\\";
        }

        return folder;
    }
}
