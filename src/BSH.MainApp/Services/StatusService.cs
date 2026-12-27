// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Globalization;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using Serilog;

namespace BSH.MainApp.Services;

public class StatusService : IJobReport, IStatusService
{
    private static readonly ILogger Logger = Log.ForContext<StatusService>();

    private readonly List<IStatusReport> observers = new();
    private readonly object observersLock = new();
    private readonly IConfigurationManager configurationManager;
    private readonly IPresentationService presentationService;
    private readonly IAppNotificationService? appNotificationService;
    private RequestOverwriteResult lastFileOverwriteChoice = RequestOverwriteResult.None;

    private ActionType lastActionType = ActionType.Check;

    private ActionType lastFilesExceptionAction = ActionType.Check;
    private bool fileErrorsReported;

    // Null when no job reported that the backup location is full.
    private long? requiredDiskSpaceBytes;

    public JobState JobState
    {
        get; set;
    }

    public SystemStatus SystemStatus
    {
        get; set;
    }

    public string LastStatusTitle
    {
        get; set;
    } = string.Empty;

    public string LastStatusText
    {
        get; set;
    } = string.Empty;

    public int LastProgressTotal
    {
        get; set;
    }

    public int LastProgressCurrent
    {
        get; set;
    }

    public string LastFileProgress
    {
        get; set;
    } = string.Empty;

    public Collection<FileExceptionEntry> LastFilesException
    {
        get; set;
    } = [];

    public RequestOverwriteResult LastFileOverwriteChoice => lastFileOverwriteChoice;

    public StatusService(
        IConfigurationManager configurationManager,
        IPresentationService presentationService,
        IAppNotificationService? appNotificationService = null)
    {
        this.configurationManager = configurationManager;
        this.presentationService = presentationService;
        this.appNotificationService = appNotificationService;
    }

    public void Initialize()
    {
        if (configurationManager.IsConfigured == "0")
        {
            SetSystemStatus(SystemStatus.NOT_CONFIGURED);
            return;
        }
    }

    public bool IsTaskRunning()
    {
        return JobState == JobState.RUNNING;
    }

    public void SetSystemStatus(SystemStatus status)
    {
        SystemStatus = status;
        NotifyObservers(x => x.ReportSystemStatus(status));
    }

    public void ReportAction(ActionType action, bool silent)
    {
        lastFileOverwriteChoice = RequestOverwriteResult.None;
        requiredDiskSpaceBytes = null;
        fileErrorsReported = false;
        lastActionType = action;
        NotifyObservers(x => x.ReportAction(action, silent));
    }

    public void ReportState(JobState jobState)
    {
        JobState = jobState;
        NotifyObservers(x => x.ReportState(jobState));

        // The files that failed before are now processed.
        if (jobState == JobState.FINISHED && !fileErrorsReported && lastActionType == lastFilesExceptionAction)
        {
            MarkFileErrorsAsSeen();
        }

        if (lastActionType != ActionType.Backup || configurationManager.InfoBackupDone != "1")
        {
            return;
        }

        if (jobState == JobState.FINISHED)
        {
            ShowNotification(
                "INFO_BACKUP_SUCCESSFUL_TITLE".GetLocalizedOrKey(),
                "INFO_BACKUP_SUCCESSFUL_TEXT".GetLocalizedOrKey(),
                ToastNotificationActivation.ActionOverview);
        }
        else if (jobState == JobState.ERROR && !fileErrorsReported)
        {
            ShowNotification(
                "INFO_BACKUP_UNSUCCESSFUL_TITLE".GetLocalizedOrKey(),
                "INFO_BACKUP_UNSUCCESSFUL_TEXT".GetLocalizedOrKey(),
                ToastNotificationActivation.ActionOverview);
        }
    }

    public void ReportStatus(string title, string text)
    {
        LastStatusTitle = title;
        LastStatusText = text;
        NotifyObservers(x => x.ReportStatus(title, text));
    }

    public void ReportProgress(int total, int current)
    {
        LastProgressTotal = total;
        LastProgressCurrent = current;
        NotifyObservers(x => x.ReportProgress(total, current));
    }

    public void ReportFileProgress(string file)
    {
        LastFileProgress = file;
        NotifyObservers(x => x.ReportFileProgress(file));
    }

