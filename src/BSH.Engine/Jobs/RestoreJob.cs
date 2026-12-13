// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Properties;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

/// <summary>
/// Class for the restore task
/// </summary>
public class RestoreJob : Job
{
    private static readonly ILogger _logger = Log.ForContext<RestoreJob>();

    public int Version
    {
        get; set;
    }

    public string File
    {
        get; set;
    }

    public string Destination
    {
        get; set;
    }

    public FileOverwrite FileOverwrite
    {
        get; set;
    }

    public string Password
    {
        get; set;
    }


    private RequestOverwriteResult overwriteRequestPersistent = RequestOverwriteResult.None;

    private bool overwritePromptCanceled;

    public RestoreJob(IStorageProvider storage,
        IDbClientFactory dbClientFactory,
        IQueryManager queryManager,
        IConfigurationManager configurationManager,
        IVersionQueryRepository versionQueryRepository) : base(storage, dbClientFactory, queryManager, configurationManager, versionQueryRepository)
    {
    }

    /// <summary>
    /// Starts the restore task to copy files from the backup device to
    /// the local file system. The method takes care to gather all information
    /// from the database to correctly restore the corresponding file
    /// versions.
    /// </summary>
    /// <param name="token"></param>
    /// <exception cref="DeviceNotReadyException"></exception>
    public async Task RestoreAsync(CancellationToken token)
    {
        ApplyJobCulture();

        // report status
        _logger.Information("Begin restore", new { Version, File, Destination });

        ReportState(JobState.RUNNING);
        ReportStatus(Resources.STATUS_PREPARE, Resources.STATUS_RESTORE_PREPARE);
        ReportProgress(0, 0);

        // check medium
        if (!await storage.CheckMedium())
        {
            _logger.Error("Storage device is not ready. Restore will be cancelled.");

            ReportState(JobState.ERROR);
            throw new DeviceNotReadyException();
        }

        storage.Open();
        try
        {
            // connect to database
            using var dbClient = dbClientFactory.CreateDbClient();

            // obtain files that need to be restored
            var countFiles = 0;
            System.Data.Common.DbDataReader reader;

            // single file or path?
            // A null source means "restore everything below the root".
            File ??= "\\";
            var sourceFileName = Path.GetFileName(File);
            if (!string.IsNullOrWhiteSpace(sourceFileName))
            {
                var filePath = Path.GetDirectoryName(File);

                if (!filePath.EndsWith('\\'))
                {
                    filePath += "\\";
                }

                if (!filePath.StartsWith('\\'))
                {
                    filePath = "\\" + filePath;
                }

                countFiles = 1;
                reader = await versionQueryRepository.GetRestoreSingleFileAsync(dbClient, Version, sourceFileName, filePath);
            }
            else
            {
                // correct path
                if (!File.EndsWith('\\'))
                {
                    File += "\\";
                }

                countFiles = await versionQueryRepository.CountRestoreFilesByPathAsync(dbClient, Version, File);
                reader = await versionQueryRepository.GetRestoreFilesByPathAsync(dbClient, Version, File);
            }

            // determine target folder
            var destFolders = new List<string>();
            var toOriginalLocation = string.IsNullOrEmpty(Destination);

            if (toOriginalLocation)
            {
                var sources = (await queryManager.GetVersionByIdAsync(Version.ToString())).Sources;

                if (string.IsNullOrEmpty(sources))
                {
                    sources = configurationManager.SourceFolder;
                }

                foreach (var source in sources.Split('|'))
                {
                    destFolders.Add(source);
                }
            }
            else
            {
                destFolders.Add(Destination);
            }

            // refresh status
            _logger.Information("{CountFiles} files will be restored.", countFiles);
            ReportStatus(Resources.STATUS_RESTORE_COPY_SHORT, Resources.STATUS_RESTORE_COPY_TEXT);
            ReportProgress(countFiles, 0);

            // restore files
            using (reader)
            {
                var i = 0;
                while (await reader.ReadAsync(token))
                {
                    var filePath = reader.GetString("filePath");
                    var fileName = reader.GetString("fileName");

                    // report status
                    ReportProgress(countFiles, i);
                    ReportFileProgress(filePath + fileName);
                    i++;

                    try
                    {
                        // An ambiguous original location throws here, so the file is skipped and reported.
                        var fileDest = GetFileDestination(destFolders, toOriginalLocation, filePath);
                        CreateDirectoryBestEffort(fileDest);

                        await CopyFileFromDevice(storage, reader, fileDest);
                        _logger.Information("File {FileName} restored successfully.", filePath + fileName);
                    }
                    catch (Exception ex)
                    {
                        var fileExceptionEntry = AddFileErrorToList(new FileTableRow() { FilePath = filePath, FileName = fileName }, ex);

                        // file could not be not restored
                        _logger.Error(ex.InnerException, "File {FileName} could not be restored due to exception. {Exception}", filePath + fileName, fileExceptionEntry);
                    }

                    // cancellation token requested?
                    if (token.IsCancellationRequested || overwritePromptCanceled)
                    {
                        // report progress
                        _logger.Information("User requested cancellation of restore job.");

                        ReportStatus(Resources.STATUS_CANCELLED_SHORT, Resources.STATUS_CANCELLED_TEXT);
                        ReportExceptions(FileErrorList);
                        ReportState(JobState.CANCELED);
                        return;
                    }
                }

                await reader.CloseAsync();
            }

            // restore folders
            using (var folderReader = await versionQueryRepository.GetRestoreFoldersByPathAsync(dbClient, Version, File))
            {
                while (await folderReader.ReadAsync(token))
                {
                    var folder = folderReader.GetString("folder");
                    try
                    {
                        CreateDirectoryBestEffort(GetFileDestination(destFolders, toOriginalLocation, folder));
                    }
                    catch (AmbiguousRestoreLocationException ex)
                    {
                        AddFileErrorToList(new FileTableRow() { FilePath = folder, FileName = "" }, ex);
                        _logger.Warning("Empty folder {Folder} is not restored because its original location is ambiguous.", folder);
                    }
                }

                await folderReader.CloseAsync();
            }

            // report file errors
            ReportExceptions(FileErrorList);
            ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);

            _logger.Information("Restore of files successfully finished.");
        }
        finally
        {
            storage.Dispose();
        }
    }

    /// <summary>
    /// Retrieves the destination folder for a stored folder path.
    /// </summary>
    /// <param name="destFolders">The chosen destination, or the version's source folders.</param>
    /// <param name="toOriginalLocation">True when <paramref name="destFolders"/> holds the source folders.</param>
    /// <param name="storedFolder">Stored folder path, such as <c>\Eigene Bilder\RAW\</c>.</param>
    /// <exception cref="AmbiguousRestoreLocationException">Several sources share the stored root.</exception>
    private static string GetFileDestination(List<string> destFolders, bool toOriginalLocation, string storedFolder)
    {
        ArgumentNullException.ThrowIfNull(destFolders);
        ArgumentNullException.ThrowIfNull(storedFolder);

        // Stored file paths use the Windows directory separator (this application is Windows-only).
        var separator = Path.DirectorySeparatorChar;

        var candidates = toOriginalLocation ? SourceRoot.GetOriginalFolderCandidates(destFolders, storedFolder) : [];
        if (candidates.Count > 1)
        {
            throw new AmbiguousRestoreLocationException(candidates);
        }

        var destination = storedFolder;
        if (candidates.Count == 1)
        {
            destination = candidates[0];
        }
        else if (destFolders.Count > 1)
        {
            // stored path does not match any known source root; fall back to the first destination
            destination = destFolders[0] + separator + storedFolder.TrimStart(separator);
        }
        else if (destFolders.Count == 1)
        {
            // strip the stored root ("\Documents\...") and re-root at the destination
            var separatorIndex = storedFolder.IndexOf(separator, 2);
            var remainder = separatorIndex >= 0 ? storedFolder[(separatorIndex + 1)..] : storedFolder.TrimStart(separator);
            destination = destFolders[0] + separator + remainder;
        }

        // correct path
        if (!destination.EndsWith(separator))
        {
            destination += separator;
        }

        return destination;
    }

    private static void CreateDirectoryBestEffort(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex)
        {
            // ignore; the copy reports a missing destination
            _logger.Warning(ex, "RestoreJob.CreateDirectoryBestEffort ignored an exception.");
        }
    }

    /// <summary>
    /// Copies a single file from the backup device to the local file system
    /// using the StorageManager.
    /// </summary>
    /// <param name="storage"></param>
    /// <param name="reader"></param>
    /// <param name="destination"></param>
    /// <param name="warning"></param>
    /// <exception cref="FileNotProcessedException"></exception>
    public async Task CopyFileFromDevice(IStorageProvider storage, IDataReader reader, string destination, bool warning = true)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var localFilePath = Path.Combine(destination, reader.GetString("fileName"));

        if (await ShouldSkipOverwriteAsync(localFilePath, destination, reader, warning))
        {
            return;
        }

        try
        {
            // Keep the original filename for ZIP entry lookup, on the destination volume
            // so the completed file can be moved into place without a partial copy.
            var temporaryDirectory = Path.Combine(destination, ".bsh-restore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryDirectory);
            var temporaryFile = Path.Combine(temporaryDirectory, Path.GetFileName(localFilePath));
            try
            {
                var remoteFilePath = StoragePath.BuildRemoteFilePath(reader);
                StoragePath.CopyFromStorageByType(storage, reader.GetInt32("fileType").ToFileTypeKind(), temporaryFile, remoteFilePath, Password);
                System.IO.File.Move(temporaryFile, localFilePath, overwrite: true);
            }
            finally
            {
                try
                {
                    System.IO.File.Delete(temporaryFile);
                    Directory.Delete(temporaryDirectory);
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "Temporary restore directory {Directory} could not be cleaned up.", temporaryDirectory);
                }
            }
        }
        catch (Exception ex)
        {
            throw new FileNotProcessedException(ex);
        }

        // set creation and last write tme
        try
        {
            System.IO.File.SetCreationTime(localFilePath, reader.GetDateTime("fileDateCreated"));
            System.IO.File.SetLastWriteTime(localFilePath, reader.GetDateTime("fileDateModified"));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Timestamps of restored file {File} could not be set.", localFilePath);
        }
    }

    private async Task<bool> ShouldSkipOverwriteAsync(string localFilePath, string destination, IDataReader reader, bool warning)
    {
        if (!warning || !System.IO.File.Exists(localFilePath))
        {
            return false;
        }

        if (FileOverwrite == FileOverwrite.DontCopy)
        {
            return true;
        }

        if (FileOverwrite != FileOverwrite.Ask)
        {
            return false;
        }

        var overwriteRequest = await GetOverwriteDecisionAsync(localFilePath, destination, reader);
        if (overwriteRequest == RequestOverwriteResult.NoOverwriteAll || overwriteRequest == RequestOverwriteResult.OverwriteAll)
        {
            overwriteRequestPersistent = overwriteRequest;
        }

        if (overwriteRequest == RequestOverwriteResult.None)
        {
            overwritePromptCanceled = true;
            return true;
        }

        return overwriteRequest == RequestOverwriteResult.NoOverwrite || overwriteRequest == RequestOverwriteResult.NoOverwriteAll;
    }

    private async Task<RequestOverwriteResult> GetOverwriteDecisionAsync(string localFilePath, string destination, IDataReader reader)
    {
        if (overwriteRequestPersistent != RequestOverwriteResult.None)
        {
            return overwriteRequestPersistent;
        }

        var localFileInfo = new FileInfo(localFilePath);
        var localFile = new FileTableRow
        {
            FileName = reader.GetString("fileName"),
            FilePath = destination,
            FileSize = localFileInfo.Length,
            FileDateModified = localFileInfo.LastWriteTime
        };

        var remoteFile = new FileTableRow
        {
            FileName = reader.GetString("fileName"),
            FileSize = (long)reader.GetDouble(reader.GetOrdinal("fileSize")),
            FileDateModified = reader.GetDateTime("fileDateModified")
        };

        return await RequestOverwrite(localFile, remoteFile);
    }
}
