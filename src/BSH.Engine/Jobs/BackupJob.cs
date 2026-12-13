// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Properties;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

/// <summary>
/// Class for the backup task
/// </summary>
public class BackupJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<BackupJob>();

    private readonly HashSet<string> junctionFolders = new();

    private readonly IFileCollectorServiceFactory fileCollectorServiceFactory;
    private readonly IVssClient vssClient;
    private readonly IBackupMutationRepository backupMutationRepository;

    public string Title
    {
        get; set;
    }

    public string Description
    {
        get; set;
    }

    public bool FullBackup
    {
        get; set;
    }

    public string Sources
    {
        get; set;
    }

    public string SourceFolder
    {
        get; set;
    }

    public string Password
    {
        get; set;
    }

    public BackupJob(IStorageProvider storage,
        IDbClientFactory dbClientFactory,
        IQueryManager queryManager,
        IConfigurationManager configurationManager,
        IFileCollectorServiceFactory fileCollectorServiceFactory,
        IVssClient vssClient,
        IVersionQueryRepository versionQueryRepository,
        IBackupMutationRepository backupMutationRepository,
        bool silent = false) : base(storage, dbClientFactory, queryManager, configurationManager, versionQueryRepository, silent)
    {
        ArgumentNullException.ThrowIfNull(fileCollectorServiceFactory);
        ArgumentNullException.ThrowIfNull(vssClient);
        ArgumentNullException.ThrowIfNull(backupMutationRepository);

        this.fileCollectorServiceFactory = fileCollectorServiceFactory;
        this.backupMutationRepository = backupMutationRepository;
        this.vssClient = vssClient;
    }

    /// <summary>
    /// Starts the backup task and copies files from the sources to the backup
    /// device. The method also executes database queries to update and retrieve
    /// details for incremental backups.
    /// </summary>
    /// <param name="token"></param>
    /// <exception cref="DeviceNotReadyException"></exception>
    /// <exception cref="NoSourceFolderSelectedException"></exception>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
    public async Task BackupAsync(CancellationToken token)
    {
        ApplyJobCulture();

        // report status
        _logger.Information("Begin backup", new { Title, FullBackup, Sources, SourceFolder });

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_BACKUP_PREPARE);
        ReportProgress(0, 0);

        // check medium
        if (!await storage.CheckMedium())
        {
            _logger.Error("Backup storage is not ready. Backup will be cancelled.");

            ReportState(JobState.ERROR);
            throw new DeviceNotReadyException();
        }

        // check source
        if (string.IsNullOrEmpty(SourceFolder))
        {
            _logger.Error("Source folder is empty so no files can be backuped.");

            ReportState(JobState.ERROR);
            throw new NoSourceFolderSelectedException();
        }

        // store all folders or just the selection
        var selectedFolders = string.IsNullOrEmpty(Sources) ? SourceFolder.Split('|') : Sources.Split('|');
        var folderList = GetSourceFolders(selectedFolders);

        // Files are stored below the last folder name of their source, so sources
        // sharing that name would overwrite each other (#787).
        if (ReportSourceRootCollisions(folderList))
        {
            return;
        }

        // connect to database
        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            ///
            /// PHASE 1 : Initialization
            ///

            // get last version
            var lastVersionDate = await versionQueryRepository.GetLastVersionDateAsync(dbClient);

            // full backup?
            var fullBackup = string.IsNullOrEmpty(lastVersionDate) || FullBackup;

            // open storage
            storage.Open();

            // get backup version date
            var newVersionDate = FormatVersionDate(DateTime.Now);

            // Persist a marker so the next startup can report an interrupted backup.
            configurationManager.LastVersionDate = newVersionDate;

            // begin with transaction
            dbClient.BeginTransaction();

            // variable for new files
            var newFiles = false;

            var folderListString = string.Join("|", folderList);

            var newVersionId = await backupMutationRepository.CreateVersionAsync(dbClient, newVersionDate, Title, Description, fullBackup, folderListString);

            ///
            /// PHASE 2 : Obtain new files and backup them
            /// 

            // obtain all files
            var files = new List<FileTableRow>();
            var emptyFolder = new List<FolderTableRow>();

            foreach (var folderEntry in folderList)
            {
                var fileCollector = fileCollectorServiceFactory.Create();
                AddExclusionHandlers(fileCollector);

                var filesList = fileCollector.GetLocalFileList(folderEntry, true);
                emptyFolder.AddRange(fileCollector.EmptyFolders);
                files.AddRange(filesList);
            }

            // report progress
            _logger.Information("{NumFiles} files and {NumFolders} folders are collected for backup.", files.Count, emptyFolder.Count);

            var freeSpaceBytes = storage.GetFreeSpace();
            var estimatedBytes = await EstimateRequiredCopyBytesAsync(dbClient, files);
            if (DiskSpacePreflight.IsClearlyInsufficient(freeSpaceBytes, estimatedBytes))
            {
                await AbortForInsufficientDiskSpaceAsync(dbClient, estimatedBytes, freeSpaceBytes);
                return;
            }

            ReportStatus(Resources.STATUS_BACKUP_COPY_SHORT, Resources.STATUS_BACKUP_COPY_TEXT);
            ReportProgress(files.Count, 0);

            // keep system running
            KeepSystemAwake();

            // process empty folders
            await ProcessEmptyFolders(dbClient, newVersionId, emptyFolder);

            // process all files
            var cancel = false;
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                ReportProgress(files.Count, i);

                var isModifiedFile = true;

                try
                {
                    // refresh status
                    ReportFileProgress(file.FileNamePath());

                    // search for database entry
                    var filePath = ToDatabaseFilePath(Path.GetFileName(file.FileRoot), file.FilePath);
                    var fileId = await backupMutationRepository.GetFileIdAsync(dbClient, file.FileName, filePath);
                    file.FileId = fileId?.ToString();

                    if (!fileId.HasValue)
                    {
                        // file does not have an entry
                        fileId = await backupMutationRepository.CreateFileAsync(dbClient, file.FileName, filePath);
                        file.FileId = fileId.ToString();
                    }
                    else
                    {
                        // file was found, so we already have a version of the file
                        if (!FullBackup)
                        {
                            var fileVersionId = await backupMutationRepository.GetMatchingFileVersionIdAsync(dbClient, fileId.Value, file.FileSize, file.FileDateModified);
                            file.FilePackage = fileVersionId?.ToString();

                            if (fileVersionId.HasValue)
                            {
                                // file is the same, so only create a link
                                await backupMutationRepository.AddFileLinkAsync(dbClient, fileVersionId.Value, newVersionId);
                                isModifiedFile = false;
                            }
                        }
                    }

                    // check if we need to backup the file
                    if (isModifiedFile)
                    {
                        // store folder reparse point
                        await SaveJunctionAsync(file, dbClient);

                        // backup file
                        _logger.Debug("Copy file {FileName} to backup device.", file.FileNamePath());

                        if (await CopyFileToDeviceAsync(storage, file, newVersionId, newVersionDate, dbClient))
                        {
                            _logger.Debug("{FileName} backed up successfully.", file.FileNamePath());

                            newFiles = true;
                        }
                    }
                }
                catch (FileNotProcessedException ex)
                {
                    var fileExceptionEntry = AddFileErrorToList(file, ex);
                    _logger.Error(ex.InnerException, "File {FileName} could not be backuped. {Exception}", file.FileNamePath(), fileExceptionEntry);

                    if (ex.RequestCancel)
                    {
                        _logger.Error("Backup job is being cancelled due to permanent storage exception.");
                        cancel = true;

                        await RequestShowErrorInsufficientDiskSpaceAsync();
                    }
                }
                catch (Exception ex)
                {
                    var fileExceptionEntry = AddFileErrorToList(file, ex);
                    _logger.Error(ex.InnerException, "File {FileName} could not be backuped. {Exception}", file.FileNamePath(), fileExceptionEntry);
                }

                // cancellation token requested?
                if (token.IsCancellationRequested || cancel)
                {
                    _logger.Information("Cancellation of backup job requested. Rollback all transfers.");
                    ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_TEXT);
                    RollbackIncompleteVersion(dbClient, newVersionDate);
                    ReportState(JobState.CANCELED);
                    return;
                }
            }

            // report exceptions during job
            if (FileErrorList.Count > 0)
            {
                _logger.Error("{NumFiles} files could not be copied to device.", FileErrorList.Count);

                // can we still write to device?
                if (!storage.CanWriteToStorage())
                {
                    _logger.Error("Cannot write to backup device. Rollback all transfers.");
                    ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_ERROR);
                    RollbackIncompleteVersion(dbClient, newVersionDate);
                    ReportExceptions(FileErrorList);
                    ReportState(JobState.ERROR);
                    return;
                }
            }

            // commit backup
            if (newFiles)
            {
                dbClient.CommitTransaction();
            }
            else
            {
                // no new files, so optimize workload
                dbClient.RollbackTransaction();

                try
                {
                    var lastVersion = await queryManager.GetLastBackupAsync();

                    if (lastVersion != null && storage.RenameDirectory(FormatVersionDate(lastVersion.CreationDate), newVersionDate))
                    {
                        await backupMutationRepository.RenameVersionDateAsync(dbClient, long.Parse(lastVersion.Id), newVersionDate);
                    }
                }
                catch (Exception ex)
                {
                    // don't do anything
                    _logger.Error(ex, "Backup could not be refreshed. New backup will be ignored.");
                }
            }

            // save version infos
            configurationManager.LastBackupDone = newVersionDate;
            configurationManager.LastVersionDate = "";

            BumpStorageVersion();
        }

        // refresh free diskspace
        await UpdateFreeDiskSpaceAsync();

        // close all database connections
        DbClientFactory.ClosePool();

        // store database
        UpdateDatabaseOnStorage();

        // report exceptions during job
        if (FileErrorList.Count > 0)
        {
            ReportExceptions(FileErrorList);
        }

        ReportStatus(Resources.STATUS_BACKUP_FINISHED_SHORT, Resources.STATUS_BACKUP_FINISHED_TEXT);
        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);

        _logger.Information("Backup job finished.");
    }

    /// <summary>
    /// Reports source folders that would share a stored root and stops the backup
    /// before anything is written.
    /// </summary>
    /// <returns>True when the backup must not run.</returns>
    private bool ReportSourceRootCollisions(List<string> folderList)
    {
        var collisions = SourceRoot.FindCollisions(folderList);
        if (collisions.Count == 0)
        {
            return false;
        }

        foreach (var folders in collisions)
        {
            var storedRoot = SourceRoot.GetStoredRootName(folders[0]);
            _logger.Error("Backup cancelled because the source folders {Folders} share the stored root {StoredRoot}.", folders, storedRoot);

            var exception = new SourceRootCollisionException(storedRoot, folders);
            foreach (var folder in folders)
            {
                AddFileErrorToList(new FileTableRow { FileRoot = folder, FilePath = "", FileName = "" }, exception);
            }
        }

        ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_ERROR);
        ReportExceptions(FileErrorList);
        ReportState(JobState.ERROR);
        return true;
    }

    private async Task AbortForInsufficientDiskSpaceAsync(
        DbClient dbClient,
        long estimatedBytes,
        long freeSpaceBytes)
    {
        _logger.Error(
            "Insufficient free space on backup device before copy. Estimated need ~{EstimatedBytes} bytes, available {FreeSpaceBytes} bytes. Aborting.",
            estimatedBytes,
            freeSpaceBytes);

        ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_ERROR);
        await RequestShowErrorInsufficientDiskSpaceAsync();
        dbClient.RollbackTransaction();
        configurationManager.LastVersionDate = "";
        ReportState(JobState.ERROR);
    }

    /// <summary>
    /// Estimates bytes that will be written for this backup. Incremental runs only
    /// count files without a matching existing version; unchanged files are link-only.
    /// </summary>
    private async Task<long> EstimateRequiredCopyBytesAsync(DbClient dbClient, List<FileTableRow> files)
    {
        if (FullBackup)
        {
            return DiskSpacePreflight.EstimateRequiredBytes(files.Select(file => file.FileSize));
        }

        var copyCandidates = new List<(double FileSize, bool HasMatchingVersion)>(files.Count);
        foreach (var file in files)
        {
            var filePath = ToDatabaseFilePath(Path.GetFileName(file.FileRoot), file.FilePath);
            var fileId = await backupMutationRepository.GetFileIdAsync(dbClient, file.FileName, filePath);
            if (!fileId.HasValue)
            {
                copyCandidates.Add((file.FileSize, HasMatchingVersion: false));
                continue;
            }

            var fileVersionId = await backupMutationRepository.GetMatchingFileVersionIdAsync(
                dbClient,
                fileId.Value,
                file.FileSize,
                file.FileDateModified);
            copyCandidates.Add((file.FileSize, HasMatchingVersion: fileVersionId.HasValue));
        }

        return DiskSpacePreflight.EstimateRequiredCopyBytes(fullBackup: false, copyCandidates);
    }

    private void RollbackIncompleteVersion(DbClient dbClient, string versionDate)
    {
        var directoryDeleted = storage.DeleteDirectory(versionDate);
        dbClient.RollbackTransaction();
        if (directoryDeleted)
        {
            configurationManager.LastVersionDate = "";
        }
    }

    private async Task ProcessEmptyFolders(DbClient dbClient, long newVersionId, List<FolderTableRow> emptyFolder)
    {
        foreach (var folder in emptyFolder)
        {
            // backup folder
            var folderPath = ToDatabaseFilePath(Path.GetFileName(folder.RootPath), IOUtils.GetRelativeFolder(folder.Folder, folder.RootPath));
            var folderId = await backupMutationRepository.AddOrGetFolderIdAsync(dbClient, folderPath);
            await backupMutationRepository.AddFolderLinkAsync(dbClient, folderId, newVersionId);
        }
    }

    private void AddExclusionHandlers(IFileCollectorService fileCollector)
    {
        fileCollector.FileExclusionHandlers.Add(new DatabaseFileExclusion());
        fileCollector.FileExclusionHandlers.Add(new PathFileExclusion(configurationManager));
        fileCollector.FileExclusionHandlers.Add(new TypeFileExclusion(configurationManager));
        fileCollector.FileExclusionHandlers.Add(new SizeFileExclusion(configurationManager));
        fileCollector.FileExclusionHandlers.Add(new MaskFileExclusion(configurationManager));
        fileCollector.FileExclusionHandlers.Add(new NameFileExclusion(configurationManager));

        fileCollector.FolderExclusionHandlers.Add(new PathFolderExclusion(configurationManager));
        fileCollector.FolderExclusionHandlers.Add(new MaskFolderExclusion(configurationManager));
        fileCollector.FolderExclusionHandlers.Add(new ReparsePointFolderExclusion());
        fileCollector.FolderExclusionHandlers.Add(new SystemFolderExclusion(configurationManager));
        fileCollector.FolderExclusionHandlers.Add(new TemporaryFolderExclusion());
    }

    /// <summary>
    /// Retrieve all folders that should be backupped.
    /// </summary>
    /// <param name="selectedFolders">List of source folders.</param>
    /// <returns></returns>
    private List<string> GetSourceFolders(string[] selectedFolders)
    {
        var folderList = new List<string>();
        IFolderExclusion[] driveRootExclusions =
        [
            new ReparsePointFolderExclusion(),
            new SystemFolderExclusion(configurationManager),
            new TemporaryFolderExclusion()
        ];

        foreach (var folder in selectedFolders)
        {
            if (!SourceRoot.IsDriveRoot(folder))
            {
                // single folder
                folderList.Add(folder);
                continue;
            }

            // entire drive
            foreach (var subFolder in Directory.GetDirectories(folder))
            {
                try
                {
                    var folderInfo = new DirectoryInfo(subFolder);
                    if (driveRootExclusions.Any(exclusion => exclusion.IsFolderFiltered(folder, folderInfo)))
                    {
                        continue;
                    }

                    folderList.Add(subFolder);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Could not obtain directory information for {Dir}; directory will be ignored.", subFolder);
                }
            }
        }

        return folderList;
    }

    /// <summary>
    /// Stores the information that a folder junction is present for the
    /// backuped folder in the database.
    /// </summary>
    /// <param name="file"></param>
    /// <param name="dbClient"></param>
    private async Task SaveJunctionAsync(FileTableRow file, DbClient dbClient)
    {
        var path = Path.GetDirectoryName(file.FileNamePath());
        if (!junctionFolders.Add(path))
        {
            return;
        }

        // get display name
        var displayName = Win32Stuff.GetDisplayName(path);

        if (!string.IsNullOrEmpty(displayName) && Path.GetFileName(path) != displayName)
        {
            path = Path.GetFileName(file.FileRoot) + path.Replace(file.FileRoot, "", StringComparison.OrdinalIgnoreCase);
            await backupMutationRepository.AddFolderJunctionAsync(dbClient, path, displayName);
        }
    }

    /// <summary>
    /// Copies a single file from the local source to the backup device via the
    /// StorageManager. A locked file is retried once from a volume shadow copy.
    /// The retry keeps the compression and encryption chosen for the backup.
    /// </summary>
    /// <param name="storage"></param>
    /// <param name="file"></param>
    /// <param name="newVersionId"></param>
    /// <param name="newVersionDate"></param>
    /// <param name="dbClient"></param>
    /// <param name="isRetry">True after the first attempt failed. A further failure is reported and not retried.</param>
    /// <param name="useVss">True to read the file from a volume shadow copy.</param>
    /// <returns></returns>
    /// <exception cref="FileNotProcessedException"></exception>
    private async Task<bool> CopyFileToDeviceAsync(IStorageProvider storage, FileTableRow file, long newVersionId, string newVersionDate, DbClient dbClient, bool isRetry = false, bool useVss = false)
    {
        var localFileName = file.FileNamePath();
        var remoteFileName = Path.Combine(newVersionDate, Path.GetFileName(file.FileRoot), file.FilePath, file.FileName);
        var longFileName = "";

        if (useVss)
        {
            localFileName = PrepareVssTempFile(localFileName, file);
        }

        // Protection follows configuration on every attempt, including the shadow-copy retry.
        var compress = ShouldCompress(file);
        var encrypt = ShouldEncrypt(file);
        remoteFileName = EnsureSupportedRemotePath(storage, remoteFileName, localFileName, file, newVersionDate, compress, encrypt, out longFileName);

        bool result;
        try
        {
            result = CopyFileToStorage(storage, localFileName, remoteFileName, compress, encrypt);
        }
        catch (IOException ex)
        {
            _logger.Warning(ex, "Could not copy file {LocalFileName} due to IO error.", localFileName);

            // file does not exist anymore?
            if (ex is DirectoryNotFoundException or FileNotFoundException)
            {
                throw new FileNotProcessedException(ex);
            }

            // second attempt? or via VSS
            if (isRetry || useVss)
            {
                throw new FileNotProcessedException(ex);
            }

            // special exception --> stop backup
            if (Win32Stuff.IsDiskFull(ex))
            {
                throw new FileNotProcessedException(ex, true);
            }

            return await RetryCopyFromShadowAsync(storage, file, newVersionId, newVersionDate, dbClient);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not copy file {LocalFileName} via regular file copy.", localFileName);

            // already second attempt or other non-fixable error
            if (isRetry || useVss)
            {
                throw new FileNotProcessedException(ex);
            }

            return await RetryCopyFromShadowAsync(storage, file, newVersionId, newVersionDate, dbClient);
        }
        finally
        {
            // The shadow file is a plaintext copy. Remove it unless it aliases the source.
            if (!string.Equals(localFileName, file.FileNamePath(), StringComparison.OrdinalIgnoreCase))
            {
                DeleteVssTempFile(localFileName, useVss);
            }
        }

        // backup successful?
        if (!result)
        {
            throw new FileNotProcessedException();
        }

        // add database entry
        await AddFileVersionDatabaseEntryAsync(dbClient, file, newVersionId, longFileName, compress, encrypt);

        return true;
    }

    /// <summary>
    /// Retries the copy from a volume shadow copy without changing compression or encryption.
    /// </summary>
    private Task<bool> RetryCopyFromShadowAsync(IStorageProvider storage, FileTableRow file, long newVersionId, string newVersionDate, DbClient dbClient)
    {
        return CopyFileToDeviceAsync(storage, file, newVersionId, newVersionDate, dbClient, isRetry: true, useVss: true);
    }

    private string PrepareVssTempFile(string localFileName, FileTableRow file)
    {
        try
        {
            _logger.Information("File {FileName} will be attempted to backup via Volume Shadow Copy Service.", localFileName);

            var vssTempFile = Path.Combine(Path.GetTempPath(), file.FileName);
            if (vssClient.CopyFile(localFileName, vssTempFile) && File.Exists(vssTempFile))
            {
                return vssTempFile;
            }

            TryDeleteFile(vssTempFile);
            _logger.Warning("File {FileName} could not be copied via Volume Shadow Copy Service.", localFileName);
            throw new FileNotProcessedException();
        }
        catch (Exception ex)
        {
            throw new FileNotProcessedException(ex);
        }
    }

    private bool ShouldCompress(FileTableRow file)
    {
        if (configurationManager.Compression != 1)
        {
            return false;
        }

        var fileExt = Path.GetExtension(file.FileNamePath()).ToLower(CultureInfo.InvariantCulture);
        if (CompressionUtils.IsCompressedFile(fileExt) || file.FileSize < 4 * 8)
        {
            return false;
        }

        if (string.IsNullOrEmpty(fileExt))
        {
            return true;
        }

        var excludedExtensions = new HashSet<string>(
            configurationManager.ExcludeCompression.Split('|', StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);
        return !excludedExtensions.Contains(fileExt);
    }

    private bool ShouldEncrypt(FileTableRow file)
    {
        return configurationManager.Encrypt == 1 && file.FileSize > 0;
    }

    private static string EnsureSupportedRemotePath(
        IStorageProvider storage,
        string remoteFileName,
        string localFileName,
        FileTableRow file,
        string newVersionDate,
        bool compress,
        bool encrypt,
        out string longFileName)
    {
        longFileName = "";
        if (!storage.IsPathTooLong(remoteFileName, compress, encrypt))
        {
            return remoteFileName;
        }

        longFileName = Guid.NewGuid() + Path.GetExtension(localFileName);
        _logger.Debug("{FileName} path is too long to be copied, it will be renamed instead to {LongFile}.", file.FileNamePath(), longFileName);
        return StoragePath.BuildLongFilePath(newVersionDate, longFileName);
    }

    private bool CopyFileToStorage(IStorageProvider storage, string localFileName, string remoteFileName, bool compress, bool encrypt)
    {
        if (compress)
        {
            return storage.CopyFileToStorageCompressed(localFileName, remoteFileName);
        }

        if (encrypt)
        {
            return storage.CopyFileToStorageEncrypted(localFileName, remoteFileName, Password);
        }

        return storage.CopyFileToStorage(localFileName, remoteFileName);
    }

    private static void DeleteVssTempFile(string localFileName, bool useVss)
    {
        if (!useVss || !localFileName.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        TryDeleteFile(localFileName);
    }

    private static void TryDeleteFile(string fileName)
    {
        try
        {
            File.Delete(fileName);
        }
        catch
        {
            // not critical
        }
    }

    /// <summary>
    /// Builds the backslash-qualified database path for a file or folder
    /// (e.g. "\C\Documents\").
    /// </summary>
    private static string ToDatabaseFilePath(string rootName, string relativePath)
    {
        return "\\" + Path.Combine(rootName, relativePath) + "\\";
    }

    /// <summary>
    /// Adds a new file version to the database.
    /// </summary>
    /// <param name="dbClient"></param>
    /// <param name="file"></param>
    /// <param name="newVersionId"></param>
    /// <param name="longFileName"></param>
    /// <param name="compress"></param>
    /// <param name="encrypt"></param>
    private async Task AddFileVersionDatabaseEntryAsync(DbClient dbClient, FileTableRow file, long newVersionId, string longFileName, bool compress, bool encrypt)
    {
        // correct path
        if (!file.FilePath.EndsWith("\\", StringComparison.OrdinalIgnoreCase))
        {
            file.FilePath += "\\";
        }

        var isLocalStorage = storage.Kind == StorageProviderKind.LocalFileSystem;
        FileTypeKind fileType;
        if (encrypt)
        {
            fileType = isLocalStorage ? FileTypeKind.Encrypted : FileTypeKind.StoredEncrypted;
        }
        else if (compress)
        {
            fileType = isLocalStorage ? FileTypeKind.Compressed : FileTypeKind.StoredCompressed;
        }
        else
        {
            fileType = isLocalStorage ? FileTypeKind.RegularCopy : FileTypeKind.StoredCopy;
        }

        if (!long.TryParse(file.FileId, out var fileId))
        {
            throw new InvalidOperationException("File id must be available before file version metadata can be stored.");
        }

        await backupMutationRepository.AddFileVersionWithLinkAsync(
            dbClient,
            fileId,
            newVersionId,
            file.FileSize,
            file.FileDateCreated,
            file.FileDateModified,
            (int)fileType,
            longFileName);
    }
}