    public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent)
    {
        LastFilesException = files;
        lastFilesExceptionAction = lastActionType;
        if (files.Count == 0)
        {
            return;
        }

        // Several jobs of one action, such as deleting multiple backups, share a notification.
        var notify = !fileErrorsReported;
        fileErrorsReported = true;

        // The job does not wait for the user to close the report. App logs a failure as an unobserved task exception.
        _ = AnnounceFileErrorsAsync(files, lastActionType, silent, notify);
    }

    /// <summary>
    /// Opens the report only if the user is watching. In the background, a notification and the tray icon
    /// point to it, so no window interrupts the user.
    /// </summary>
    private async Task AnnounceFileErrorsAsync(IReadOnlyCollection<FileExceptionEntry> files, ActionType action, bool silent, bool notify)
    {
        if (!silent && await presentationService.IsMainWindowOnScreenAsync())
        {
            MarkFileErrorsAsSeen();
            await presentationService.ShowFileExceptionsAsync(files, action);
            return;
        }

        SetUnseenFileErrors(true);
        if (notify)
        {
            var report = new FileErrorReport(action, PresentationService.CreateFileErrorItems(files));
            ShowNotification(report.Title, "INFO_FILE_ERRORS_TEXT".GetLocalizedOrKey(), ToastNotificationActivation.ActionFileErrors);
        }
    }

    public async Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile)
    {
        if (lastFileOverwriteChoice != RequestOverwriteResult.None)
        {
            return lastFileOverwriteChoice;
        }

        var result = await this.presentationService.RequestOverwriteAsync(localFile, remoteFile);
        if (result == RequestOverwriteResult.OverwriteAll || result == RequestOverwriteResult.NoOverwriteAll)
        {
            lastFileOverwriteChoice = result;
        }
        return result;
    }

    public void AddObserver(IStatusReport jobReport, bool triggerLastState = false)
    {
        lock (observersLock)
        {
            observers.Add(jobReport);
        }

        if (triggerLastState)
        {
            try
            {
                jobReport.ReportSystemStatus(SystemStatus);
                jobReport.ReportState(JobState);

                if (JobState == JobState.RUNNING)
                {
                    jobReport.ReportStatus(LastStatusTitle, LastStatusText);
                    jobReport.ReportProgress(LastProgressTotal, LastProgressCurrent);
                    jobReport.ReportFileProgress(LastFileProgress);
                }
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Status observer replay failed.");
            }
        }
    }

    public void RemoveObserver(IStatusReport jobReport)
    {
        lock (observersLock)
        {
            observers.Remove(jobReport);
        }
    }

    private void NotifyObservers(Action<IStatusReport> notify)
    {
        IStatusReport[] snapshot;
        lock (observersLock)
        {
            snapshot = observers.ToArray();
        }

        foreach (var observer in snapshot)
        {
            try
            {
                notify(observer);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Status observer notification failed.");
            }
        }
    }

    public bool HasUnseenFileErrors
    {
        get; private set;
    }

    public event EventHandler? UnseenFileErrorsChanged;

    public async Task ShowFileErrorsAsync()
    {
        MarkFileErrorsAsSeen();

        if (LastFilesException.Count > 0)
        {
            await presentationService.ShowFileExceptionsAsync(LastFilesException, lastFilesExceptionAction);
            return;
        }

        var lastResult = LastBackupResult.FromJson(configurationManager.LastBackupResult);
        if (lastResult?.FailedFiles.Count > 0)
        {
            await presentationService.ShowLastBackupFailedFilesAsync(lastResult);
            return;
        }

        await presentationService.ShowMainWindowAsync();
    }

    public void MarkFileErrorsAsSeen() => SetUnseenFileErrors(false);

    private void SetUnseenFileErrors(bool value)
    {
        if (HasUnseenFileErrors == value)
        {
            return;
        }

        HasUnseenFileErrors = value;
        UnseenFileErrorsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ReportInsufficientDiskSpace(long requiredBytes)
    {
        requiredDiskSpaceBytes = requiredBytes;
    }

    public async Task RequestShowErrorInsufficientDiskSpaceAsync()
    {
        _ = long.TryParse(configurationManager.FreeSpace, NumberStyles.Integer, CultureInfo.InvariantCulture, out var freeBytes);
        await this.presentationService.ShowErrorInsufficientDiskSpaceAsync(
            new DiskSpaceShortage(requiredDiskSpaceBytes.HasValue, requiredDiskSpaceBytes ?? 0, freeBytes));
    }

    private void ShowNotification(string title, string text, string action)
    {
        appNotificationService?.Show(ToastNotificationPayload.Create(title, text, action));
    }
}
