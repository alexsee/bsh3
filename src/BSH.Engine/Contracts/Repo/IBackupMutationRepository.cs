// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;

namespace Brightbits.BSH.Engine.Contracts.Repo;

public interface IBackupMutationRepository
{
    Task<long> CreateVersionAsync(DbClient dbClient, string newVersionDate, string title, string description, bool fullBackup, string sources);
    Task<long?> GetFileIdAsync(DbClient dbClient, string fileName, string filePath);
    Task<long> CreateFileAsync(DbClient dbClient, string fileName, string filePath);
    Task<long?> GetMatchingFileVersionIdAsync(DbClient dbClient, long fileId, double fileSize, DateTime fileDateModified);
    Task AddFileLinkAsync(DbClient dbClient, long fileVersionId, long versionId);
    Task<long> AddOrGetFolderIdAsync(DbClient dbClient, string folder);
    Task AddFolderLinkAsync(DbClient dbClient, long folderId, long versionId);
    Task AddFolderJunctionAsync(DbClient dbClient, string junctionPath, string displayName);
    Task AddFileVersionWithLinkAsync(DbClient dbClient, long fileId, long newVersionId, double fileSize, DateTime fileDateCreated, DateTime fileDateModified, int fileType, string longFileName);
    Task RenameVersionDateAsync(DbClient dbClient, long versionId, string newVersionDate);
    /// <summary>
    /// New backups only reuse a stored file that is marked as usable.
    /// </summary>
    Task SetFileVersionsUsableAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds, bool usable);
    Task DeleteFileVersionsAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds);
    Task DeleteVersionMetadataAsync(DbClient dbClient, long versionId);
    Task DeleteSingleFileMetadataAsync(DbClient dbClient, string fileFilter, string pathFilter, IReadOnlyList<int> versionIds = null);
    Task UpdateFileVersionTypeAsync(DbClient dbClient, long fileVersionId, int fileType);
    Task SetVersionStableAsync(string version, bool stable);
    Task UpdateVersionDetailsAsync(long versionId, string title, string description);
}
