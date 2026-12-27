// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BSH.MainApp.Windows;

[ExcludeFromCodeCoverage]
public sealed partial class DeleteBackupsWindow : WinUIEx.WindowEx
{
    private readonly ModalCloseHandler closeHandler = new();

    public DeleteBackupsViewModel ViewModel { get; }

    public DeleteBackupsWindow(DeleteBackupsViewModel viewModel)
    {
        ViewModel = viewModel;
        ViewModel.ConfirmAsync = ConfirmAsync;
        InitializeComponent();
        Closed += OnClosed;
    }

    /// <summary>
    /// Returns true if the user confirmed to delete the selected backups.
    /// </summary>
    public Task<bool> ShowDialogAsync()
    {
        this.MakeModalToMainWindow();
        Activate();
        this.CenterOnMainWindow();
        return closeHandler.AwaitThenCloseAsync(ViewModel.TaskCompletionSource.Task, Close);
    }

    private async Task<bool> ConfirmAsync(string text)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "Browser_DeleteBackups_ConfirmTitle".GetLocalizedOrKey(),
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "MsgBox_Delete".GetLocalizedOrKey(),
            CloseButtonText = "MsgBox_Cancel".GetLocalizedOrKey(),

            // Enter must not delete backups by accident.
            DefaultButton = ContentDialogButton.Close
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        BackupList.Focus(FocusState.Programmatic);
    }

    private void BackupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ViewModel.SetSelection(BackupList.SelectedItems.Cast<DeletableBackup>());
    }

    private void SelectAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        // The click already changed the box, so decide by the selection of the list.
        if (ViewModel.AreAllSelected == true)
        {
            BackupList.SelectedItems.Clear();
        }
        else
        {
            BackupList.SelectAll();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        closeHandler.HandleClosed(ViewModel.OnWindowClosed);
    }
}
