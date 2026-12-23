// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;

namespace Brightbits.BSH.Engine.Contracts.Repo;

public interface IVersionQueryRepository
{
    Task<string> GetLastVersionDateAsync(DbClient dbClient);

    /// <summary>
    /// Returns the backups that were started but not finished, newest first. They are hidden from the user.
    /// </summary>
    Task<IReadOnlyList<(long VersionId, string VersionDate)>> GetUnfinishedVersionsAsync(DbClient dbClient);

    /// <summary>
    /// Returns whether a backup contains stored files that another backup does not contain. Without
    /// another backup, returns whether it contains any files.
    /// </summary>
    Task<bool> HasFilesMissingInAsync(DbClient dbClient, long versionId, long? otherVersionId);

    /// <summary>
    /// Returns whether the directory of this backup must be kept, because other backups reuse its files
    /// or have the same date and therefore the same directory.
    /// </summary>
    Task<bool> IsDirectoryUsedByOtherVersionsAsync(DbClient dbClient, long versionId);

    Task<bool> IsVersionDateUsedAsync(DbClient dbClient, string versionDate);

    /// <summary>
    /// Returns whether two backups contain the same stored files and the same empty folders.
    /// </summary>
    Task<bool> HaveSameContentAsync(DbClient dbClient, long versionId, long otherVersionId);

    /// <summary>
    /// Returns whether files were copied for this backup. Otherwise it only links files of
    /// other backups and has no directory on the medium.
    /// </summary>
    Task<bool> HasOwnFilesAsync(DbClient dbClient, long versionId);
    Task<int> CountRestoreFilesByPathAsync(DbClient dbClient, int versionId, string filePath);
    Task<DbDataReader> GetRestoreSingleFileAsync(DbClient dbClient, int versionId, string fileName, string filePath);
    Task<DbDataReader> GetRestoreFilesByPathAsync(DbClient dbClient, int versionId, string filePath);
    Task<DbDataReader> GetRestoreFoldersByPathAsync(DbClient dbClient, int versionId, string filePath);
    DataSet GetFilesToDeleteForVersion(DbClient dbClient, int versionId);

    /// <summary>
    /// Returns files that an earlier job could not delete from the medium. No backup contains them anymore.
    /// The column pathInUse is 1 if another stored file has the same path, which must not be deleted.
    /// </summary>
    DataSet GetLeftoverFiles(DbClient dbClient);
    Task<bool> HasLeftoverFilesAsync(DbClient dbClient);
    Task<DbDataReader> GetOrphanedVersionDatesAsync(DbClient dbClient);
    Task<IReadOnlyList<int>> GetFileIdsForDeleteSingleAsync(DbClient dbClient, string fileFilter, string pathFilter);
    Task<DbDataReader> GetFileVersionsForDeleteSingleAsync(DbClient dbClient, int fileId);
    Task<DbDataReader> GetFileVersionsExclusiveToVersionsForDeleteSingleAsync(DbClient dbClient, int fileId, IReadOnlyList<int> versionIds);
    Task<DbDataReader> GetEditableFilesAsync(DbClient dbClient);

    /// <summary>
    /// Returns the compressed files of all backups that also contain encrypted files.
    /// </summary>
    Task<DbDataReader> GetCompressedFilesOfEncryptedVersionsAsync(DbClient dbClient);
    Task<double> GetTotalBackupFileSizeAsync(DbClient dbClient);
}
