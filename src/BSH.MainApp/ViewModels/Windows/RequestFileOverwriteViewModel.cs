// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Humanizer;

namespace BSH.MainApp.ViewModels.Windows;

public partial class RequestFileOverwriteViewModel : ObservableObject
{
    public TaskCompletionSource<RequestOverwriteResult> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    public partial string FileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BackupFileSize { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BackupLastModified { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CurrentFileSize { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CurrentLastModified { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ApplyToAll { get; set; } = false;

    /// <summary>
    /// Shows the file on disk (<paramref name="localFile"/>) next to its backup (<paramref name="remoteFile"/>).
    /// </summary>
    public void SetFiles(FileTableRow localFile, FileTableRow remoteFile)
    {
        FileName = localFile.FileName;
        BackupFileSize = remoteFile.FileSize.Bytes().ToString();
        BackupLastModified = FormatDate(remoteFile.FileDateModified);
        CurrentFileSize = localFile.FileSize.Bytes().ToString();
        CurrentLastModified = FormatDate(localFile.FileDateModified);
    }

    // Keeps the seconds, because the two versions can be close together.
    private static string FormatDate(DateTime date) => date.ToString("G", CultureInfo.CurrentCulture);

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
