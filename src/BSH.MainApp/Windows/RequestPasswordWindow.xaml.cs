// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace BSH.MainApp.Windows;

/// <summary>
/// Asks for the backup password in its own window, because the main window can be hidden in the tray.
/// </summary>
public sealed partial class RequestPasswordWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public RequestPasswordViewModel ViewModel { get; } = new RequestPasswordViewModel();

    public RequestPasswordWindow()
    {
        InitializeComponent();
        Closed += OnClosed;
    }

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

    private void PasswordInput_Loaded(object sender, RoutedEventArgs e)
    {
        ((PasswordBox)sender).Focus(FocusState.Programmatic);
    }

    private void PasswordInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.ConfirmCommand.Execute(null);
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closeHandler.HandleClosed(ViewModel.OnWindowClosed);
    }
}
