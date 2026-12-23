// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;

namespace BSH.MainApp.Windows;

public sealed partial class SwitchStorageWindow : WindowEx
{
    private bool closeRequested;

    public SwitchStorageViewModel ViewModel { get; } = App.GetService<SwitchStorageViewModel>();

    public SwitchStorageWindow()
    {
        InitializeComponent();
        this.MakeModalToMainWindow();
        ((FrameworkElement)Content).DataContext = ViewModel;
        ViewModel.ConfirmWithoutOldMediumAsync = ConfirmWithoutOldMediumAsync;
        AppWindow.Closing += (_, args) => args.Cancel = ViewModel.IsSwitching;
        Closed += OnClosed;
    }

    public async Task<bool> ShowDialogAsync()
    {
        ViewModel.Initialize();

        Activate();
        this.CenterOnMainWindow();
        var result = await ViewModel.TaskCompletionSource.Task;

        if (!closeRequested)
        {
            Close();
        }

        return result;
    }

    /// <summary>
    /// Shown in this window, because the main window is disabled while this one is open.
    /// </summary>
    private async Task<bool> ConfirmWithoutOldMediumAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "SwitchStorage_OldMedium_Title".GetLocalizedOrKey(),
            Content = new TextBlock
            {
                Text = "SwitchStorage_OldMedium_Text".GetLocalizedOrKey(),
                TextWrapping = TextWrapping.WrapWholeWords
            },
            PrimaryButtonText = "SwitchStorage_OldMedium_Continue".GetLocalizedOrKey(),
            CloseButtonText = "MsgBox_Cancel".GetLocalizedOrKey(),
            DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closeRequested = true;
        ViewModel.TaskCompletionSource.TrySetResult(false);
    }
}
