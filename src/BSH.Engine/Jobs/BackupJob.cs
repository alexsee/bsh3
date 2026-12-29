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
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

public class BackupJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<BackupJob>();

    private readonly HashSet<string> junctionFolders = new();

    // Read together when the job is created. A later change applies to the next backup.
    private readonly bool encryptFiles;
    private readonly string passwordVerifier;
    private readonly bool compressFiles;
    private readonly HashSet<string> uncompressedExtensions;
    private readonly List<IFileExclusion> fileExclusions;
    private readonly List<IFolderExclusion> folderExclusions;

    private EncryptionKey encryptionKey;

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

    /// <summary>
    /// How long a copied file waits before its database entry is saved.
    /// </summary>
    public TimeSpan ProgressDelay
    {
        get; set;
    } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Returns the local time that dates a new backup.
    /// </summary>
    public Func<DateTime> Clock
    {
        get; set;
    } = () => DateTime.Now;

    /// <summary>
    /// Tells a stop of the application or the backup system from a cancellation by the user. The
    /// copied files are kept for the next backup if this token is cancelled too.
    /// </summary>
    public CancellationToken InterruptToken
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

        // A file is stored in one form only, and encryption comes first.
        encryptFiles = configurationManager.Encrypt == 1;
        passwordVerifier = configurationManager.EncryptPassVerifier;
        compressFiles = !encryptFiles && configurationManager.Compression == 1;
        uncompressedExtensions = new HashSet<string>(
            ExclusionSetting.Split(configurationManager.ExcludeCompression),
            StringComparer.OrdinalIgnoreCase);
        fileExclusions = CreateFileExclusions();
        folderExclusions = SourceFolders.CreateExclusions(configurationManager);
    }

    public async Task BackupAsync(CancellationToken token)
    {
        ApplyJobCulture();

        _logger.Information("Begin backup. Full backup: {FullBackup}", FullBackup);

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_BACKUP_PREPARE);
        ReportProgress(0, 0);

        if (!await storage.CheckMedium())
        {
            _logger.Error("Backup storage is not ready. Backup will be cancelled.");

            ReportState(JobState.ERROR);
            throw new DeviceNotReadyException();
        }

        if (string.IsNullOrEmpty(SourceFolder))
        {
            _logger.Error("Source folder is empty so no files can be backuped.");

            ReportState(JobState.ERROR);
            throw new NoSourceFolderSelectedException();
        }

        var selectedFolders = string.IsNullOrEmpty(Sources) ? SourceFolder.Split('|') : Sources.Split('|');
        var folderList = SourceFolders.Expand(selectedFolders, folderExclusions);

        // Files are stored below the last folder name of their source, so sources
        // sharing that name would overwrite each other (#787).
        if (ReportSourceRootCollisions(folderList))
        {
            return;
        }

        if (encryptFiles)
        {
            encryptionKey = CreateEncryptionKey();
        }

        var savedWithFileErrors = false;

        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            dbClient.KeepConnectionOpen();

            var lastVersionDate = await versionQueryRepository.GetLastVersionDateAsync(dbClient);

            var fullBackup = string.IsNullOrEmpty(lastVersionDate) || FullBackup;

            storage.Open();

            var newVersionDate = await GetUnusedVersionDateAsync(dbClient);

            // Persist a marker so the next startup can report an interrupted backup.
            configurationManager.LastVersionDate = newVersionDate;

            var folderListString = string.Join("|", folderList);

            var files = new List<FileTableRow>();
            var emptyFolder = new List<FolderTableRow>();
            var sourceUnreadable = false;

            foreach (var folderEntry in folderList)
            {
                var fileCollector = fileCollectorServiceFactory.Create();
                fileCollector.FileExclusionHandlers.AddRange(fileExclusions);
                fileCollector.FolderExclusionHandlers.AddRange(folderExclusions);

                var filesList = fileCollector.GetLocalFileList(folderEntry);
                emptyFolder.AddRange(fileCollector.EmptyFolders);
                files.AddRange(filesList);

                foreach (var unreadable in fileCollector.UnreadableFolders)
                {
                    AddFileErrorToList(unreadable.File, unreadable.Exception);
                    sourceUnreadable |= string.IsNullOrEmpty(unreadable.File.FilePath);
                }
            }

            _logger.Information("{NumFiles} files and {NumFolders} folders are collected for backup.", files.Count, emptyFolder.Count);

            var unfinishedBackups = new UnfinishedBackups(
                dbClient, storage, versionQueryRepository, backupMutationRepository, DeleteFileFromDevice);

            var freeSpaceBytes = storage.GetFreeSpace();
            var finishedMatches = new long?[files.Count];
            var estimatedBytes = await EstimateRequiredCopyBytesAsync(dbClient, files, finishedMatches);
            if (DiskSpacePreflight.IsClearlyInsufficient(freeSpaceBytes, estimatedBytes)
                && (await versionQueryRepository.GetUnfinishedVersionsAsync(dbClient)).Count > 0)
            {
                // The user cannot see or delete these files, so they must not block new backups.
                await unfinishedBackups.RemoveAllAsync();
                freeSpaceBytes = storage.GetFreeSpace();
                estimatedBytes = await EstimateRequiredCopyBytesAsync(dbClient, files, finishedMatches);
            }

            if (DiskSpacePreflight.IsClearlyInsufficient(freeSpaceBytes, estimatedBytes))
            {
                await AbortForInsufficientDiskSpaceAsync(estimatedBytes, freeSpaceBytes);
                return;
            }

            ReportStatus(Resources.STATUS_BACKUP_COPY_SHORT, Resources.STATUS_BACKUP_COPY_TEXT);
            ReportProgress(files.Count, 0);

            KeepSystemAwake();

            dbClient.BeginTransaction();
            var newVersionId = await backupMutationRepository.CreateVersionAsync(dbClient, newVersionDate, Title, Description, fullBackup, folderListString);
            await ProcessEmptyFolders(dbClient, newVersionId, emptyFolder);
            dbClient.CommitTransaction();

            var progress = new BackupProgress(dbClient, ProgressDelay);

            // Links to stored files are saved only when the backup finishes. A hidden backup must not
            // keep files alive that the user deletes in the meantime.
            var reusedFileVersionIds = new List<long>();

            var cancel = false;
            var mediumLost = false;
            var checkedErrors = 0;
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                ReportProgress(files.Count, i);

                try
                {
                    ReportFileProgress(file.FileNamePath());

                    // The files of finished backups do not change while this backup runs, so the match of the
                    // estimate is still valid. Every other result can change when this loop saves files.
                    long? fileId = null;
                    var storedFileVersionId = finishedMatches[i];
                    if (storedFileVersionId == null)
                    {
                        fileId = await backupMutationRepository.GetFileIdAsync(dbClient, file.FileName, GetDatabaseFilePath(file));
                        storedFileVersionId = await FindFinishedFileAsync(dbClient, fileId, file)
                            ?? await FindUnfinishedFileAsync(dbClient, fileId, file, checkMedium: true);
                    }

                    if (storedFileVersionId is { } fileVersionId)
                    {
                        reusedFileVersionIds.Add(fileVersionId);
                    }
                    else
                    {
                        SaveJunction(file, dbClient, progress);

                        _logger.Debug("Copy file {FileName} to backup device.", file.FileNamePath());

                        await CopyFileToDeviceAsync(file, fileId, newVersionId, newVersionDate, dbClient, progress);
                        _logger.Debug("{FileName} backed up successfully.", file.FileNamePath());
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

                        // On FTP only the local temporary folder can raise this error, and deleting
                        // backups would not help. The estimate was too low, so the need is unknown.
                        if (storage.Kind == StorageProviderKind.LocalFileSystem)
                        {
                            ReportInsufficientDiskSpace(0);
                        }

                        await RequestShowErrorInsufficientDiskSpaceAsync();
                    }
                }
                catch (Exception ex)
                {
                    var fileExceptionEntry = AddFileErrorToList(file, ex);
                    _logger.Error(ex.InnerException, "File {FileName} could not be backuped. {Exception}", file.FileNamePath(), fileExceptionEntry);
                }

                if (InterruptToken.IsCancellationRequested && !cancel)
                {
                    _logger.Information("Backup job is interrupted. The next backup reuses the copied files.");
                    ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_TEXT);
                    // The medium may be disconnected right now, so recent files may not be on the disk yet.
                    await progress.SaveSettledAsync();
                    configurationManager.LastVersionDate = "";
                    ReportState(JobState.CANCELED);
                    return;
                }

                if (token.IsCancellationRequested || cancel)
                {
                    _logger.Information("Cancellation of backup job requested. Rollback all transfers.");
                    ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_TEXT);
                    if (await unfinishedBackups.RemoveAllAsync())
                    {
                        configurationManager.LastVersionDate = "";
                    }

                    ReportState(JobState.CANCELED);
                    return;
                }

                if (FileErrorList.Count > checkedErrors)
                {
                    checkedErrors = FileErrorList.Count;
                    if (storage.Kind == StorageProviderKind.LocalFileSystem && !storage.CanWriteToStorage())
                    {
                        // Windows may not have written the last files before the medium was removed, so
                        // their entries must not be saved, even if the medium comes back.
                        mediumLost = true;
                        break;
                    }
                }

                await progress.SaveDueAsync();
            }

            if (!mediumLost)
            {
                progress.FlushRecent();
            }

            if (FileErrorList.Count > 0)
            {
                _logger.Error("{NumFiles} files could not be copied to device.", FileErrorList.Count);

                if (mediumLost || !storage.CanWriteToStorage())
                {
                    // The medium was probably removed. The next backup reuses the files that are saved so far.
                    _logger.Error("Cannot write to backup device. The backup is interrupted.");
                    ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_ERROR);
                    ReportExceptions(FileErrorList);
                    ReportState(JobState.ERROR);
                    return;
                }
            }

            await progress.SaveAllAsync();
            var lastVersion = await queryManager.GetLastBackupAsync();

            dbClient.BeginTransaction();
            await backupMutationRepository.AddFileLinksAsync(dbClient, reusedFileVersionIds, newVersionId);

            // This includes reused files that an unfinished backup copied.
            var newFiles = await versionQueryRepository.HasFilesMissingInAsync(
                dbClient, newVersionId, lastVersion == null ? null : long.Parse(lastVersion.Id));

            if (sourceUnreadable && !newFiles)
            {
                dbClient.RollbackTransaction();

                // Refreshing the last backup would present it as current although a source was not checked.
                _logger.Error("Backup failed because a source folder could not be read and there is nothing else to store.");
                await unfinishedBackups.RemoveAsync(newVersionId, newVersionDate);
                configurationManager.LastVersionDate = "";
                ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_ERROR);
                ReportExceptions(FileErrorList);
                ReportState(JobState.ERROR);
                return;
            }

            if (newFiles || await IsContentChangedAsync(dbClient, newVersionId, lastVersion, selectedFolders, folderList, files))
            {
                await backupMutationRepository.FinishVersionAsync(dbClient, newVersionId);
                dbClient.CommitTransaction();

                // Without a whole source, this backup cannot stand in for older ones.
                savedWithFileErrors = FileErrorList.Count > 0 && !sourceUnreadable;
            }
            else
            {
                dbClient.RollbackTransaction();

                // The last backup is still up to date, so only its date changes. It must not get
                // the date of a backup that a later job still has to remove.
                if (await unfinishedBackups.RemoveAsync(newVersionId, newVersionDate))
                {
                    await RefreshVersionAsync(dbClient, lastVersion, newVersionDate);
                }
            }

            // Files of a source that could not be read are still useful for the next backup.
            if (!sourceUnreadable)
            {
                await unfinishedBackups.RemoveAllAsync();
            }

            configurationManager.LastBackupDone = newVersionDate;
            configurationManager.LastVersionDate = "";

            BumpStorageVersion();
        }

        await UpdateFreeDiskSpaceAsync();

        DbClientFactory.ClosePool();

        UpdateDatabaseOnStorage();

        if (savedWithFileErrors)
        {
            ReportSavedWithFileErrors();
        }

        if (FileErrorList.Count > 0)
        {
            ReportExceptions(FileErrorList);
        }

        ReportStatus(Resources.STATUS_BACKUP_FINISHED_SHORT, Resources.STATUS_BACKUP_FINISHED_TEXT);
        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);

        _logger.Information("Backup job finished.");
    }

    /// <summary>
    /// Returns whether a backup without copied files still differs from the last one, for example
    /// because files were deleted from the source.
    /// </summary>
    private async Task<bool> IsContentChangedAsync(DbClient dbClient, long newVersionId, VersionDetails lastVersion,
        IEnumerable<string> sources, IReadOnlyCollection<string> folderList, IReadOnlyCollection<FileTableRow> files)
    {
        // A file that could not be read would look like a deleted one. A source without any files
        // is more likely a missing drive, and retention would later remove the good backups.
        if (lastVersion == null || files.Count == 0 || FileErrorList.Count > 0)
        {
            return false;
        }

        var emptiedRoots = await GetEmptiedRootsAsync(dbClient, lastVersion, sources, folderList, files);
        return !await versionQueryRepository.HaveSameContentAsync(dbClient, newVersionId, long.Parse(lastVersion.Id), emptiedRoots);
    }

    /// <summary>
    /// Returns the stored roots of all sources that have no files now, but had some in the last backup.
    /// </summary>
    private async Task<List<string>> GetEmptiedRootsAsync(DbClient dbClient, VersionDetails lastVersion,
        IEnumerable<string> sources, IReadOnlyCollection<string> folderList, IEnumerable<FileTableRow> files)
    {
        var rootsWithFiles = files
            .Select(file => SourceRoot.GetStoredRootName(file.FileRoot))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lastFolders = (lastVersion.Sources ?? "").Split('|');
        var emptiedRoots = new List<string>();

        foreach (var source in sources)
        {
            if (SourceRoot.GetStoredRootNames(source, folderList).Any(rootsWithFiles.Contains))
            {
                continue;
            }

            var lastRoots = SourceRoot.GetStoredRootNames(source, lastFolders);
            foreach (var root in lastRoots)
            {
                if (await versionQueryRepository.CountRestoreFilesByPathAsync(dbClient, int.Parse(lastVersion.Id), root) > 0)
                {
                    _logger.Warning("Source {Source} has no files anymore. Its missing files do not count as deleted.", source);
                    emptiedRoots.AddRange(lastRoots);
                    break;
                }
            }
        }

        return emptiedRoots;
    }

    private async Task RefreshVersionAsync(DbClient dbClient, VersionDetails version, string newVersionDate)
    {
        if (version == null)
        {
            return;
        }

        try
        {
            // Only the database changes, so a stop at any point leaves the backup usable.
            dbClient.BeginTransaction();
            await backupMutationRepository.RenameVersionDateAsync(dbClient, long.Parse(version.Id), newVersionDate);
            dbClient.CommitTransaction();
        }
        catch (Exception ex)
        {
            dbClient.RollbackTransaction();
            _logger.Error(ex, "Backup could not be refreshed. New backup will be ignored.");
        }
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

    private async Task AbortForInsufficientDiskSpaceAsync(long estimatedBytes, long freeSpaceBytes)
    {
        _logger.Error(
            "Insufficient free space on backup device before copy. Estimated need ~{EstimatedBytes} bytes, available {FreeSpaceBytes} bytes. Aborting.",
            estimatedBytes,
            freeSpaceBytes);

        // The error shows this value, and the one saved by the last job can be outdated.
        configurationManager.FreeSpace = freeSpaceBytes.ToString(CultureInfo.InvariantCulture);
        ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_ERROR);
        ReportInsufficientDiskSpace(estimatedBytes);
        await RequestShowErrorInsufficientDiskSpaceAsync();
        configurationManager.LastVersionDate = "";
        ReportState(JobState.ERROR);
    }

    /// <summary>
    /// Estimates bytes that will be written for this backup. Incremental runs only
    /// count files without a matching existing version; unchanged files are link-only.
    /// </summary>
    /// <param name="finishedMatches">
    /// Receives the reusable file of a finished backup for each entry of <paramref name="files"/>, or null.
    /// </param>
    private async Task<long> EstimateRequiredCopyBytesAsync(DbClient dbClient, List<FileTableRow> files, long?[] finishedMatches)
    {
        var matches = await backupMutationRepository.FindFinishedFilesAsync(
            dbClient,
            files.ConvertAll(file => (file.FileName, GetDatabaseFilePath(file), file.FileSize, file.FileDateModified)));

        var sizesToCopy = new List<double>();
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var (fileId, finishedMatch) = matches[i];
            finishedMatches[i] = FullBackup ? null : finishedMatch;
            if (finishedMatches[i] == null
                && await FindUnfinishedFileAsync(dbClient, fileId, file, checkMedium: false) == null)
            {
                sizesToCopy.Add(file.FileSize);
            }
        }

        return DiskSpacePreflight.EstimateRequiredBytes(sizesToCopy);
    }

    /// <summary>
    /// Returns the file of a finished backup that can be reused instead of copying the file again.
    /// A full backup only reuses files that an unfinished backup already copied.
    /// </summary>
    private async Task<long?> FindFinishedFileAsync(DbClient dbClient, long? fileId, FileTableRow file)
    {
        if (!fileId.HasValue || FullBackup)
        {
            return null;
        }

        return await backupMutationRepository.GetMatchingFileVersionIdAsync(dbClient, fileId.Value, file.FileSize, file.FileDateModified);
    }

    /// <summary>
    /// Returns the file that an unfinished backup already copied and that can be reused.
    /// </summary>
    /// <param name="checkMedium">
    /// Checks files of unfinished backups on the medium. The user cannot see these backups and may have
    /// deleted their folder, changed the medium, or unplugged it before all data was written.
    /// </param>
    private async Task<long?> FindUnfinishedFileAsync(DbClient dbClient, long? fileId, FileTableRow file, bool checkMedium)
    {
        if (!fileId.HasValue)
        {
            return null;
        }

        var candidates = await backupMutationRepository.GetMatchingUnfinishedFilesAsync(
            dbClient, fileId.Value, file.FileSize, file.FileDateModified, GetKeyId(file));
        foreach (var candidate in candidates)
        {
            if (!checkMedium || IsCompleteOnMedium(candidate, file))
            {
                return candidate.FileVersionId;
            }
        }

        return null;
    }

    private bool IsCompleteOnMedium(UnfinishedFile storedFile, FileTableRow file)
    {
        try
        {
            var remoteFile = StoragePath.BuildRemoteFilePath(
                storedFile.Folder, GetDatabaseFilePath(file), file.FileName, storedFile.LongFileName);
            if (StoragePath.IsStoredCompletely(storage, storedFile.FileType, remoteFile, (long)file.FileSize))
            {
                return true;
            }

            _logger.Warning("File {FileName} of an unfinished backup is missing or incomplete and is copied again.", file.FileNamePath());
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "File {FileName} of an unfinished backup could not be checked and is copied again.", file.FileNamePath());
        }

        return false;
    }

    /// <summary>
    /// Returns the key that encrypts all files of this backup. Deriving it is slow, so this happens only once.
    /// </summary>
    private EncryptionKey CreateEncryptionKey()
    {
        if (string.IsNullOrEmpty(passwordVerifier))
        {
            // The password was checked, but the verifier could not be saved yet. Every file names its own salt.
            return EncryptionKey.Create(Password ?? "");
        }

        return BackupPassword.FindKey(passwordVerifier, Password ?? "") ?? throw new PasswordRequiredException();
    }

    /// <summary>
    /// Returns the ID of the key that the file is encrypted with in this backup, or an empty string.
    /// </summary>
    private string GetKeyId(FileTableRow file) => ShouldEncrypt(file) ? encryptionKey.Id : "";

    /// <summary>
    /// Returns the current time as version date. The date names the folder on the medium, so it is
    /// moved forward if another backup or a folder with stored files already uses it.
    /// </summary>
    private async Task<string> GetUnusedVersionDateAsync(DbClient dbClient)
    {
        var date = Clock();
        while (await versionQueryRepository.IsVersionDateUsedAsync(dbClient, FormatVersionDate(date)))
        {
            date = date.AddSeconds(1);
        }

        return FormatVersionDate(date);
    }

    private async Task ProcessEmptyFolders(DbClient dbClient, long newVersionId, List<FolderTableRow> emptyFolder)
    {
        foreach (var folder in emptyFolder)
        {
            var folderPath = ToDatabaseFilePath(Path.GetFileName(folder.RootPath), IOUtils.GetRelativeFolder(folder.Folder, folder.RootPath));
            var folderId = await backupMutationRepository.AddOrGetFolderIdAsync(dbClient, folderPath);
            await backupMutationRepository.AddFolderLinkAsync(dbClient, folderId, newVersionId);
        }
    }

    private List<IFileExclusion> CreateFileExclusions() =>
    [
        new DatabaseFileExclusion(),
        new PathFileExclusion(configurationManager),
        new TypeFileExclusion(configurationManager),
        new SizeFileExclusion(configurationManager),
        new MaskFileExclusion(configurationManager),
        new NameFileExclusion(configurationManager)
    ];

    private void SaveJunction(FileTableRow file, DbClient dbClient, BackupProgress progress)
    {
        var path = Path.GetDirectoryName(file.FileNamePath());
        if (!junctionFolders.Add(path))
        {
            return;
        }

        if (!Win32Stuff.DirectoryMayHaveAlternateDisplayName(path))
        {
            return;
        }

        var displayName = Win32Stuff.GetDisplayName(path);

        if (!string.IsNullOrEmpty(displayName) && Path.GetFileName(path) != displayName)
        {
            path = Path.GetFileName(file.FileRoot) + path.Replace(file.FileRoot, "", StringComparison.OrdinalIgnoreCase);
            progress.Add(() => backupMutationRepository.AddFolderJunctionAsync(dbClient, path, displayName));
        }
    }

    /// <summary>
    /// Copies a single file from the local source to the backup device. A locked file is
    /// retried once from a volume shadow copy. The retry keeps the compression and encryption chosen for
    /// the backup.
    /// </summary>
    /// <param name="firstError">
    /// Set for the retry, which reads from a volume shadow copy. A further failure is reported and not retried.
    /// This error is reported if no shadow copy can be made, because it tells the user what is wrong with the file.
    /// </param>
    private async Task CopyFileToDeviceAsync(FileTableRow file, long? fileId, long newVersionId, string newVersionDate, DbClient dbClient, BackupProgress progress, Exception firstError = null)
    {
        var useVss = firstError != null;
        var localFileName = file.FileNamePath();
        var remoteFileName = Path.Combine(newVersionDate, Path.GetFileName(file.FileRoot), file.FilePath, file.FileName);

        if (useVss)
        {
            localFileName = PrepareVssTempFile(localFileName, file, firstError);
        }

        // Protection follows configuration on every attempt, including the shadow-copy retry.
        var compress = ShouldCompress(file);
        var encrypt = ShouldEncrypt(file);
        remoteFileName = EnsureSupportedRemotePath(remoteFileName, localFileName, file, newVersionDate, compress, encrypt, out var longFileName);

        bool result;
        try
        {
            result = CopyFileToStorage(localFileName, remoteFileName, compress, encrypt);
        }
        catch (IOException ex)
        {
            _logger.Warning(ex, "Could not copy file {LocalFileName} due to IO error.", localFileName);

            if (ex is DirectoryNotFoundException or FileNotFoundException)
            {
                throw new FileNotProcessedException(ex);
            }

            if (useVss)
            {
                throw new FileNotProcessedException(ex);
            }

            if (Win32Stuff.IsDiskFull(ex))
            {
                throw new FileNotProcessedException(ex, true);
            }

            await CopyFileToDeviceAsync(file, fileId, newVersionId, newVersionDate, dbClient, progress, firstError: ex);
            return;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not copy file {LocalFileName} via regular file copy.", localFileName);

            if (useVss)
            {
                throw new FileNotProcessedException(ex);
            }

            await CopyFileToDeviceAsync(file, fileId, newVersionId, newVersionDate, dbClient, progress, firstError: ex);
            return;
        }
        finally
        {
            // The shadow file is a plaintext copy.
            if (useVss)
            {
                TemporaryCopy.TryDelete(localFileName);
            }
        }

        if (!result)
        {
            throw new FileNotProcessedException();
        }

        var storedFileName = remoteFileName + (compress ? ".zip" : encrypt ? ".enc" : "");
        progress.Add(
            () => AddFileVersionDatabaseEntryAsync(dbClient, file, fileId, newVersionId, longFileName, compress, encrypt),
            () => FlushToDisk(file, storedFileName));
    }

    private bool FlushToDisk(FileTableRow file, string storedFileName)
    {
        try
        {
            storage.FlushToDisk(storedFileName);
            return true;
        }
        catch (Exception ex)
        {
            AddFileErrorToList(file, new FileNotProcessedException(ex));
            _logger.Error(ex, "File {FileName} could not be written to the backup medium.", file.FileNamePath());
            return false;
        }
    }

    private string PrepareVssTempFile(string localFileName, FileTableRow file, Exception firstError)
    {
        string vssTempFile = null;
        try
        {
            _logger.Information("File {FileName} will be attempted to backup via Volume Shadow Copy Service.", localFileName);

            // The service writes with this user's permissions, so the folder is created here.
            vssTempFile = TemporaryCopy.CreatePath(file.FileName);
            if (vssClient.CopyFile(localFileName, vssTempFile) && File.Exists(vssTempFile))
            {
                return vssTempFile;
            }

            _logger.Warning("File {FileName} could not be copied via Volume Shadow Copy Service.", localFileName);
            throw new FileNotProcessedException(firstError);
        }
        catch (Exception ex)
        {
            if (vssTempFile != null)
            {
                TemporaryCopy.TryDelete(vssTempFile);
            }

            if (ex is FileNotProcessedException)
            {
                throw;
            }

            _logger.Warning(ex, "The shadow copy of file {FileName} could not be prepared.", localFileName);
            throw new FileNotProcessedException(firstError);
        }
    }

    private bool ShouldCompress(FileTableRow file)
    {
        if (!compressFiles)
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

        return !uncompressedExtensions.Contains(fileExt);
    }

    private bool ShouldEncrypt(FileTableRow file)
    {
        return encryptFiles && file.FileSize > 0;
    }

    private string EnsureSupportedRemotePath(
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

    private bool CopyFileToStorage(string localFileName, string remoteFileName, bool compress, bool encrypt)
    {
        if (compress)
        {
            return storage.CopyFileToStorageCompressed(localFileName, remoteFileName);
        }

        if (encrypt)
        {
            return storage.CopyFileToStorageEncrypted(localFileName, remoteFileName, encryptionKey);
        }

        return storage.CopyFileToStorage(localFileName, remoteFileName);
    }

    /// <summary>
    /// Builds the backslash-qualified database path for a file or folder
    /// (e.g. "\C\Documents\").
    /// </summary>
    private static string ToDatabaseFilePath(string rootName, string relativePath)
    {
        return "\\" + Path.Combine(rootName, relativePath) + "\\";
    }

    private static string GetDatabaseFilePath(FileTableRow file) =>
        ToDatabaseFilePath(Path.GetFileName(file.FileRoot), file.FilePath);

    private async Task AddFileVersionDatabaseEntryAsync(DbClient dbClient, FileTableRow file, long? fileId, long newVersionId, string longFileName, bool compress, bool encrypt)
    {
        var isLocalStorage = storage.Kind == StorageProviderKind.LocalFileSystem;
        FileTypeKind fileType;
        if (encrypt)
        {
            fileType = isLocalStorage ? FileTypeKind.Authenticated : FileTypeKind.StoredAuthenticated;
        }
        else if (compress)
        {
            fileType = isLocalStorage ? FileTypeKind.Compressed : FileTypeKind.StoredCompressed;
        }
        else
        {
            fileType = isLocalStorage ? FileTypeKind.RegularCopy : FileTypeKind.StoredCopy;
        }

        if (fileId == null)
        {
            var databasePath = GetDatabaseFilePath(file);
            fileId = await backupMutationRepository.GetFileIdAsync(dbClient, file.FileName, databasePath)
                ?? await backupMutationRepository.CreateFileAsync(dbClient, file.FileName, databasePath);
        }

        await backupMutationRepository.AddFileVersionWithLinkAsync(
            dbClient,
            fileId.Value,
            newVersionId,
            file.FileSize,
            file.FileDateCreated,
            file.FileDateModified,
            (int)fileType,
            longFileName,
            GetKeyId(file));
    }
}
