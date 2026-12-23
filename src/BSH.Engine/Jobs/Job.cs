// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Properties;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Storage;
using Serilog;

namespace Brightbits.BSH.Engine.Jobs;

public abstract class Job : IDisposable
{
    private static readonly ILogger _logger = Log.ForContext<Job>();

    protected readonly IStorageProvider storage;

    protected readonly IDbClientFactory dbClientFactory;

    protected readonly IQueryManager queryManager;

    protected readonly IConfigurationManager configurationManager;
    protected readonly IVersionQueryRepository versionQueryRepository;

    protected readonly bool silent;

    private readonly List<IJobReport> observers = new();
    private bool disposed;
    private bool keepsSystemAwake;

    private static readonly CultureInfo JobCulture = CultureInfo.GetCultureInfo("de-DE");
    private const string VersionDateFormat = "dd-MM-yyyy HH-mm-ss";

    public Collection<FileExceptionEntry> FileErrorList
    {
        get;
    }

    protected Job(
        IStorageProvider storage,
        IDbClientFactory dbClientFactory,
        IQueryManager queryManager,
        IConfigurationManager configurationManager,
        IVersionQueryRepository versionQueryRepository,
        bool silent = false)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(dbClientFactory);
        ArgumentNullException.ThrowIfNull(queryManager);
        ArgumentNullException.ThrowIfNull(configurationManager);
        ArgumentNullException.ThrowIfNull(versionQueryRepository);

