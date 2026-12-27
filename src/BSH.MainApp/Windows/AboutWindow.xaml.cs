// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;

namespace BSH.MainApp.Windows;

[ExcludeFromCodeCoverage]
public sealed partial class AboutWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public AboutViewModel ViewModel { get; }

    public AboutWindow(AboutViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Closed += (_, _) => closeHandler.HandleClosed(() => ViewModel.CloseCommand.Execute(null));
    }

    public Task<bool> ShowDialogAsync()
    {
        this.MakeModalToMainWindow();
        Activate();
        this.CenterOnMainWindow();
        return closeHandler.AwaitThenCloseAsync(ViewModel.TaskCompletionSource.Task, Close);
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        CloseButton.Focus(FocusState.Programmatic);
    }
}
