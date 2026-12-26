// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using Brightbits.BSH.Engine.Contracts;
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

    public IReadOnlyList<SourceFolderSelectionViewModel> SourceFolders { get; }

    public bool HasSourceFolders => SourceFolders.Count > 0;

    /// <summary>
    /// The selected folders in the format of <see cref="IConfigurationManager.SourceFolder"/>.
    /// </summary>
    public string SelectedSourceFolders => string.Join("|", SourceFolders.Where(folder => folder.IsSelected).Select(folder => folder.Path));

    public NewBackupViewModel(IConfigurationManager configurationManager)
    {
        SourceFolders = (configurationManager.SourceFolder ?? string.Empty)
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => new SourceFolderSelectionViewModel(path))
            .ToList();

        foreach (var folder in SourceFolders)
        {
            folder.PropertyChanged += OnSourceFolderChanged;
        }
    }

    private void OnSourceFolderChanged(object? sender, PropertyChangedEventArgs e)
    {
        StartBackupCommand.NotifyCanExecuteChanged();
    }

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    // The engine backs up every source folder when it gets an empty selection. Without any
    // configured folder, the backup may start so that the engine reports the missing source.
    private bool CanStartBackup() => !HasSourceFolders || SourceFolders.Any(folder => folder.IsSelected);

    [RelayCommand(CanExecute = nameof(CanStartBackup))]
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
