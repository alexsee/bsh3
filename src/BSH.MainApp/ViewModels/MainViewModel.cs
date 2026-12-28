// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Globalization;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Contracts.ViewModels;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Humanizer;
using Microsoft.UI.Dispatching;
using Serilog;

namespace BSH.MainApp.ViewModels;

public partial class MainViewModel : ObservableObject, INavigationAware, IStatusReport
{
    private const string BrowserPageKey = "BSH.MainApp.ViewModels.BrowserViewModel";

    private static readonly ILogger Logger = Log.ForContext<MainViewModel>();

    private readonly IPresentationService presentationService;
    private readonly IStatusService statusService;
    private readonly IQueryManager queryManager;
    private readonly IJobService jobService;
    private readonly IScheduledBackupService scheduledBackupService;
    private readonly DispatcherQueue dispatcherQueue;
    private readonly IConfigurationManager configurationManager;
    private readonly IOrchestrationService orchestrationService;
    private readonly IBackupService? backupService;
    private readonly INavigationService? navigationService;
    private readonly LatestValueUpdater<(int Total, int Current)> progressUpdater;
    private readonly LatestValueUpdater<string> fileProgressUpdater;
    private bool systemToggleInFlight;
    private int refreshGeneration;

    private OverviewHistoryState historyState = OverviewHistoryState.Loading;
    private LastBackupResult? lastResult;
    private VersionDetails? lastVersion;
    private bool hasScheduleEntries;
    private bool? isBackupLocationAvailable;
    private SystemStatus systemStatus;
    private ActionType currentAction = ActionType.Backup;

    [ObservableProperty]
    public partial OverviewSeverity Severity { get; set; } = OverviewSeverity.Protected;

    [ObservableProperty]
    public partial string? StatusTitle { get; set; }

    [ObservableProperty]
    public partial string? StatusText { get; set; }

    public ObservableCollection<OverviewActionItem> ActionItems { get; } = [];

    [ObservableProperty]
    public partial bool HasActionItems { get; set; }

    [ObservableProperty]
    public partial bool HasLastBackup { get; set; }

    /// <summary>
    /// True only when the loaded history is empty, so it is not the inverse of <see cref="HasLastBackup"/>.
    /// </summary>
    [ObservableProperty]
    public partial bool HasNoBackupYet { get; set; }

    [ObservableProperty]
    public partial string? LastBackupWhen { get; set; }

    [ObservableProperty]
    public partial string? LastBackupResultText { get; set; }

    [ObservableProperty]
    public partial OverviewSeverity LastBackupResultSeverity { get; set; } = OverviewSeverity.Protected;

    [ObservableProperty]
    public partial string? LastBackupName { get; set; }

    [ObservableProperty]
    public partial bool HasLastBackupName { get; set; }

    [ObservableProperty]
    public partial bool HasChangeStatistics { get; set; }

    [ObservableProperty]
    public partial string? AddedFilesText { get; set; }

    [ObservableProperty]
    public partial string? ModifiedFilesText { get; set; }

    [ObservableProperty]
    public partial string? DeletedFilesText { get; set; }

    [ObservableProperty]
    public partial string? LocationKindText { get; set; }

    [ObservableProperty]
    public partial string? LocationPath { get; set; }

    [ObservableProperty]
    public partial string? LocationConnectionText { get; set; }

    [ObservableProperty]
    public partial OverviewSeverity LocationConnectionSeverity { get; set; } = OverviewSeverity.Protected;

    [ObservableProperty]
    public partial string? FreeSpaceText { get; set; }

    [ObservableProperty]
    public partial string? FreeSpaceHint { get; set; }

    [ObservableProperty]
    public partial bool IsFreeSpaceLow { get; set; }

    [ObservableProperty]
    public partial string? TotalsText { get; set; }

    [ObservableProperty]
    public partial string? ModeAndNextBackupText { get; set; }

    [ObservableProperty]
    public partial bool NextBackupGridVisibility { get; set; } = true;

    [ObservableProperty]
    public partial bool ProgressGridVisibility { get; set; } = false;

    [ObservableProperty]
    public partial string? CurrentProgressStatusTitle { get; set; }

    [ObservableProperty]
    public partial string? CurrentProgressStatusText { get; set; }