        this.storage = storage;
        this.dbClientFactory = dbClientFactory;
        this.queryManager = queryManager;
        this.configurationManager = configurationManager;
        this.versionQueryRepository = versionQueryRepository;
        this.silent = silent;
        this.FileErrorList = new Collection<FileExceptionEntry>();
    }

    /// <summary>
    /// Adds the given exception to the file exception list.
    /// </summary>
    /// <param name="file">The file that could not be copied.</param>
    /// <param name="ex">The exception that occured.</param>
    protected FileExceptionEntry AddFileErrorToList(FileTableRow file, Exception ex)
    {
        var fileExceptionEntry = new FileExceptionEntry()
        {
            Exception = ex,
            File = file
        };

        FileErrorList.Add(fileExceptionEntry);
        return fileExceptionEntry;
    }

    /// <summary>
    /// Adds a file that could not be deleted. The message tells the user that the file is still in the backup.
    /// </summary>
    protected void AddDeletionErrorToList(string fileName, string filePath, Exception ex)
    {
        var cause = ex.InnerException ?? ex;
        _logger.Error(cause, "File {FileName} could not be deleted.", fileName);
        AddFileErrorToList(
            new FileTableRow { FileName = fileName, FilePath = filePath },
            new FileNotProcessedException(new IOException(string.Format(Resources.ERROR_DELETE_FILE, cause.Message), cause)));
    }

    private void ForEachObserver(Action<IJobReport> report)
    {
        foreach (var observer in observers.ToArray())
        {
            try
            {
                report(observer);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Job.ForEachObserver ignored an exception.");
            }
        }
    }

    private async Task ForEachObserverAsync(Func<IJobReport, Task> report)
    {
        foreach (var observer in observers.ToArray())
        {
            try
            {
                await report(observer);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Job.ForEachObserverAsync ignored an exception.");
            }
        }
    }

    public void ReportState(JobState jobState)
    {
        ForEachObserver(observer => observer.ReportState(jobState));
    }

    protected void ReportStatus(string title, string text)
    {
        ForEachObserver(observer => observer.ReportStatus(title, text));
    }

    protected void ReportProgress(int total, int current)
    {
        ForEachObserver(observer => observer.ReportProgress(total, current));
    }

    protected void ReportFileProgress(string file)
    {
        ForEachObserver(observer => observer.ReportFileProgress(file));
    }

    protected void ReportExceptions(Collection<FileExceptionEntry> files)
    {
        ForEachObserver(observer => observer.ReportExceptions(files, this.silent));
    }

    protected async Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile)
    {
        var snapshot = observers.ToArray();
        if (snapshot.Length > 0)
        {
            return await snapshot[0].RequestOverwrite(localFile, remoteFile);
        }

        return RequestOverwriteResult.Overwrite;
    }

    protected async Task RequestShowErrorInsufficientDiskSpaceAsync()
    {
        await ForEachObserverAsync(observer => observer.RequestShowErrorInsufficientDiskSpaceAsync());
    }

    protected void ReportInsufficientDiskSpace(long requiredBytes)
    {
        ForEachObserver(observer => observer.ReportInsufficientDiskSpace(requiredBytes));
    }

    protected void ReportSavedWithFileErrors()
    {
        ForEachObserver(observer => observer.ReportSavedWithFileErrors());
    }

    public void AddObserver(IJobReport observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        observers.Add(observer);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            storage.Dispose();
        }
        finally
        {
            if (keepsSystemAwake)
            {
                keepsSystemAwake = false;
                Win32Stuff.AllowSystemSleep();
            }
        }

        GC.SuppressFinalize(this);
    }

    protected void KeepSystemAwake()
    {
        Win32Stuff.KeepSystemAwake();
        keepsSystemAwake = true;
    }

    /// <summary>
    /// Applies the shared job culture (de-DE) to the current thread.
    /// </summary>
    protected static void ApplyJobCulture()
    {
        Thread.CurrentThread.CurrentCulture = JobCulture;
    }

    /// <summary>
    /// Formats a backup version date key (e.g. "01-02-2026 03-04-05").
    /// </summary>
    protected static string FormatVersionDate(DateTime value)
    {
        return value.ToString(VersionDateFormat, JobCulture);
    }

    /// <summary>
    /// Bumps the stored backup version counter, if it holds a numeric value.
    /// </summary>
    protected void BumpStorageVersion()
    {
        if (int.TryParse(configurationManager.OldBackupPrevent, out var databaseVersion))
        {
            // The recorded version can be older than the medium, for example after an import or when a job
            // stopped before recording it. If this job then fails to update the medium, the medium must
            // still be accepted. Only a job may record this, because a background check can be outdated.
            if (storage.AcceptedVersion is { } versionOnMedium)
            {
                StorageVersion.SaveWritten(configurationManager, versionOnMedium);
            }

            configurationManager.OldBackupPrevent = (databaseVersion + 1).ToString();
        }
    }

    /// <summary>
    /// Deletes a single file from the backup device via the storage provider.
    /// </summary>
    /// <exception cref="FileNotProcessedException"></exception>
    protected void DeleteFileFromDevice(string fileName, string filePath, string longFileName, string versionDate, string fileType)
    {
        var kind = fileType.ToFileTypeKind();

        // An imported backup keeps its _LONGFILES_ folder when its file types are converted, so the
        // type does not tell where the file is.
        string remoteFile;
        if (!string.IsNullOrEmpty(longFileName))
        {
            remoteFile = StoragePath.BuildLongFilePath(versionDate, longFileName);
        }
        else
        {
            remoteFile = Path.Combine(versionDate + filePath, fileName);
        }

        try
        {
            StoragePath.DeleteFromStorageByType(storage, kind, remoteFile);
        }
        catch (Exception ex)
        {
            throw new FileNotProcessedException(ex);
        }
    }

    protected void DeleteFileFromDevice(DataRow file)
    {
        DeleteFileFromDevice(
            file["fileName"].ToString(),
            file["filePath"].ToString(),
            file["longfilename"].ToString(),
            file["versionDate"].ToString(),
            file["fileType"].ToString());
    }

    /// <summary>
    /// Updates the storage after the deletions are committed and reports the result of the job.
    /// </summary>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
    protected async Task FinishDeletionAsync(bool canceled)
    {
        if (FileErrorList.Count > 0)
        {
            _logger.Error("{NumFiles} could not be deleted to device.", FileErrorList.Count);
        }

        await UpdateFreeDiskSpaceAsync();

        BumpStorageVersion();

        DbClientFactory.ClosePool();

        UpdateDatabaseOnStorage();

        if (FileErrorList.Count > 0)
        {
            ReportExceptions(FileErrorList);
        }

        if (canceled)
        {
            ReportState(JobState.CANCELED);
            return;
        }

        ReportState(FileErrorList.Count > 0 ? JobState.ERROR : JobState.FINISHED);
    }

    /// <summary>
    /// Updates the database on the storage device. Storage must still be open.
    /// </summary>
    /// <exception cref="DatabaseFileNotUpdatedException"></exception>
    protected void UpdateDatabaseOnStorage()
    {
        try
        {
            // The database goes first. If the marker is not updated afterwards, both databases
            // still accept the previous marker.
            using (var snapshot = DatabaseSnapshot.Create(dbClientFactory.DatabaseFile))
            {
                storage.UploadDatabaseFile(snapshot.FilePath);
            }

            if (int.TryParse(configurationManager.OldBackupPrevent, out var storageVersion))
            {
                storage.UpdateStorageVersion(storageVersion);
                StorageVersion.SaveWritten(configurationManager, storageVersion);
            }
            else
            {
                _logger.Warning("Stored backup version '{Version}' is not numeric; skipping storage version update.", configurationManager.OldBackupPrevent);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Database file could not be refreshed on storage device.");

            ReportState(JobState.ERROR);

            throw new DatabaseFileNotUpdatedException();
        }
    }

    /// <summary>
    /// Updates the free disk space on the database.
    /// </summary>
    protected async Task UpdateFreeDiskSpaceAsync()
    {
        try
        {
            configurationManager.FreeSpace = storage.GetFreeSpace().ToString();

            using var dbClient = dbClientFactory.CreateDbClient();
            configurationManager.BackupSize = (await versionQueryRepository.GetTotalBackupFileSizeAsync(dbClient)).ToString();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not update free space variable due to exception.");
        }
    }
}
