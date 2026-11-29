// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Jobs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class RequestFileOverwriteViewModel : ObservableObject
{
    public TaskCompletionSource<RequestOverwriteResult> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    public partial string FileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double DestinationFileSize { get; set; }

    [ObservableProperty]
    public partial DateTime DestinationLastModified { get; set; }

    [ObservableProperty]
    public partial double SourceFileSize { get; set; }

    [ObservableProperty]
    public partial DateTime SourceLastModified { get; set; }

    [ObservableProperty]
    public partial bool ApplyToAll { get; set; } = false;

    [RelayCommand]
    private void OverwriteFile()
    {
        if (!ApplyToAll)
        {
            TaskCompletionSource.TrySetResult(RequestOverwriteResult.Overwrite);
        }
        else
        {
            TaskCompletionSource.TrySetResult(RequestOverwriteResult.OverwriteAll);
        }
    }

    [RelayCommand]
    private void SkipFile()
    {
        if (!ApplyToAll)
        {
            TaskCompletionSource.TrySetResult(RequestOverwriteResult.NoOverwrite);
        }
        else
        {
            TaskCompletionSource.TrySetResult(RequestOverwriteResult.NoOverwriteAll);
        }
    }

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(RequestOverwriteResult.None);
    }

    [RelayCommand]
    private void Cancel()
    {
        OnWindowClosed();
    }
}
