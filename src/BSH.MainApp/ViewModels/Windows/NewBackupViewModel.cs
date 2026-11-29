// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class NewBackupViewModel : ObservableObject
{
    public TaskCompletionSource<bool> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    public partial string? Title { get; set; }

    [ObservableProperty]
    public partial string? Description { get; set; }

    [ObservableProperty]
    public partial bool IsFullBackup { get; set; } = false;

    [ObservableProperty]
    public partial bool IsShutdownPc { get; set; } = false;

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    [RelayCommand]
    private void StartBackup()
    {
        TaskCompletionSource.TrySetResult(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        OnWindowClosed();
    }
}
