// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Popups;

namespace BSH.MainApp.Contracts.Services;

public interface IPresentationService
{
    Task<TaskCompleteAction> CloseStatusWindowAsync();
    Task OpenCurrentEventLogAsync();
    Task OpenHelpSupportAsync();
    /// <summary>
    /// Asks for the password of the encrypted backups and names the action that needs it.
    /// </summary>
    Task<(string? password, bool persist)> RequestPasswordAsync(ActionType action, bool previousWasWrong);

    /// <summary>
    /// Asks for a password to encrypt future backups. Returns null if the user cancels.
    /// </summary>
    Task<string?> RequestNewPasswordAsync();
    Task<RequestOverwriteResult> RequestOverwriteAsync(FileTableRow localFile, FileTableRow remoteFile);
    Task ResetConfigurationAsync();
    Task ShowAboutWindowAsync();
    Task ShowBackupBrowserWindowAsync();
    Task ShowCompressionExclusionsWindowAsync();
    Task<(bool, NewBackupViewModel)> ShowCreateBackupWindowAsync();
    Task<(bool, EditBackupViewModel)> ShowEditBackupWindowAsync(EditBackupViewModel backupViewModel);
    Task<bool> ShowDeleteBackupWindowAsync();
    Task ShowErrorInsufficientDiskSpaceAsync(DiskSpaceShortage shortage);

    /// <summary>
    /// Asks what happens to the existing backups when the backup folder changes.
    /// </summary>
    Task<BackupFolderChange> ShowChangeBackupFolderWindowAsync(string currentFolder, string newFolder);
    Task ShowFileExceptionsAsync(IReadOnlyCollection<FileExceptionEntry> files, ActionType action);
    Task ShowLastBackupFailedFilesAsync(LastBackupResult result);

    /// <summary>
    /// Returns false while the main window is hidden in the tray or minimized.
    /// </summary>
    Task<bool> IsMainWindowOnScreenAsync();
    Task ShowMainWindowAsync();
    Task ShowStatusWindowAsync();
    Task<ContentDialogResult> ShowMessageBoxAsync(string title, string content, IList<IUICommand>? commands, uint defaultCommandIndex = 0, uint cancelCommandIndex = 1, MessageSeverity severity = MessageSeverity.Information);

    /// <summary>
    /// Returns false if the user wants to exit the app.
    /// </summary>
    Task<bool> ShowUnexpectedErrorAsync(UnexpectedErrorReport report);
    Task ShowExcludeFileFolderWindowAsync();
    Task ShowScheduleEditorWindowAsync();
    Task<bool> ShowSwitchStorageWindowAsync();
}
