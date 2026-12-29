// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.Input;
using Humanizer;

namespace BSH.MainApp.ViewModels.Windows;

public partial class InsufficientDiskSpaceViewModel
{
    public InsufficientDiskSpaceViewModel(DiskSpaceShortage shortage)
    {
        IsBackupLocationFull = shortage.IsBackupLocationFull;
        Reason = IsBackupLocationFull
            ? "InsufficientSpace_BackupLocation_Reason".GetLocalizedOrKey()
            : "InsufficientSpace_Computer_Reason".GetLocalizedOrKey();
        Advice = IsBackupLocationFull
            ? "InsufficientSpace_BackupLocation_Advice".GetLocalizedOrKey()
            : "InsufficientSpace_Computer_Advice".GetLocalizedOrKey();

        HasSizes = IsBackupLocationFull && shortage.FreeBytes > 0 && shortage.RequiredBytes > shortage.FreeBytes;
        if (HasSizes)
        {
            RequiredSpace = string.Format(
                CultureInfo.CurrentCulture,
                "InsufficientSpace_About".GetLocalizedOrKey(),
                shortage.RequiredBytes.Bytes().ToString());
            FreeSpace = shortage.FreeBytes.Bytes().ToString();
        }
    }

    public TaskCompletionSource<bool> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsBackupLocationFull { get; }

    public string Reason { get; }

    public string Advice { get; }

    public bool HasSizes { get; }

    public string RequiredSpace { get; } = string.Empty;

    public string FreeSpace { get; } = string.Empty;

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    [RelayCommand]
    private void ManageBackups()
    {
        TaskCompletionSource.TrySetResult(true);
    }

    [RelayCommand]
    private void Close()
    {
        OnWindowClosed();
    }
}
