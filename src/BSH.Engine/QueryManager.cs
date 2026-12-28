// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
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
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine;

public class QueryManager : IQueryManager
{
    private static readonly ILogger Logger = Log.ForContext<QueryManager>();

    // CROSS JOIN makes SQLite start with the few unusable files instead of reading every file link.
    private const string VersionsQuery =
        "SELECT v.*, (SELECT SUM(fileSize) FROM fileversiontable WHERE filePackage = v.versionID) AS versionSize, " +
        "v.versionID IN (SELECT l.versionID FROM fileversiontable f CROSS JOIN filelink l ON l.fileversionID = f.fileversionID WHERE f.fileStatus = 0) AS hasUnusableFiles " +
        "FROM versiontable AS v WHERE v.versionStatus = 0 ORDER BY v.versionID ";
    private const string FileColumns =
        "fileversiontable.fileStatus, " +
        "fileversiontable.fileType, " +
        "fileversiontable.fileDateModified, " +
        "fileversiontable.fileDateCreated, " +
        "fileversiontable.fileSize, " +
        "fileversiontable.filePackage, " +
        "fileversiontable.longfilename, " +
        "filetable.fileName, " +
        "filetable.filePath, " +
        "fileversiontable.fileFolder, " +
        "filelink.versionID, " +
        "filetable.fileID ";
    private const string FilesByVersionQuery =
        "SELECT " +
        FileColumns +
        "FROM " +
        "filelink " +
        "INNER JOIN fileversiontable On (filelink.fileversionID = fileversiontable.fileversionID) " +
        "INNER JOIN filetable On (fileversiontable.fileID = filetable.fileID) " +
        // The folder is unknown if a damaged database has no entry for the backup that stored the file.
        "WHERE filelink.versionID = @versionID AND fileversiontable.fileFolder IS NOT NULL ";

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

