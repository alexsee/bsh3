// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;

namespace BSH.MainApp.Windows;

/// <summary>
/// Tells the user in its own window that a backup ran out of space, because the main window can be hidden in the tray.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class InsufficientDiskSpaceWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public InsufficientDiskSpaceViewModel ViewModel { get; }

    public InsufficientDiskSpaceWindow(InsufficientDiskSpaceViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Closed += OnClosed;
    }

    /// <summary>
    /// Returns true if the user wants to manage the backups.
    /// </summary>
    public Task<bool> ShowDialogAsync()
    {
        // A minimized main window also hides the windows it owns, and a hidden one has nothing to block.
        if (App.MainWindow.IsOnScreen())
        {
            this.MakeModalToMainWindow();
        }

        Activate();
        this.CenterOnMainWindow();
        return closeHandler.AwaitThenCloseAsync(ViewModel.TaskCompletionSource.Task, Close);
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        this.FitHeightToContent(RootGrid);
        this.CenterOnMainWindow();
        CloseButton.Focus(FocusState.Programmatic);
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closeHandler.HandleClosed(ViewModel.OnWindowClosed);
    }
}