    [ObservableProperty]
    public partial double CurrentProgressValue { get; set; } = 0;

    [ObservableProperty]
    public partial double CurrentProgressMax { get; set; } = 100;

    [ObservableProperty]
    public partial string? CurrentFileText { get; set; }

    [ObservableProperty]
    public partial string? CurrentFilePath { get; set; }

    [ObservableProperty]
    public partial string? ProgressCountText { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelBackupCommand))]
    [NotifyPropertyChangedFor(nameof(CancelBackupText))]
    public partial bool IsCanceling { get; set; }

    public string CancelBackupText => (IsCanceling ? "Status_Canceling" : "Status_Cancel").GetLocalizedOrKey();

    // Hand-written so SyncSystemEnabledFromConfiguration can update the toggle
    // through the backing field without starting or stopping the system.
    private bool isSystemEnabled;

    public bool IsSystemEnabled
    {
        get => isSystemEnabled;
        set
        {
            if (isSystemEnabled == value)
            {
                return;
            }

            OnPropertyChanging();
            isSystemEnabled = value;
            // The operation reports failures and refreshes the toggle from configuration.
            _ = ApplySystemEnabledAsync(value);
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial bool CanToggleSystem { get; set; } = true;

    public MainViewModel(
        IPresentationService presentationService,
        IStatusService statusService,
        IQueryManager queryManager,
        IJobService jobService,
        IScheduledBackupService scheduledBackupService,
        IConfigurationManager configurationManager,
        IOrchestrationService orchestrationService,
        DispatcherQueue dispatcherQueue,
        IBackupService? backupService = null,
        INavigationService? navigationService = null)
    {
        this.presentationService = presentationService;
        this.statusService = statusService;
        this.queryManager = queryManager;
        this.jobService = jobService;
        this.scheduledBackupService = scheduledBackupService;
        this.dispatcherQueue = dispatcherQueue;
        this.configurationManager = configurationManager;
        this.orchestrationService = orchestrationService;
        this.backupService = backupService;
        this.navigationService = navigationService;
        // The observer below can report progress immediately.
        progressUpdater = new(TryEnqueueProgress, progress => ShowProgress(progress.Total, progress.Current));
        fileProgressUpdater = new(TryEnqueueProgress, ShowFileProgress);
        this.statusService.AddObserver(this, true);
        // Apply immediately so the overview has status text before the first dispatcher tick.
        ApplySystemStatus(this.statusService.SystemStatus);
    }

    public async void OnNavigatedTo(object parameter)
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not load the overview.");
        }
    }

    public void OnNavigatedFrom()
    {
        this.statusService.RemoveObserver(this);
    }

    private async Task RefreshAsync()
    {
        var generation = ++refreshGeneration;
        try
        {
            await LoadOverviewAsync(generation);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not load the overview data.");
            if (generation == refreshGeneration)
            {
                // Earlier details may describe backups that no longer exist.
                HasLastBackup = false;
                HasChangeStatistics = false;
                TotalsText = null;
                SetHistoryUnknown(OverviewHistoryState.Unavailable);
            }
        }
    }

    private void SetHistoryUnknown(OverviewHistoryState state)
    {
        historyState = state;
        HasNoBackupYet = false;
        ApplyStatus();
    }

    private async Task LoadOverviewAsync(int generation)
    {
        var version = queryManager == null ? null : await queryManager.GetLastBackupAsync();
        var result = LastBackupResult.FromJson(configurationManager.LastBackupResult);
        if (result != null && version != null && result.CompletedAt < version.CreationDate)
        {
            // A newer version was written by something that did not record a result.
            result = null;
        }

        var scheduleEntries = configurationManager.TaskType == TaskType.Schedule
            && scheduledBackupService != null
            && await scheduledBackupService.HasScheduleEntriesAsync();

        VersionChangeStatistics? statistics = null;
        if (version != null && result?.Outcome != BackupOutcome.Failed && queryManager != null)
        {
            statistics = await queryManager.GetVersionChangeStatisticsAsync(version.Id);
        }

        string? totals = null;
        if (queryManager != null)
        {
            var versions = await queryManager.GetNumberOfVersionsAsync();
            var files = await queryManager.GetNumberOfFilesAsync();
            var size = await queryManager.GetTotalFileSizeAsync();
            totals = versions == 0
                ? null
                : Format("Overview_Totals", versions, files, size.Bytes().Humanize());
        }

        if (generation != refreshGeneration)
        {
            return;
        }

        historyState = OverviewHistoryState.Loaded;
        lastVersion = version;
        lastResult = result;
        hasScheduleEntries = scheduleEntries;
        TotalsText = totals;
        ApplyLastBackup(statistics);
        ApplyModeAndNextBackup();
        ApplyLocation();
        ApplyStatus();

        _ = CheckBackupLocationAsync(generation);
    }

    private async Task CheckBackupLocationAsync(int generation)
    {
        if (backupService == null || statusService.JobState == JobState.RUNNING)
        {
            return;
        }

        bool available;
        try
        {
            available = await Task.Run(() => backupService.CheckMedia(quickCheck: true, useRecentResult: false));
        }
        catch (Exception ex) when (ex is DeviceNotReadyException or DeviceContainsWrongStateException)
        {
            available = false;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not check the backup location.");
            return;
        }

        EnqueueUi(() =>
        {
            if (generation != refreshGeneration || statusService.JobState == JobState.RUNNING)
            {
                return;
            }

            isBackupLocationAvailable = available;
            ApplyLocation();
            ApplyStatus();
        });
    }

    private OverviewInputs BuildInputs()
    {
        return new OverviewInputs
        {
            SystemStatus = systemStatus,
            HistoryState = historyState,
            TaskType = configurationManager.TaskType,
            LastResult = lastResult,
            LastBackupDate = lastVersion?.CreationDate,
            RemindAfterDays = int.TryParse(configurationManager.RemindAfterDays, out var days) ? days : null,
            HasScheduleEntries = hasScheduleEntries,
            IsBackupLocationAvailable = isBackupLocationAvailable,
            FreeSpaceBytes = GetFreeSpaceBytes(),
            RemindSpaceMegabytes = double.TryParse(configurationManager.RemindSpace, NumberStyles.Float, CultureInfo.InvariantCulture, out var megabytes) ? megabytes : null,
            Now = DateTime.Now,
        };
    }

    private void ApplyStatus()
    {
        var inputs = BuildInputs();
        var issues = OverviewStatusEvaluator.Evaluate(inputs);
        Severity = OverviewStatusEvaluator.GetOverallSeverity(issues);

        ActionItems.Clear();
        if (statusService.JobState == JobState.RUNNING)
        {
            StatusTitle = currentAction switch
            {
                ActionType.Backup => "Overview_Running_Backup_Title".GetLocalizedOrKey(),
                ActionType.Restore => "Overview_Running_Restore_Title".GetLocalizedOrKey(),
                _ => "Overview_Running_Other_Title".GetLocalizedOrKey(),
            };
            StatusText = "Overview_Running_Text".GetLocalizedOrKey();
            HasActionItems = false;
            return;
        }

        if (issues.Count == 0)
        {
            StatusTitle = "Overview_Protected_Title".GetLocalizedOrKey();
            StatusText = GetProtectedText();
        }
        else
        {
            StatusTitle = GetIssueTitle(issues[0], inputs);
            StatusText = GetIssueText(issues[0], inputs);
        }

        foreach (var issue in issues.Where(issue => issue.Action != OverviewAction.None))
        {
            ActionItems.Add(CreateActionItem(issue, inputs));
        }

        HasActionItems = ActionItems.Count > 0;
    }

    private string GetProtectedText()
    {
        var text = lastVersion == null ? "" : Format("Overview_LastBackupAt", lastVersion.CreationDate.HumanizeDate());
        if (configurationManager.TaskType != TaskType.Manual && scheduledBackupService != null)
        {
            text += " " + Format("Overview_NextBackupAt", scheduledBackupService.GetNextBackupDate().HumanizeDate());
        }

        return text.Trim();
    }

    private string GetIssueTitle(OverviewIssue issue, OverviewInputs inputs)
    {
        return issue.Kind switch
        {
            OverviewIssueKind.HistoryLoading => "Overview_HistoryLoading_Title".GetLocalizedOrKey(),
            OverviewIssueKind.HistoryUnavailable => "Overview_HistoryUnavailable_Title".GetLocalizedOrKey(),
            OverviewIssueKind.BackupFailed => "Overview_BackupFailed_Title".GetLocalizedOrKey(),
            OverviewIssueKind.BackupLocationUnavailable => "Overview_LocationUnavailable_Title".GetLocalizedOrKey(),
            OverviewIssueKind.BackupOverdue => Format("Overview_Overdue_Title", OverviewStatusEvaluator.GetDaysSinceLastBackup(inputs)),
            OverviewIssueKind.NoBackupYet => "Overview_NoBackup_Title".GetLocalizedOrKey(),
            OverviewIssueKind.ScheduleEmpty => "Overview_ScheduleEmpty_Title".GetLocalizedOrKey(),
            OverviewIssueKind.FilesSkipped => Format("Overview_FilesSkipped_Title", lastResult?.FailedFileCount ?? 0),
            OverviewIssueKind.LowDiskSpace => "Overview_LowSpace_Title".GetLocalizedOrKey(),
            OverviewIssueKind.TurnedOff => "Overview_TurnedOff_Title".GetLocalizedOrKey(),
            OverviewIssueKind.PausedOnBattery => "Overview_Battery_Title".GetLocalizedOrKey(),
            _ => "Overview_NotConfigured_Title".GetLocalizedOrKey(),
        };
    }

    private string GetIssueText(OverviewIssue issue, OverviewInputs inputs)
    {
        return issue.Kind switch
        {
            OverviewIssueKind.HistoryLoading => "Overview_HistoryLoading_Text".GetLocalizedOrKey(),
            OverviewIssueKind.HistoryUnavailable => "Overview_HistoryUnavailable_Text".GetLocalizedOrKey(),
            OverviewIssueKind.BackupFailed => lastVersion == null
                ? "Overview_BackupFailed_TextNoBackup".GetLocalizedOrKey()
                : Format("Overview_BackupFailed_Text", lastVersion.CreationDate.HumanizeDate()),
            OverviewIssueKind.BackupLocationUnavailable => "Overview_LocationUnavailable_Text".GetLocalizedOrKey(),
            OverviewIssueKind.BackupOverdue => Format("Overview_Overdue_Text", inputs.RemindAfterDays ?? 0),
            OverviewIssueKind.NoBackupYet => "Overview_NoBackup_Text".GetLocalizedOrKey(),
            OverviewIssueKind.ScheduleEmpty => "Overview_ScheduleEmpty_Text".GetLocalizedOrKey(),
            OverviewIssueKind.FilesSkipped => Format("Overview_FilesSkipped_Text", (lastResult?.CompletedAt ?? DateTime.Now).HumanizeDate()),
            OverviewIssueKind.LowDiskSpace => Format("Overview_LowSpace_Text", inputs.FreeSpaceBytes.Bytes().Humanize()),
            OverviewIssueKind.TurnedOff => "Overview_TurnedOff_Text".GetLocalizedOrKey(),
            OverviewIssueKind.PausedOnBattery => "Overview_Battery_Text".GetLocalizedOrKey(),
            _ => "Overview_NotConfigured_Text".GetLocalizedOrKey(),
        };
    }

    private string GetActionText(OverviewIssue issue, OverviewInputs inputs)
    {
        return issue.Kind switch
        {
            OverviewIssueKind.BackupFailed => GetFailureActionText(),
            OverviewIssueKind.BackupLocationUnavailable => "Overview_LocationUnavailable_Action".GetLocalizedOrKey(),
            OverviewIssueKind.BackupOverdue => "Overview_Overdue_Action".GetLocalizedOrKey(),
            OverviewIssueKind.NoBackupYet => "Overview_NoBackup_Action".GetLocalizedOrKey(),
            OverviewIssueKind.ScheduleEmpty => "Overview_ScheduleEmpty_Action".GetLocalizedOrKey(),
            OverviewIssueKind.FilesSkipped => Format("Overview_FilesSkipped_Action", lastResult?.FailedFileCount ?? 0),
            OverviewIssueKind.LowDiskSpace => "Overview_LowSpace_Action".GetLocalizedOrKey(),
            OverviewIssueKind.TurnedOff => "Overview_TurnedOff_Action".GetLocalizedOrKey(),
            _ => GetIssueText(issue, inputs),
        };
    }

    private string GetFailureActionText()
    {
        if (lastResult == null)
        {
            return "Overview_BackupFailed_Action_Unknown".GetLocalizedOrKey();
        }

        return lastResult.FailureReason switch
        {
            BackupFailureReason.DeviceNotReady => "Overview_BackupFailed_Action_DeviceNotReady".GetLocalizedOrKey(),
            BackupFailureReason.InsufficientDiskSpace => "Overview_BackupFailed_Action_DiskSpace".GetLocalizedOrKey(),
            _ when lastResult.FailedFileCount > 0 => Format("Overview_BackupFailed_Action_Files", lastResult.FailedFileCount),
            _ when !string.IsNullOrWhiteSpace(lastResult.FailureMessage) => Format("Overview_BackupFailed_Action_Other", lastResult.FailureMessage),
            _ => "Overview_BackupFailed_Action_Unknown".GetLocalizedOrKey(),
        };
    }

    private OverviewActionItem CreateActionItem(OverviewIssue issue, OverviewInputs inputs)
    {
        (string? buttonText, IRelayCommand command) = issue.Action switch
        {
            OverviewAction.ViewFailedFiles => ("Overview_Button_ViewFiles".GetLocalizedOrKey(), ViewFailedFilesCommand),
            OverviewAction.ManageBackups => ("Overview_Button_ManageBackups".GetLocalizedOrKey(), BrowseBackupsCommand),
            OverviewAction.ChangeBackupLocation => ("Overview_Button_ChangeLocation".GetLocalizedOrKey(), ChangeBackupLocationCommand),
            OverviewAction.SetSchedule => ("Overview_Button_SetSchedule".GetLocalizedOrKey(), SetScheduleCommand),
            OverviewAction.TurnOn => ("Overview_Button_TurnOn".GetLocalizedOrKey(), TurnOnCommand),
            _ => ("Overview_Button_BackUpNow".GetLocalizedOrKey(), BackUpNowCommand),
        };

        return new OverviewActionItem(
            issue.Kind,
            issue.Severity,
            GetActionText(issue, inputs),
            buttonText,
            command);
    }

    private void ApplyLastBackup(VersionChangeStatistics? statistics)
    {
        HasLastBackup = lastVersion != null || lastResult != null;
        HasNoBackupYet = !HasLastBackup;

        var when = lastResult?.CompletedAt ?? lastVersion?.CreationDate;
        LastBackupWhen = when?.HumanizeDate();

        var outcome = lastResult?.Outcome ?? BackupOutcome.Succeeded;
        LastBackupResultSeverity = outcome switch
        {
            BackupOutcome.Failed => OverviewSeverity.Error,
            BackupOutcome.CompletedWithErrors => OverviewSeverity.Warning,
            _ => OverviewSeverity.Protected,
        };
        LastBackupResultText = outcome switch
        {
            BackupOutcome.Failed => "Overview_Result_Failed".GetLocalizedOrKey(),
            BackupOutcome.CompletedWithErrors => Format("Overview_Result_CompletedWithErrors", lastResult!.FailedFileCount),
            _ => "Overview_Result_Succeeded".GetLocalizedOrKey(),
        };

        var versionBelongsToResult = lastVersion != null && outcome != BackupOutcome.Failed;
        LastBackupName = versionBelongsToResult ? lastVersion!.Title : null;
        HasLastBackupName = !string.IsNullOrWhiteSpace(LastBackupName);

        HasChangeStatistics = versionBelongsToResult && statistics != null;
        AddedFilesText = statistics == null ? null : Format("Overview_Changes_Added", statistics.Added);
        ModifiedFilesText = statistics == null ? null : Format("Overview_Changes_Modified", statistics.Modified);
        DeletedFilesText = statistics == null ? null : Format("Overview_Changes_Deleted", statistics.Deleted);
    }

    private void ApplyModeAndNextBackup()
    {
        var mode = configurationManager.TaskType switch
        {
            TaskType.Auto => "MainView_BackupMode_Automatic".GetLocalizedOrKey(),
            TaskType.Schedule => "MainView_BackupMode_Scheduled".GetLocalizedOrKey(),
            _ => "MainView_BackupMode_Manual".GetLocalizedOrKey(),
        };

        if (configurationManager.TaskType == TaskType.Manual || scheduledBackupService == null)
        {
            ModeAndNextBackupText = mode;
            return;
        }

        ModeAndNextBackupText = Format("Overview_ModeAndNext", mode, scheduledBackupService.GetNextBackupDate().HumanizeDate());
    }

    private void ApplyLocation()
    {
        if (configurationManager.MediumType == MediaType.FileTransferServer)
        {
            LocationKindText = "Overview_Location_Ftp".GetLocalizedOrKey();
            LocationPath = $"ftp://{configurationManager.FtpHost}{configurationManager.FtpFolder}";
        }
        else
        {
            LocationKindText = "Overview_Location_Local".GetLocalizedOrKey();
            LocationPath = configurationManager.BackupFolder;
        }

        (LocationConnectionText, LocationConnectionSeverity) = isBackupLocationAvailable switch
        {
            true => ("Overview_Location_Available".GetLocalizedOrKey(), OverviewSeverity.Protected),
            false => ("Overview_Location_Unavailable".GetLocalizedOrKey(), OverviewSeverity.Error),
            null => ("Overview_Location_Checking".GetLocalizedOrKey(), OverviewSeverity.Paused),
        };

        var freeBytes = GetFreeSpaceBytes();
        var inputs = BuildInputs();
        IsFreeSpaceLow = OverviewStatusEvaluator.IsLowOnDiskSpace(inputs);
        FreeSpaceText = freeBytes > 0
            ? Format("Overview_Location_Free", freeBytes.Bytes().Humanize())
            : "Overview_Location_FreeUnknown".GetLocalizedOrKey();
        FreeSpaceHint = IsFreeSpaceLow
            ? Format("Overview_Location_LowHint", (inputs.RemindSpaceMegabytes!.Value * 1024d * 1024d).Bytes().Humanize())
            : null;
    }

    private double GetFreeSpaceBytes()
    {
        return double.TryParse(configurationManager.FreeSpace, NumberStyles.Float, CultureInfo.InvariantCulture, out var bytes) ? bytes : 0;
    }

    private static string Format(string resourceKey, params object[] args)
    {
        return string.Format(CultureInfo.CurrentCulture, resourceKey.GetLocalizedOrKey(), args);
    }

    [RelayCommand]
    private async Task StartManualBackup()
    {
        var (result, backup) = await this.presentationService.ShowCreateBackupWindowAsync();
        if (result)
        {
            await jobService.CreateBackupAsync(backup.Title ?? BackupTitles.Manual, backup.Description ?? "", true, backup.IsFullBackup, backup.IsShutdownPc, backup.SelectedSourceFolders);
        }
    }

    [RelayCommand]
    private async Task BackUpNow()
    {
        await jobService.CreateBackupAsync(BackupTitles.Manual, "", true);
    }

    [RelayCommand]
    private async Task ViewFailedFiles()
    {
        if (lastResult != null)
        {
            statusService.MarkErrorsAsSeen();
            await presentationService.ShowLastBackupFailedFilesAsync(lastResult);
        }
    }

    [RelayCommand]
    private void BrowseBackups()
    {
        (navigationService ?? App.GetService<INavigationService>()).NavigateTo(BrowserPageKey);
    }

    [RelayCommand]
    private async Task ChangeBackupLocation()
    {
        if (await presentationService.ShowSwitchStorageWindowAsync())
        {
            isBackupLocationAvailable = null;
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private async Task SetSchedule()
    {
        await presentationService.ShowScheduleEditorWindowAsync();
        await RefreshAsync();
    }

    [RelayCommand]
    private void TurnOn()
    {
        IsSystemEnabled = true;
    }

    [RelayCommand(CanExecute = nameof(CanCancelBackup))]
    private void CancelBackup()
    {
        jobService.Cancel();
    }

    private bool CanCancelBackup() => !IsCanceling;

    public void ReportCanceling() => EnqueueUi(() => IsCanceling = statusService.IsCanceling);

    public void ReportAction(ActionType action, bool silent)
    {
        EnqueueUi(() =>
        {
            currentAction = action;
            if (statusService.JobState == JobState.RUNNING)
            {
                ApplyStatus();
            }
        });
    }

    public void ReportState(JobState jobState)
    {
        EnqueueUi(async () =>
        {
            IsCanceling = statusService.IsCanceling;
            if (!systemToggleInFlight)
            {
                CanToggleSystem = jobState != JobState.RUNNING;
            }
            if (jobState == JobState.RUNNING)
            {
                // The job session checks the media before it starts.
                isBackupLocationAvailable = true;
                ApplyLocation();
                CurrentFileText = null;
                CurrentFilePath = null;
                ProgressCountText = null;
                ProgressDisplay.Assign(
                    (int)CurrentProgressMax,
                    (int)CurrentProgressValue,
                    total: 0,
                    current: 0,
                    maximum => CurrentProgressMax = maximum,
                    value => CurrentProgressValue = value);
                NextBackupGridVisibility = false;
                ProgressGridVisibility = true;
                ApplyStatus();
                return;
            }

            NextBackupGridVisibility = true;
            ProgressGridVisibility = false;
            var jobEnded = jobState is JobState.FINISHED or JobState.ERROR or JobState.CANCELED;
            if (jobEnded)
            {
                isBackupLocationAvailable = null;
                ApplyLocation();
                // The job may have added or removed backups.
                SetHistoryUnknown(OverviewHistoryState.Loading);
                await RefreshAsync();
                return;
            }

            ApplyStatus();
        });
    }

    public void ReportStatus(string title, string text)
    {
        EnqueueUi(() =>
        {
            CurrentProgressStatusTitle = title;
            CurrentProgressStatusText = text;
        });
    }

    public void ReportProgress(int total, int current) => progressUpdater.Report((total, current));

    private void ShowProgress(int total, int current)
    {
        ProgressDisplay.Assign(
            (int)CurrentProgressMax,
            (int)CurrentProgressValue,
            total,
            current,
            maximum => CurrentProgressMax = maximum,
            value => CurrentProgressValue = value);

        var safeTotal = Math.Max(0, total);
        var safeCurrent = Math.Clamp(current, 0, safeTotal);
        ProgressCountText = $"{safeCurrent} / {safeTotal} {"Status_FilesProcessed".GetLocalizedOrKey()}";
    }

    public void ReportFileProgress(string file) => fileProgressUpdater.Report(file);

    private void ShowFileProgress(string file)
    {
        CurrentFilePath = file ?? string.Empty;
        CurrentFileText = Formatter.ShortenPathMiddleSafe(file, 70, Logger);
    }

    public void ReportSystemStatus(SystemStatus systemStatus)
    {
        EnqueueUi(() => ApplySystemStatus(systemStatus));
    }

    private void EnqueueUi(Action action)
    {
        EnqueueUi(() =>
        {
            action();
            return Task.CompletedTask;
        });
    }

    // Drawing, input, and the end of the job go before progress.
    private bool TryEnqueueProgress(Action action)
    {
        return EnqueueUi(
            () =>
            {
                action();
                return Task.CompletedTask;
            },
            DispatcherQueuePriority.Low);
    }

    private bool EnqueueUi(Func<Task> action, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        return dispatcherQueue.TryEnqueue(priority, async () =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Overview UI update failed.");
            }
        });
    }

    private void ApplySystemStatus(SystemStatus status)
    {
        systemStatus = status;
        SyncSystemEnabledFromConfiguration();
        ApplyStatus();
    }

    private async Task ApplySystemEnabledAsync(bool enabled)
    {
        if (systemToggleInFlight)
        {
            return;
        }

        systemToggleInFlight = true;
        CanToggleSystem = false;
        try
        {
            if (enabled)
            {
                await orchestrationService.StartAsync(turnOn: true);
            }
            else
            {
                await orchestrationService.StopAsync(turnOff: true);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not change the backup system state.");
        }
        finally
        {
            systemToggleInFlight = false;
            SyncSystemEnabledFromConfiguration();
        }
    }

    private void SyncSystemEnabledFromConfiguration()
    {
        if (!systemToggleInFlight)
        {
            CanToggleSystem = statusService.JobState != JobState.RUNNING;
        }
        // Refresh the UI without issuing a start or stop request.
        SetProperty(ref isSystemEnabled, configurationManager.DbStatus == "0", nameof(IsSystemEnabled));
    }
}
