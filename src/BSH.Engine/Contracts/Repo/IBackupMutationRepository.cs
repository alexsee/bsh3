// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Engine.Contracts.Repo;

public interface IBackupMutationRepository
{
    /// <summary>
    /// Adds an unfinished backup. It stays hidden until <see cref="FinishVersionAsync"/>.
    /// </summary>
    Task<long> CreateVersionAsync(DbClient dbClient, string newVersionDate, string title, string description, bool fullBackup, string sources);

    /// <summary>
    /// Makes a backup visible and its files usable for other backups. Files that it reuses from
    /// unfinished backups belong to it afterwards.
    /// </summary>
    Task FinishVersionAsync(DbClient dbClient, long versionId);
    Task<long?> GetFileIdAsync(DbClient dbClient, string fileName, string filePath);
    Task<long> CreateFileAsync(DbClient dbClient, string fileName, string filePath);

    /// <summary>
    /// Returns a matching file of a finished backup.
    /// </summary>
    Task<long?> GetMatchingFileVersionIdAsync(DbClient dbClient, long fileId, double fileSize, DateTime fileDateModified);

    /// <summary>
    /// Returns the results of <see cref="GetFileIdAsync"/> and <see cref="GetMatchingFileVersionIdAsync"/> for
    /// many files, in the same order. The client must keep its connection open or have a transaction.
    /// </summary>
    Task<IReadOnlyList<(long? FileId, long? FileVersionId)>> FindFinishedFilesAsync(
        DbClient dbClient, IReadOnlyList<(string FileName, string FilePath, double FileSize, DateTime FileDateModified)> files);

    /// <summary>
    /// Returns matching files that unfinished backups copied, newest first.
    /// </summary>
    /// <param name="passwordHash">Only returns files encrypted with this password, or files without encryption if empty.</param>
    Task<IReadOnlyList<UnfinishedFile>> GetMatchingUnfinishedFilesAsync(DbClient dbClient, long fileId, double fileSize, DateTime fileDateModified, string passwordHash);
    Task AddFileLinksAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds, long versionId);
    Task<long> AddOrGetFolderIdAsync(DbClient dbClient, string folder);
    Task AddFolderLinkAsync(DbClient dbClient, long folderId, long versionId);
    Task AddFolderJunctionAsync(DbClient dbClient, string junctionPath, string displayName);

    /// <summary>
    /// Adds a file that an unfinished backup copied.
    /// </summary>
    /// <param name="passwordHash">Hash of the password that the file is encrypted with, otherwise empty.</param>
    Task AddFileVersionWithLinkAsync(DbClient dbClient, long fileId, long newVersionId, double fileSize, DateTime fileDateCreated, DateTime fileDateModified, int fileType, string longFileName, string passwordHash);

    /// <summary>
    /// Gives a backup a new date. Its files stay in their folder, so nothing on the medium has to change
    /// together with the database.
    /// </summary>
    Task RenameVersionDateAsync(DbClient dbClient, long versionId, string newVersionDate);

    /// <summary>
    /// New backups only reuse a stored file that is marked as usable.
    /// </summary>
    Task SetFileVersionsUsableAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds, bool usable);
    Task DeleteFileVersionsAsync(DbClient dbClient, IReadOnlyList<long> fileVersionIds);

    /// <summary>
    /// Removes a backup from the list. If files could not be deleted, the backup stays there and contains
    /// only these files.
    /// </summary>
    /// <param name="remainingFileVersionIds">Files that could not be deleted.</param>
    Task DeleteVersionMetadataAsync(DbClient dbClient, long versionId, IReadOnlyList<long> remainingFileVersionIds = null);

    /// <summary>
    /// Deletes the entries of an unfinished backup. If other backups use files in its folder, it stays as a
    /// deleted backup.
    /// </summary>
    Task DeleteUnfinishedVersionAsync(DbClient dbClient, long versionId);

    /// <param name="remainingFileVersionIds">Files that could not be deleted. Their entries are kept.</param>
    Task DeleteSingleFileMetadataAsync(DbClient dbClient, string fileFilter, string pathFilter, IReadOnlyList<int> versionIds = null, IReadOnlyList<long> remainingFileVersionIds = null);
    Task UpdateFileVersionTypeAsync(DbClient dbClient, long fileVersionId, int fileType);
    Task SetVersionStableAsync(string version, bool stable);
    Task UpdateVersionDetailsAsync(long versionId, string title, string description);
}
