// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;

namespace BSH.MainApp.Windows;

[ExcludeFromCodeCoverage]
public sealed partial class ChangeBackupFolderWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public ChangeBackupFolderViewModel ViewModel { get; }

    public ChangeBackupFolderWindow(ChangeBackupFolderViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Closed += OnClosed;
    }

    public Task<BackupFolderChange> ShowDialogAsync()
    {
        this.MakeModalToMainWindow();
        Activate();
        this.CenterOnMainWindow();
        return closeHandler.AwaitThenCloseAsync(ViewModel.TaskCompletionSource.Task, Close);
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        this.FitHeightToContent(RootGrid);
        this.CenterOnMainWindow();

        // Enter must not move files by accident.
        CancelButton.Focus(FocusState.Programmatic);
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closeHandler.HandleClosed(ViewModel.OnWindowClosed);
    }
}
