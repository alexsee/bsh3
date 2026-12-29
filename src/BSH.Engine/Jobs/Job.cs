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
    private IDisposable awakeRequest;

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
            awakeRequest?.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    protected void KeepSystemAwake()
    {
        awakeRequest ??= Win32Stuff.KeepSystemAwake();
    }

    protected static void ApplyJobCulture()
    {
        Thread.CurrentThread.CurrentCulture = JobCulture;
    }

    protected static string FormatVersionDate(DateTime value)
    {
        return value.ToString(VersionDateFormat, JobCulture);
    }

    protected void BumpStorageVersion()
    {
        if (int.TryParse(configurationManager.OldBackupPrevent, out var databaseVersion))
        {
            if (storage.AcceptedVersion is { } versionOnMedium)
            {
                StorageVersion.SaveWritten(configurationManager, versionOnMedium);
            }

            configurationManager.OldBackupPrevent = (databaseVersion + 1).ToString();
        }
    }

    protected void DeleteFileFromDevice(string fileName, string filePath, string longFileName, string folder, string fileType)
    {
        var kind = fileType.ToFileTypeKind();

        // An imported backup keeps its _LONGFILES_ folder when its file types are converted, so the
        // type does not tell where the file is.
        string remoteFile;
        if (!string.IsNullOrEmpty(longFileName))
        {
            remoteFile = StoragePath.BuildLongFilePath(folder, longFileName);
        }
        else
        {
            remoteFile = Path.Combine(folder + filePath, fileName);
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
            file["fileFolder"].ToString(),
            file["fileType"].ToString());
    }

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

    protected void UpdateDatabaseOnStorage()
    {
        try
        {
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
