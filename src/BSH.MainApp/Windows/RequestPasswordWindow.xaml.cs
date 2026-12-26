// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace BSH.MainApp.Windows;

/// <summary>
/// Asks for the backup password in its own window, because the main window can be hidden in the tray.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class RequestPasswordWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public RequestPasswordViewModel ViewModel { get; }

    public RequestPasswordWindow(RequestPasswordViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Title = viewModel.Title;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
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

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        FitHeightToContent();
        this.CenterOnMainWindow();
        PasswordInput.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// The height depends on the texts, the error message and the text size set in Windows.
    /// </summary>
    private void FitHeightToContent()
    {
        RootGrid.Measure(new Size(RootGrid.ActualWidth, double.PositiveInfinity));
        var height = RootGrid.DesiredSize.Height * RootGrid.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new SizeInt32(AppWindow.ClientSize.Width, (int)Math.Ceiling(height)));
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Only grow for a new error. Shrinking while the user corrects the password would move the buttons.
        if (e.PropertyName == nameof(ViewModel.HasError) && ViewModel.HasError)
        {
            RepeatedPasswordInput.Focus(FocusState.Programmatic);
            // The bindings update the error text first.
            DispatcherQueue.TryEnqueue(FitHeightToContent);
        }
    }

    private void PasswordInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        if (ViewModel.ConfirmCommand.CanExecute(null))
        {
            ViewModel.ConfirmCommand.Execute(null);
        }
        else if (ViewModel.IsNewPassword && !string.IsNullOrEmpty(ViewModel.Password))
        {
            RepeatedPasswordInput.Focus(FocusState.Programmatic);
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closeHandler.HandleClosed(ViewModel.OnWindowClosed);
    }
}