        // NOT EXISTS would scan the other snapshot for every file. IS NOT 1 keeps the counts right when a
        // damaged database has a missing fileID; NOT IN would leave files out.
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
                 WHERE (c.fileID IN (SELECT fileID FROM previous_files)) IS NOT 1),
                (SELECT COUNT(*) FROM current_files c JOIN previous_files p ON p.fileID = c.fileID
                 WHERE c.fileSize IS NOT p.fileSize OR c.fileDateModified IS NOT p.fileDateModified),
                (SELECT COUNT(*) FROM previous_files p
                 WHERE (p.fileID IN (SELECT fileID FROM current_files)) IS NOT 1)
            """, [("version", versionId)]);

        await reader.ReadAsync();
        return new VersionChangeStatistics(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    });

    public Task<VersionDetails> GetLastBackupAsync() =>
        ReadVersionAsync("SELECT * FROM versiontable WHERE versionStatus = 0 ORDER BY versionID DESC LIMIT 1");

    public Task<VersionDetails> GetLastFullBackupAsync() =>
        ReadVersionAsync("SELECT * FROM versiontable WHERE versionStatus = 0 AND versionType = 2 ORDER BY versionID DESC LIMIT 1");

    /// <summary>
    /// Returns all active versions, newest first unless <paramref name="desc"/> is false.
    /// </summary>
    public List<VersionDetails> GetVersions(bool desc = true)
    {
        var result = new List<VersionDetails>();

        using (var dbClient = dbClientFactory.CreateDbClient())
        using (var reader = dbClient.ExecuteDataReader(
            CommandType.Text,
            VersionsQuery + (desc ? "DESC" : "ASC"), null))
        {
            while (reader.Read())
            {
                result.Add(VersionDetails.FromReaderDetailed(reader));
            }

            reader.Close();
        }

        return result;
    }

    public async Task<int> GetNumberOfVersionsAsync()
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var result = await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM versiontable WHERE versionStatus = 0");

        return Convert.ToInt32(result);
    }

    public Task<VersionDetails> GetOldestBackupAsync() =>
        ReadVersionAsync("SELECT * FROM versiontable WHERE versionStatus = 0 ORDER BY versionID ASC LIMIT 1");

    public Task<VersionDetails> GetVersionByIdAsync(string id) =>
        ReadVersionAsync("SELECT * FROM versiontable WHERE versionID = @id", ("id", id));

    private async Task<VersionDetails> ReadVersionAsync(string query, params (string, object)[] parameters)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        using var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text, query, parameters);
        var result = await reader.ReadAsync() ? VersionDetails.FromReader(reader) : null;

        await reader.CloseAsync();
        return result;
    }

    /// <summary>
    /// Returns the given folder and all folders below it in a backup, including empty ones.
    /// </summary>
    /// <param name="version">Backup to list.</param>
    /// <param name="path">Folder path, matched literally and case-insensitively. <c>\</c> lists the whole backup.</param>
    public async Task<List<string>> GetFolderListAsync(string version, string path)
    {
        var result = new List<string>();

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            var parameters = new (string, object)[]
            {
                ("folderPrefix", DeleteContentFilter.DirectoryPrefix(path)),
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
                "AND " + DeleteContentFilter.MatchDirectoryPrefix("filetable.filePath") + " " +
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

            using (var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "Select DISTINCT folder FROM foldertable, folderlink " +
                "WHERE folderlink.versionID = @version " +
                "AND folderlink.folderid = foldertable.id " +
                "AND " + DeleteContentFilter.ForFolders,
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

    public Task<string> GetBackVersionWhereFileAsync(string startVersion, string searchString) =>
        FindAdjacentVersionAsync(startVersion, searchString, next: false, inFolder: false);

    public Task<string> GetBackVersionWhereFilesInFolderAsync(string startVersion, string path) =>
        FindAdjacentVersionAsync(startVersion, path, next: false, inFolder: true);

    public Task<string> GetNextVersionWhereFileAsync(string startVersion, string searchString) =>
        FindAdjacentVersionAsync(startVersion, searchString, next: true, inFolder: false);

    public Task<string> GetNextVersionWhereFilesInFolderAsync(string startVersion, string path) =>
        FindAdjacentVersionAsync(startVersion, path, next: true, inFolder: true);

    /// <summary>
    /// Returns the closest active version before or after <paramref name="startVersion"/> that contains a
    /// file whose name or path contains the search text, or a file directly inside the given folder.
    /// </summary>
    private async Task<string> FindAdjacentVersionAsync(
        string startVersion, string search, bool next, bool inFolder, [CallerMemberName] string caller = null)
    {
        try
        {
            var (comparison, order) = next ? (">", "ASC") : ("<", "DESC");
            var (filter, value) = inFolder
                ? ("filetable.filePath = @search", GetPathWithSlashes(search))
                : ("(filetable.filePath LIKE @search OR filetable.fileName LIKE @search)", "%" + search + "%");

            using var dbClient = dbClientFactory.CreateDbClient();
            var parameters = new (string, object)[]
            {
                ("startVersion", int.Parse(startVersion)),
                ("search", value)
            };

            var result = await dbClient.ExecuteScalarAsync(CommandType.Text, "SELECT a.versionID FROM versiontable a " +
                $"WHERE a.versionID {comparison} @startVersion " +
                "AND a.versionStatus = 0 " +
                // Evaluated once: skips checking every version when no file matches at all.
                $"AND EXISTS (SELECT 1 FROM filetable WHERE {filter}) " +
                "AND EXISTS (SELECT 1 FROM fileversiontable, filelink, filetable " +
                "WHERE fileversiontable.fileversionID = filelink.fileversionID " +
                "AND filelink.versionID = a.versionID " +
                "AND filetable.fileID = fileversiontable.fileID " +
                $"AND {filter}) " +
                $"ORDER BY versionID {order} LIMIT 1", parameters);

            return result?.ToString();
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Version navigation query failed in {Method}.", caller);
            return null;
        }
    }

    /// <summary>
    /// Returns a list of all versions for a given file.
    /// </summary>
    public async Task<List<FileTableRow>> GetVersionsByFileAsync(string fileName, string filePath)
    {
        var result = new List<FileTableRow>();

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            var fileSelectParameters = new (string, object)[] {
                ("fileName", fileName),
                ("filePath", filePath)
            };

            using var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                "SELECT filetable.fileID AS fileID, fileName, filePath, fileSize, fileDateCreated, fileDateModified, filePackage, fileType, fileStatus, fileFolder, versionStatus " +
                "FROM filetable, fileversiontable, versiontable " +
                "WHERE versiontable.versionID = fileversiontable.filePackage " +
                "AND filetable.fileID = fileversiontable.fileID " +
                "AND versionStatus <> 2 " +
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
    public async Task<List<FileTableRow>> GetFilesByVersionAsync(string version, string path)
    {
        var result = new List<FileTableRow>();

        path = GetPathWithSlashes(path);

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            var fileSelectParameters = new (string, object)[] {
                ("filePath", path),
                ("versionID", version)
            };

            using var reader = await dbClient.ExecuteDataReaderAsync(
                CommandType.Text,
                FilesByVersionQuery +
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
                FilesByVersionQuery +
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
        var file = await GetFileByVersionAsync(version, fileName, filePath);
        if (file == null)
        {
            // The name can differ in case, for example after switching to another backup.
            var files = await GetFilesByVersionAsync(version, filePath);
            file = files.Find(x => string.Equals(x.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        }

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
            AvailableVersions = await GetAvailableFileVersionsAsync(file.FileName, file.FilePath)
        };
    }

    /// <summary>
    /// Returns the file with exactly this name and path in the given version, or null.
    /// </summary>
    private async Task<FileTableRow> GetFileByVersionAsync(string version, string fileName, string filePath)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[] {
            ("fileName", fileName),
            ("filePath", GetPathWithSlashes(filePath)),
            ("versionID", version)
        };

        // CROSS JOIN keeps SQLite from reading every file of the backup first.
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT " +
            FileColumns +
            "FROM filetable " +
            "CROSS JOIN fileversiontable ON fileversiontable.fileID = filetable.fileID " +
            "CROSS JOIN filelink ON filelink.fileversionID = fileversiontable.fileversionID " +
            "WHERE filetable.filePath = @filePath AND filetable.fileName = @fileName " +
            "AND filelink.versionID = @versionID AND fileversiontable.fileFolder IS NOT NULL " +
            "ORDER BY filelink.rowid LIMIT 1",
            parameters);

        var file = await reader.ReadAsync() ? FileTableRow.FromReaderFile(reader) : null;
        await reader.CloseAsync();
        return file;
    }

    /// <summary>
    /// Returns the active backups that contain exactly this file, newest first.
    /// </summary>
    private async Task<IReadOnlyList<AvailableFileVersion>> GetAvailableFileVersionsAsync(string fileName, string filePath)
    {
        var result = new List<AvailableFileVersion>();
        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[] {
            ("fileName", fileName),
            ("filePath", GetPathWithSlashes(filePath))
        };

        // CROSS JOIN keeps SQLite from reading every file of the backups first.
        // If a backup links the file more than once, MIN makes SQLite take the date from the first link,
        // which is also the one that preview reads.
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT versiontable.*, fileversiontable.fileDateModified, MIN(filelink.rowid) " +
            "FROM filetable " +
            "CROSS JOIN fileversiontable ON fileversiontable.fileID = filetable.fileID " +
            "CROSS JOIN filelink ON filelink.fileversionID = fileversiontable.fileversionID " +
            "CROSS JOIN versiontable ON versiontable.versionID = filelink.versionID " +
            "WHERE filetable.filePath = @filePath AND filetable.fileName = @fileName " +
            "AND versiontable.versionStatus = 0 " +
            "GROUP BY versiontable.versionID " +
            "ORDER BY versiontable.versionID DESC",
            parameters);

        while (await reader.ReadAsync())
        {
            result.Add(new AvailableFileVersion(VersionDetails.FromReader(reader), reader.GetDateTime("fileDateModified")));
        }

        await reader.CloseAsync();
        return result;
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
        // SQLite keeps the order of a CROSS JOIN. It must start from the matching files, not scan every filelink.
        // The LIMIT is the largest possible number of rows, so SQLite stops once every target has every active backup.
        // Without the status filter, links to inactive or missing backups would use up the LIMIT.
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
                SELECT * FROM (
                    SELECT DISTINCT mf.targetIndex, fl.versionID
                    FROM matchingFiles AS mf
                    CROSS JOIN fileversiontable AS fv ON fv.fileID = mf.fileID
                    CROSS JOIN filelink AS fl ON fl.fileversionID = fv.fileversionID
                    WHERE fl.versionID IN (SELECT versionID FROM versiontable WHERE versionStatus = 0)
                    LIMIT (SELECT COUNT(*) FROM targets) * (SELECT COUNT(*) FROM versiontable WHERE versionStatus = 0)
                )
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
    /// Returns a local file path if the file is directly accessible, otherwise null.
    /// </summary>
    public string GetFileNameFromDrive(FileTableRow file)
    {
        if (file.FileType.ToFileTypeKind() == FileTypeKind.RegularCopy)
        {
            var folderPath = configurationManager.BackupFolder;
            folderPath = Path.Combine(folderPath, file.FileVersionDate.ToString("dd-MM-yyyy HH-mm-ss", CultureInfo.InvariantCulture));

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
    /// Returns the path of a stored file and whether that path is a temporary local copy.
    /// The caller removes a temporary copy with <see cref="TemporaryCopy.Delete"/>.
    /// </summary>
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

        // CROSS JOIN makes SQLite start with the file instead of reading every file of the backup.
        // Without ORDER BY that start would return another version if the backup links the file more than once.
        using (var reader = await dbClient.ExecuteDataReaderAsync(CommandType.Text,
            "SELECT fileversiontable.*, filetable.* " +
            "FROM filetable " +
            "CROSS JOIN fileversiontable ON fileversiontable.fileID = filetable.fileID " +
            "CROSS JOIN filelink ON filelink.fileversionID = fileversiontable.fileversionID " +
            "WHERE filelink.versionID = @versionId " +
            "AND filetable.fileName = @fileName " +
            "AND filetable.filePath = @filePath " +
            "ORDER BY filelink.rowid LIMIT 1",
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
            return (GetFileNameFromDrive(FileTableRow.FromReaderFile(reader)), false);
        }

        if (fileType == FileTypeKind.Unknown)
        {
            return (null, false);
        }

        var remoteFilePath = StoragePath.BuildRemoteFilePath(reader);
        var localFilePath = TemporaryCopy.CreatePath(reader.GetString("fileName"));
        try
        {
            StoragePath.CopyFromStorageByType(storage, fileType, localFilePath, remoteFilePath, password);
        }
        catch
        {
            TemporaryCopy.TryDelete(localFilePath);
            throw;
        }

        return (localFilePath, true);
    }

    /// <summary>
    /// Returns true if the given backup stored a new or modified file anywhere below the given path.
    /// The path is matched literally as a case-insensitive prefix.
    /// </summary>
    public async Task<bool> HasChangesOrNewAsync(string path, string versionId)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[]
        {
            ("versionId", versionId),
            ("folderPrefix", path)
        };
        var result = await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "SELECT COUNT(1) FROM fileversiontable, filetable WHERE filetable.fileID = fileversiontable.fileID AND filePackage = @versionId AND " + DeleteContentFilter.MatchDirectoryPrefix("filetable.filePath"),
            parameters);
        return Convert.ToInt32(result) > 0;
    }

    /// <summary>
    /// Returns the names of the direct child folders of <paramref name="path"/> that contain at least
    /// one file, at any depth, that the given backup stored as new or modified.
    /// </summary>
    /// <returns>Child folder names, compared case-insensitively.</returns>
    public async Task<IReadOnlySet<string>> GetChangedChildFoldersAsync(string versionId, string path)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[]
        {
            ("versionId", versionId),
            ("folderPrefix", GetPathWithSlashes(path))
        };

        // One query per listing: strip the parent prefix and keep the first path segment of every
        // file stored by this backup below it. Files directly inside the parent have no segment left.
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT DISTINCT substr(remainder, 1, instr(remainder, '\\') - 1) AS childFolder " +
            "FROM (SELECT substr(filetable.filePath, length(@folderPrefix) + 1) AS remainder " +
            "FROM fileversiontable " +
            "INNER JOIN filetable ON filetable.fileID = fileversiontable.fileID " +
            "WHERE fileversiontable.filePackage = @versionId " +
            "AND " + DeleteContentFilter.MatchDirectoryPrefix("filetable.filePath") + ") " +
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
    public async Task<string> GetFullRestoreFolderAsync(string folder, string version)
    {
        folder = GetPathWithSlashes(folder);

        var sourcesInVersion = (await GetVersionByIdAsync(version)).Sources;
        if (string.IsNullOrEmpty(sourcesInVersion))
        {
            sourcesInVersion = configurationManager.SourceFolder;
        }

        // For display only: when sources share a stored root, show the first candidate.
        // Restore refuses such files instead of guessing.
        var candidates = SourceRoot.GetOriginalFolderCandidates(sourcesInVersion.Split('|'), folder);
        return candidates.Count == 0 ? null : candidates[0].TrimEnd('\\');
    }

    public async Task<string> GetLocalizedPathAsync(string path)
    {
        try
        {
            path = GetPathWithoutSlashes(path);

            if (configurationManager.ShowLocalizedPath != "1")
            {
                return path;
            }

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
        catch (Exception ex)
        {
            Logger.Warning(ex, "Localized path lookup failed.");
            return path;
        }
    }

    public async Task<int> GetNumberOfFilesAsync()
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        // Older releases left rows in filetable when they cleared the history, so only files with a
        // stored version count.
        var result = await dbClient.ExecuteScalarAsync("SELECT COUNT(DISTINCT fileID) FROM fileversiontable");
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
