// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class ChangeBackupFolderViewModel
{
    public ChangeBackupFolderViewModel(string currentFolder, string newFolder)
    {
        CurrentFolder = currentFolder;
        NewFolder = newFolder;
    }

    public TaskCompletionSource<BackupFolderChange> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string CurrentFolder { get; }

    public string NewFolder { get; }

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(BackupFolderChange.None);
    }

    [RelayCommand]
    private void MoveBackups()
    {
        TaskCompletionSource.TrySetResult(BackupFolderChange.MoveBackups);
    }

    [RelayCommand]
    private void UseFolder()
    {
        TaskCompletionSource.TrySetResult(BackupFolderChange.UseFolder);
    }

    [RelayCommand]
    private void Cancel()
    {
        OnWindowClosed();
    }
}
