// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Serilog;

namespace BSH.MainApp.ViewModels.Windows;

public partial class StatusViewModel : ObservableObject, IStatusReport
{
    private static readonly ILogger Logger = Log.ForContext<StatusViewModel>();

    private readonly DispatcherQueue? dispatcherQueue;
    private readonly Action cancelJob;
    private readonly LatestValueUpdater<(int Total, int Current)> progressUpdater;
    private readonly LatestValueUpdater<string> fileProgressUpdater;
    private int isActive = 1;

    [ObservableProperty]
    public partial string StatusTitle { get; set; } = "";

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial string CurrentFileText { get; set; } = "";

    [ObservableProperty]
    public partial string CurrentFilePath { get; set; } = "";

    [ObservableProperty]
    public partial int TotalProgress { get; set; } = 100;

    [ObservableProperty]
    public partial int CurrentProgress { get; set; } = 0;

    [ObservableProperty]
    public partial int SelectedCompletionActionIndex { get; set; } = 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    public partial bool IsCanceling { get; set; }

    public string CancelText => (IsCanceling ? "Status_Canceling" : "Status_Cancel").GetLocalizedOrKey();

    public TaskCompleteAction SelectedCompletionAction => SelectedCompletionActionIndex switch
    {
        1 => TaskCompleteAction.ShutdownPC,
        2 => TaskCompleteAction.HibernatePC,
        _ => TaskCompleteAction.NoAction
    };

    public StatusViewModel()
        : this(App.GetService<DispatcherQueue>())
    {
    }

    public StatusViewModel(DispatcherQueue? dispatcherQueue, Action? cancelJob = null)
    {
        this.dispatcherQueue = dispatcherQueue;
        this.cancelJob = cancelJob ?? (() => App.GetService<IJobService>().Cancel());
        // Drawing, input, and closing the window go before progress.
        progressUpdater = new(
            action => UpdateOnUiThread(action, DispatcherQueuePriority.Low),
            progress => ShowProgress(progress.Total, progress.Current));
        fileProgressUpdater = new(
            action => UpdateOnUiThread(action, DispatcherQueuePriority.Low),
            ShowFileProgress);
    }

    public void Detach()
    {
        Interlocked.Exchange(ref isActive, 0);
    }

    public void ReportAction(ActionType action, bool silent)
    {
        // not used
    }

    public void ReportState(JobState jobState)
    {
        // not used
    }

    public void ReportCanceling() => UpdateOnUiThread(() => IsCanceling = true);

    public void ReportSystemStatus(SystemStatus systemStatus)
    {
        // not used
    }

    public void ReportFileProgress(string file) => fileProgressUpdater.Report(file);

    private void ShowFileProgress(string file)
    {
        CurrentFilePath = file ?? string.Empty;
        CurrentFileText = Formatter.ShortenPathMiddleSafe(file, 75, Logger);
    }

    public void ReportProgress(int total, int current) => progressUpdater.Report((total, current));

    private void ShowProgress(int total, int current)
    {
        ProgressDisplay.Assign(
            TotalProgress,
            CurrentProgress,
            total,
            current,
            maximum => TotalProgress = maximum,
            value => CurrentProgress = value);
    }

    public void ReportStatus(string title, string text)
    {
        UpdateOnUiThread(() =>
        {
            StatusTitle = title;
            StatusText = text;
        });
    }

    /// <summary>
    /// The job may still finish a file or undo its changes, so the window stays open until it ends.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        cancelJob();
        IsCanceling = true;
    }

    private bool CanCancel() => !IsCanceling;

    partial void OnSelectedCompletionActionIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedCompletionAction));
    }

    private bool IsActive => Volatile.Read(ref isActive) == 1;

    private bool UpdateOnUiThread(Action action, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (!IsActive)
        {
            return false;
        }

        if (dispatcherQueue == null)
        {
            action();
            return true;
        }

        return dispatcherQueue.TryEnqueue(priority, () =>
        {
            if (!IsActive)
            {
                return;
            }

            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Status window UI update failed.");
            }
        });
    }
}
