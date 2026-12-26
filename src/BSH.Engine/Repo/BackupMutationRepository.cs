// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Text.Json;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Engine.Repo;

public class BackupMutationRepository : IBackupMutationRepository
{
    private const string NotRemaining = " AND fileversionID NOT IN (SELECT value FROM json_each(@remaining))";

    private const string SelectFileId = "SELECT fileID FROM filetable WHERE fileName = @fileName AND filePath = @filePath LIMIT 1";

    private const string SelectMatchingFileVersionId =
        "SELECT fileversionID FROM fileversiontable WHERE" +
        " fileID = @fileID AND fileStatus = 1 AND fileFolder <> '' AND fileSize = @fileSize AND datetime(fileDateModified) = datetime(@fileDateModified) ORDER BY fileversionID DESC LIMIT 1";

    private readonly IDbClientFactory dbClientFactory;

    public BackupMutationRepository(IDbClientFactory dbClientFactory)
    {
        this.dbClientFactory = dbClientFactory;
    }

    public async Task<long> CreateVersionAsync(DbClient dbClient, string newVersionDate, string title, string description, bool fullBackup, string sources)
    {
        var backupParameters = new (string, object)[]
        {
            ("newVersionDate", newVersionDate),
            ("title", title),
            ("description", description),
            ("type", fullBackup ? "2" : "1"),
            ("sources", sources)
        };

        return (long)await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "INSERT INTO versiontable (versionDate, versionTitle, versionDescription, versionType, versionStatus, versionStable, versionSources) VALUES (" +
            "@newVersionDate, @title, @description, @type, '2', '0', @sources); select last_insert_rowid()",
            backupParameters);
    }

    public async Task FinishVersionAsync(DbClient dbClient, long versionId)
    {
        const string linkedFiles = "(SELECT fileversionID FROM filelink WHERE versionID = @version)";
        const string otherUnfinished = "(SELECT versionID FROM versiontable WHERE versionStatus = 2 AND versionID <> @version)";

        // Reused files stay in the folder of the unfinished backup that copied them, but belong to this
        // backup from now on. The unary plus keeps SQLite from reading every link of each file in all
        // backups. It starts from the other unfinished backups instead, and usually there are none.
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "DELETE FROM filelink WHERE versionID IN " + otherUnfinished + " AND +fileversionID IN " + linkedFiles + "; " +
            "UPDATE fileversiontable SET filePackage = @version WHERE fileversionID IN " + linkedFiles + " AND filePackage IN " + otherUnfinished + "; " +
            "UPDATE fileversiontable SET fileStatus = 1, fileHash = '' WHERE fileStatus = 2 AND fileversionID IN " + linkedFiles + "; " +
            "UPDATE versiontable SET versionStatus = 0 WHERE versionID = @version",
            [("version", versionId)]);
    }

    public async Task<long?> GetFileIdAsync(DbClient dbClient, string fileName, string filePath)
    {
        var parameters = new (string, object)[]
        {
            ("fileName", fileName),
            ("filePath", filePath)
        };

        return (long?)await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            SelectFileId,
            parameters);
    }

    public async Task<long> CreateFileAsync(DbClient dbClient, string fileName, string filePath)
    {
        var parameters = new (string, object)[]
        {
            ("fileName", fileName),
            ("filePath", filePath)
        };

        return (long)await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "INSERT INTO filetable ( fileName, filePath ) VALUES ( @fileName, @filePath ); SELECT last_insert_rowid()",
            parameters);
    }

    public async Task<long?> GetMatchingFileVersionIdAsync(DbClient dbClient, long fileId, double fileSize, DateTime fileDateModified)
    {
        var parameters = new (string, object)[]
        {
            ("fileID", fileId),
            ("fileSize", fileSize),
            ("fileDateModified", fileDateModified)
        };

        return (long?)await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            SelectMatchingFileVersionId,
            parameters);
    }

    public async Task<IReadOnlyList<(long? FileId, long? FileVersionId)>> FindFinishedFilesAsync(
        DbClient dbClient, IReadOnlyList<(string FileName, string FilePath, double FileSize, DateTime FileDateModified)> files)
    {
        var result = new List<(long? FileId, long? FileVersionId)>(files.Count);

        // Preparing these short queries for every file would take longer than running them.
        using var fileIdQuery = await dbClient.PrepareCommandAsync(SelectFileId, "fileName", "filePath");
        using var fileVersionIdQuery = await dbClient.PrepareCommandAsync(
            SelectMatchingFileVersionId, "fileID", "fileSize", "fileDateModified");

        foreach (var file in files)
        {
            var fileId = (long?)await fileIdQuery.ExecuteScalarAsync(file.FileName, file.FilePath);
            var fileVersionId = fileId.HasValue
                ? (long?)await fileVersionIdQuery.ExecuteScalarAsync(fileId.Value, file.FileSize, file.FileDateModified)
                : null;
            result.Add((fileId, fileVersionId));
        }

        return result;
    }

    public async Task<IReadOnlyList<UnfinishedFile>> GetMatchingUnfinishedFilesAsync(DbClient dbClient, long fileId, double fileSize, DateTime fileDateModified, string passwordHash)
    {
        var parameters = new (string, object)[]
        {
            ("fileID", fileId),
            ("fileSize", fileSize),
            ("fileDateModified", fileDateModified),
            ("passwordHash", passwordHash)
        };

        var result = new List<UnfinishedFile>();
        using var reader = await dbClient.ExecuteDataReaderAsync(
            CommandType.Text,
            "SELECT f.fileversionID, f.fileType, f.longfilename, f.fileFolder FROM fileversiontable f " +
            "WHERE f.fileID = @fileID AND f.fileStatus = 2 AND f.fileSize = @fileSize " +
            "AND datetime(f.fileDateModified) = datetime(@fileDateModified) AND f.fileHash = @passwordHash " +
            "ORDER BY f.fileversionID DESC",
            parameters);
        while (await reader.ReadAsync())
        {
            result.Add(new UnfinishedFile(
                reader.GetInt64(0),
                reader.GetInt32("fileType").ToFileTypeKind(),
                reader.GetString("longfilename"),
                reader.GetString("fileFolder")));
        }

        await reader.CloseAsync();
        return result;
    }

    public async Task AddFileLinksAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds, long versionId)
    {
        if (fileVersionIds.Count == 0)
        {
            return;
        }

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO filelink ( fileversionID, versionID ) SELECT value, @versionID FROM json_each(@ids)",
            [("versionID", versionId), ("ids", JsonSerializer.Serialize(fileVersionIds))]);
    }

    public async Task<long> AddOrGetFolderIdAsync(DbClient dbClient, string folder)
    {
        var parameters = new (string, object)[]
        {
            ("folder", folder)
        };

        return (long)await dbClient.ExecuteScalarAsync(
            CommandType.Text,
            "INSERT OR IGNORE INTO foldertable ( folder ) VALUES ( @folder ); SELECT id FROM foldertable WHERE folder = @folder",
            parameters);
    }

    public async Task AddFolderLinkAsync(DbClient dbClient, long folderId, long versionId)
    {
        var parameters = new (string, object)[]
        {
            ("folderid", folderId),
            ("versionID", versionId)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO folderlink ( folderid, versionid ) VALUES ( @folderid, @versionID )",
            parameters);
    }

    public async Task AddFolderJunctionAsync(DbClient dbClient, string junctionPath, string displayName)
    {
        var parameters = new (string, object)[]
        {
            ("path", junctionPath),
            ("displayName", displayName)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT OR IGNORE INTO folderjunctiontable VALUES (@path, @displayName)",
            parameters);
    }

    public async Task AddFileVersionWithLinkAsync(DbClient dbClient, long fileId, long newVersionId, double fileSize, DateTime fileDateCreated, DateTime fileDateModified, int fileType, string longFileName, string passwordHash)
    {
        var fileVersionParameters = new (string, object)[]
        {
            ("fileID", fileId),
            ("filePackage", newVersionId),
            ("fileSize", fileSize),
            ("fileDateCreated", fileDateCreated),
            ("fileDateModified", fileDateModified),
            ("fileHash", passwordHash),
            ("fileType", fileType),
            // Older releases only reuse files with status 1, so they ignore files of an unfinished backup.
            ("fileStatus", 2),
            ("longfilename", longFileName)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO fileversiontable " +
            "( fileID, filePackage, fileSize, fileDateCreated, fileDateModified, fileHash, fileType, fileStatus, longfilename, fileFolder ) VALUES " +
            "( @fileID, @filePackage, @fileSize, @fileDateCreated, @fileDateModified, @fileHash, @fileType, @fileStatus, @longfilename, (SELECT versionDate FROM versiontable WHERE versionID = @filePackage) )",
            fileVersionParameters);

        var fileLinkParameters = new (string, object)[]
        {
            ("versionID", newVersionId)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO filelink ( fileversionID, versionID ) VALUES ( last_insert_rowid(), @versionID )",
            fileLinkParameters);
    }

    public async Task RenameVersionDateAsync(DbClient dbClient, long versionId, string newVersionDate)
    {
        var parameters = new (string, object)[]
        {
            ("newVersionDate", newVersionDate),
            ("versionID", versionId)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE versiontable SET versionValidSince = COALESCE(versionValidSince, versionDate), versionDate = @newVersionDate " +
            "WHERE versionID = @versionID",
            parameters);
    }

    public async Task SetFileVersionsUsableAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds, bool usable)
    {
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE fileversiontable SET fileStatus = @status WHERE fileversionid IN (SELECT value FROM json_each(@ids))",
            [("status", usable ? 1 : 0), ("ids", JsonSerializer.Serialize(fileVersionIds))]);
    }

    public async Task DeleteFileVersionsAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds)
    {
        if (fileVersionIds.Count == 0)
        {
            return;
        }

        (string, object)[] parameters = [("ids", JsonSerializer.Serialize(fileVersionIds))];
        const string matchIds = " WHERE fileversionid IN (SELECT value FROM json_each(@ids))";
        await dbClient.ExecuteNonQueryAsync(CommandType.Text, "DELETE FROM filelink" + matchIds, parameters);
        await dbClient.ExecuteNonQueryAsync(CommandType.Text, "DELETE FROM fileversiontable" + matchIds, parameters);
    }

    public async Task DeleteVersionMetadataAsync(DbClient dbClient, long versionId, IReadOnlyList<long> remainingFileVersionIds = null)
    {
        var parameters = new (string, object)[]
        {
            ("versionID", versionId),
            ("remaining", JsonSerializer.Serialize(remainingFileVersionIds ?? []))
        };

        await dbClient.ExecuteNonQueryAsync(CommandType.Text, "DELETE FROM filelink WHERE versionID = @versionID" + NotRemaining, parameters);
        await dbClient.ExecuteNonQueryAsync("DELETE FROM filetable WHERE fileid NOT IN (SELECT fileid FROM fileversiontable)");
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE versiontable SET versionStatus = 1 WHERE versionID = @versionID " +
            "AND NOT EXISTS (SELECT 1 FROM filelink WHERE versionID = @versionID)",
            parameters);

        await dbClient.ExecuteNonQueryAsync(CommandType.Text, "DELETE FROM folderlink WHERE versionID = @versionID", parameters);
        await dbClient.ExecuteNonQueryAsync("DELETE FROM foldertable WHERE id NOT IN (SELECT folderid FROM folderlink)");
    }

    public async Task DeleteUnfinishedVersionAsync(DbClient dbClient, long versionId)
    {
        await DeleteVersionMetadataAsync(dbClient, versionId);
        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            // While other backups use its folder, the backup only counts as deleted. A later cleanup needs its
            // date to delete the folder, which can also contain files without an entry after a crash.
            "DELETE FROM versiontable WHERE versionID = @version " +
            "AND NOT EXISTS (SELECT 1 FROM fileversiontable WHERE filePackage = @version OR fileFolder = versiontable.versionDate)",
            [("version", versionId)]);
    }

    public async Task DeleteSingleFileMetadataAsync(DbClient dbClient, string fileFilter, string pathFilter, IReadOnlyList<int> versionIds = null, IReadOnlyList<long> remainingFileVersionIds = null)
    {
        var (predicate, parameters) = DeleteContentFilter.ForFiles(fileFilter, pathFilter);
        parameters = [.. parameters, ("remaining", JsonSerializer.Serialize(remainingFileVersionIds ?? []))];
        var fileIds = "SELECT fileID FROM fileTable WHERE " + predicate;
        var versionClause = string.Empty;
        var linkParameters = parameters;

        if (versionIds is { Count: > 0 })
        {
            var (inClause, inParameters) = SqlParameterBuilder.BuildInClause("v", versionIds);
            versionClause = " AND versionID IN (" + inClause + ")";
            linkParameters = SqlParameterBuilder.Combine(parameters, inParameters);
        }

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "DELETE FROM fileLink WHERE fileversionid IN (SELECT fileversionid FROM fileversiontable WHERE fileID IN (" + fileIds + "))" +
            versionClause + NotRemaining,
            linkParameters);

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "DELETE FROM fileversiontable WHERE fileID IN (" + fileIds + ") " +
            "AND fileversionid NOT IN (SELECT fileversionid FROM filelink)" + NotRemaining,
            parameters);

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "DELETE FROM fileTable WHERE " + predicate + " AND fileID NOT IN (SELECT fileID FROM fileversiontable)",
            parameters);

        if (string.IsNullOrEmpty(fileFilter))
        {
            var folderPredicate = DeleteContentFilter.ForFolders;
            await dbClient.ExecuteNonQueryAsync(
                CommandType.Text,
                "DELETE FROM folderlink WHERE folderid IN (SELECT id FROM foldertable WHERE " + folderPredicate + ")" + versionClause,
                linkParameters);
            await dbClient.ExecuteNonQueryAsync(
                CommandType.Text,
                "DELETE FROM foldertable WHERE " + folderPredicate + " AND id NOT IN (SELECT folderid FROM folderlink)",
                parameters);
        }
    }

    public async Task UpdateFileVersionTypeAsync(DbClient dbClient, long fileVersionId, int fileType)
    {
        var parameters = new (string, object)[]
        {
            ("fileType", fileType),
            ("fileversionid", fileVersionId)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE fileversiontable SET fileType = @fileType WHERE fileversionid = @fileversionid",
            parameters);
    }

    public async Task SetVersionStableAsync(string version, bool stable)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[]
        {
            ("stable", stable ? 1 : 0),
            ("version", version)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE versiontable SET versionStable = @stable WHERE versionID = @version",
            parameters);
    }

    public async Task UpdateVersionDetailsAsync(long versionId, string title, string description)
    {
        using var dbClient = dbClientFactory.CreateDbClient();
        var parameters = new (string, object)[]
        {
            ("title", title ?? string.Empty),
            ("description", description ?? string.Empty),
            ("versionID", versionId)
        };

        await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE versiontable SET versionTitle = @title, versionDescription = @description WHERE versionID = @versionID",
            parameters);
    }
}
