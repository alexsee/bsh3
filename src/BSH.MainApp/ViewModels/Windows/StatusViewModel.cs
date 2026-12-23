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
    private readonly JobProgressThrottle progressThrottle;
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

    public StatusViewModel(DispatcherQueue? dispatcherQueue)
    {
        this.dispatcherQueue = dispatcherQueue;
        // Without a dispatcher, updates are applied directly on the calling thread.
        progressThrottle = new JobProgressThrottle(
            UpdateOnUiThread,
            ShowProgress,
            ShowFileProgress,
            dispatcherQueue == null ? TimeSpan.Zero : JobProgressThrottle.DefaultInterval);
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
    public void ReportSystemStatus(SystemStatus systemStatus)
    {
        // not used
    }

    public void ReportFileProgress(string file)
    {
        progressThrottle.ReportFile(file);
    }

    private void ShowFileProgress(string file)
    {
        CurrentFilePath = file;
        CurrentFileText = Formatter.ShortenPathMiddleSafe(file, 75, Logger);
    }

    public void ReportProgress(int total, int current)
    {
        progressThrottle.ReportProgress(total, current);
    }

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

    [RelayCommand]
    public void Cancel()
    {
        App.GetService<IJobService>().Cancel();
    }

    partial void OnSelectedCompletionActionIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedCompletionAction));
    }

    private bool IsActive => Volatile.Read(ref isActive) == 1;

    private void UpdateOnUiThread(Action action)
    {
        if (!IsActive)
        {
            return;
        }

        if (dispatcherQueue == null)
        {
            action();
            return;
        }

        dispatcherQueue.TryEnqueue(() =>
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
