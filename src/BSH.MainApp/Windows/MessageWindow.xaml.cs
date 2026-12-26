// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace BSH.MainApp.Windows;

/// <summary>
/// Shows a message in its own window, because the main window can be hidden in the tray.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class MessageWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public MessageViewModel ViewModel { get; }

    public MessageWindow(MessageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Title = "AppDisplayName".GetLocalizedOrKey();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => closeHandler.HandleClosed(() => ViewModel.CancelCommand.Execute(null));
    }

    public Task<ContentDialogResult> ShowDialogAsync()
    {
        if (App.MainWindow.IsOnScreen() && !App.MainWindow.IsBlockedByDialog())
        {
            this.MakeModalToMainWindow();
        }
        else
        {
            // Without an owner, the message could open behind other windows.
            IsAlwaysOnTop = true;
        }

        Activate();
        this.CenterOnMainWindow();
        return closeHandler.AwaitThenCloseAsync(ViewModel.TaskCompletionSource.Task, Close);
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        this.FitHeightToContent(RootGrid);
        this.CenterOnMainWindow();
        DefaultButton.Focus(FocusState.Programmatic);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.AreDetailsVisible))
        {
            // The bindings show or hide the details first.
            DispatcherQueue.TryEnqueue(() => this.FitHeightToContent(RootGrid));
        }
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (ClipboardHelper.TryCopy(ViewModel.Details))
        {
            CopyButton.Content = "Status_FailedFiles_Copied".GetLocalizedOrKey();
        }
    }

    private void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.CancelCommand.Execute(null);
    }
}
