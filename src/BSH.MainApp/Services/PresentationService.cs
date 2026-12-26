// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using System.Reflection;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Controls;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels;
using BSH.MainApp.ViewModels.Windows;
using BSH.MainApp.Windows;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Popups;
using Serilog;

namespace BSH.MainApp.Services;

public class PresentationService : IPresentationService
{
    private readonly IActivationService activationService;
    private readonly SetupRouting setupRouting;
    private readonly INavigationService navigationService;
    private readonly Func<bool> isShellNavigationEnabled;
    private StatusWindow? statusWindow;

    public PresentationService(
        IActivationService activationService, SetupRouting setupRouting, INavigationService navigationService)
        : this(activationService, setupRouting, navigationService, static () => App.MainWindow.ViewModel.IsShellNavigationEnabled)
    {
    }

    internal PresentationService(
        IActivationService activationService, SetupRouting setupRouting, INavigationService navigationService,
        Func<bool> isShellNavigationEnabled)
    {
        this.activationService = activationService;
        this.setupRouting = setupRouting;
        this.navigationService = navigationService;
        this.isShellNavigationEnabled = isShellNavigationEnabled;
    }

    public async Task ShowStatusWindowAsync()
    {
        await App.MainWindow.DispatcherQueue.EnqueueAsync(() =>
        {
            CloseStatusWindowCore();

            statusWindow = new StatusWindow();
            statusWindow.Activate();
            statusWindow.CenterOnMainWindow();
        });
    }

    public async Task<TaskCompleteAction> CloseStatusWindowAsync()
    {
        var action = TaskCompleteAction.NoAction;
        if (statusWindow == null)
        {
            return action;
        }

        await statusWindow.DispatcherQueue.EnqueueAsync(() =>
        {
            action = CloseStatusWindowCore();
        });

        return action;
    }

    private TaskCompleteAction CloseStatusWindowCore()
    {
        if (statusWindow == null)
        {
            return TaskCompleteAction.NoAction;
        }

        var window = statusWindow;
        statusWindow = null;

        var action = window.ViewModel.SelectedCompletionAction;
        window.ViewModel.Detach();
        App.GetService<IStatusService>().RemoveObserver(window.ViewModel);
        window.Close();
        return action;
    }

    public Task ShowMainWindowAsync()
    {
        setupRouting.NavigateForStartup();
        activationService.ShowMainWindow();
        return Task.CompletedTask;
    }

    public Task ShowBackupBrowserWindowAsync()
    {
        activationService.ShowMainWindow();
        if (isShellNavigationEnabled())
        {
            navigationService.NavigateTo(typeof(BrowserViewModel).FullName!);
        }

        return Task.CompletedTask;
    }

    public async Task ShowAboutWindowAsync()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";

        await ShowMessageBoxAsync(
            "Support_About".GetLocalizedOrKey(),
            string.Format("Support_About_Text".GetLocalizedOrKey(), version),
            [new UICommand("MsgBox_OK".GetLocalizedOrKey())]);
    }

    public Task OpenHelpSupportAsync()
    {
        OpenShellTarget("https://www.brightbits.de/?pk_campaign=software_link&pk_kwd=menu_help&pk_source=bsh-3");
        return Task.CompletedTask;
    }

    public Task OpenCurrentEventLogAsync()
    {
        OpenShellTarget(AppEventLog.GetCurrentFilePath(App.DatabaseFile, DateTime.Now));
        return Task.CompletedTask;
    }

    public async Task ResetConfigurationAsync()
    {
        var result = await ShowMessageBoxAsync(
            "Support_ResetConfiguration_Title".GetLocalizedOrKey(),
            "Support_ResetConfiguration_Text".GetLocalizedOrKey(),
            [new UICommand("MsgBox_Yes".GetLocalizedOrKey()), new UICommand("MsgBox_No".GetLocalizedOrKey())],
            defaultCommandIndex: 0,
            cancelCommandIndex: 1);

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        await App.GetService<IOrchestrationService>().StopAsync(turnOff: true);

        DbClientFactory.ClosePool();
        DeleteDatabaseFiles(App.DatabaseFile);

        await App.GetService<IDbClientFactory>().InitializeAsync(App.DatabaseFile);
        await App.GetService<IConfigurationManager>().InitializeAsync();
        App.GetService<IStatusService>().Initialize();
        App.GetService<SetupRouting>().NavigateToSetup();
    }

    public async Task<(string? password, bool persist)> RequestPasswordAsync(ActionType action, bool previousWasWrong)
    {
        var viewModel = RequestPasswordViewModel.ForAction(action, previousWasWrong);
        return await ShowPasswordWindowAsync(viewModel) ? (viewModel.Password, viewModel.Persist ?? false) : (null, false);
    }

    public async Task<string?> RequestNewPasswordAsync()
    {
        var viewModel = RequestPasswordViewModel.ForNewPassword();
        return await ShowPasswordWindowAsync(viewModel) ? viewModel.Password : null;
    }

    private static async Task<bool> ShowPasswordWindowAsync(RequestPasswordViewModel viewModel)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(() => new RequestPasswordWindow(viewModel).ShowDialogAsync());
    }

    public async Task<RequestOverwriteResult> RequestOverwriteAsync(FileTableRow localFile, FileTableRow remoteFile)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new RequestFileOverwriteWindow();
            return await dialog.ShowDialogAsync(localFile, remoteFile);
        });
    }

    public async Task ShowErrorInsufficientDiskSpaceAsync(DiskSpaceShortage shortage)
    {
        await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var window = new InsufficientDiskSpaceWindow(new InsufficientDiskSpaceViewModel(shortage));
            if (await window.ShowDialogAsync())
            {
                await ShowBackupBrowserWindowAsync();
            }
        });
    }

    public async Task<BackupFolderChange> ShowChangeBackupFolderWindowAsync(string currentFolder, string newFolder)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(
            () => new ChangeBackupFolderWindow(new ChangeBackupFolderViewModel(currentFolder, newFolder)).ShowDialogAsync());
    }

    public async Task ShowFileExceptionsAsync(IReadOnlyCollection<FileExceptionEntry> files, ActionType action)
    {
        await ShowFileErrorsDialogAsync(new FileErrorReport(action, CreateFileErrorItems(files)));
    }

    public async Task ShowLastBackupFailedFilesAsync(LastBackupResult result)
    {
        await ShowFileErrorsDialogAsync(new FileErrorReport(ActionType.Backup, CreateFileErrorItems(result), result.FailedFileCount));
    }

    internal static IReadOnlyList<FileErrorItem> CreateFileErrorItems(IEnumerable<FileExceptionEntry> files) =>
        files.Select(entry => new FileErrorItem(
            entry.File?.FileNamePath(), GetExceptionMessage(entry), FileErrorClassifier.Classify(entry.Exception))).ToList();

    internal static IReadOnlyList<FileErrorItem> CreateFileErrorItems(LastBackupResult result) =>
        result.FailedFiles.Select(file => new FileErrorItem(file.Path, file.Message, file.Reason)).ToList();

    private static async Task ShowFileErrorsDialogAsync(FileErrorReport report)
    {
        if (report.Groups.Count == 0)
        {
            return;
        }

        await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = App.MainWindow.Content.XamlRoot,
                Title = report.Title,
                Content = new FileErrorList(report),
                PrimaryButtonText = "Status_FailedFiles_Copy".GetLocalizedOrKey(),
                CloseButtonText = "MsgBox_OK".GetLocalizedOrKey(),
                DefaultButton = ContentDialogButton.Close
            };

            // The default maximum of 548 is too narrow for full paths.
            dialog.Resources["ContentDialogMaxWidth"] = 680d;

            dialog.PrimaryButtonClick += (_, args) =>
            {
                args.Cancel = true;
                if (TryCopyToClipboard(report.ToText()))
                {
                    dialog.PrimaryButtonText = "Status_FailedFiles_Copied".GetLocalizedOrKey();
                }
            };

            await dialog.ShowAsync();
        });
    }

    private static bool TryCopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            return true;
        }
        catch (Exception ex)
        {
            // Another program can block the clipboard. The button keeps its text, so the user can try again.
            Log.Warning(ex, "The file error report could not be copied to the clipboard.");
            return false;
        }
    }

    public async Task<(bool, NewBackupViewModel)> ShowCreateBackupWindowAsync()
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new NewBackupWindow();
            return (await dialog.ShowDialogAsync(), dialog.ViewModel);
        });
    }

    public async Task<(bool, EditBackupViewModel)> ShowEditBackupWindowAsync(EditBackupViewModel backupViewModel)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new EditBackupWindow();
            dialog.ViewModel.Title = backupViewModel.Title;
            dialog.ViewModel.Description = backupViewModel.Description;
            return (await dialog.ShowDialogAsync(), dialog.ViewModel);
        });
    }

    public async Task<bool> ShowDeleteBackupWindowAsync()
    {
        var messageBoxResult = await ShowMessageBoxAsync("Browser_DeleteBackup_Title".GetLocalizedOrKey(), "Browser_DeleteBackup_Confirm".GetLocalizedOrKey(), new List<IUICommand> { new UICommand("MsgBox_Yes".GetLocalizedOrKey()), new UICommand("MsgBox_No".GetLocalizedOrKey()) });
        return messageBoxResult == ContentDialogResult.Primary;
    }

    public async Task<ContentDialogResult> ShowMessageBoxAsync(string title, string content, IList<IUICommand>? commands, uint defaultCommandIndex = 0, uint cancelCommandIndex = 1)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            ValidateCommands(commands);

            // A dialog inside a hidden main window can't be seen or answered, and the job would wait for it.
            if (commands == null && !App.MainWindow.IsOnScreen())
            {
                await Task.Run(() => NativeMessage.Show(title, content));
                return ContentDialogResult.Primary;
            }

            var (defaultCommand, secondaryCommand, cancelCommand) = ResolveCommands(commands, defaultCommandIndex, cancelCommandIndex);
            var dialog = BuildDialog(title, content, defaultCommand, secondaryCommand, cancelCommand);
            var result = await dialog.ShowAsync();
            InvokeCommandForResult(result, defaultCommand, secondaryCommand, cancelCommand);
            return result;
        });
    }

    private static void ValidateCommands(IList<IUICommand>? commands)
    {
        if (commands != null && commands.Count > 3)
        {
            throw new InvalidOperationException("A maximum of 3 commands can be specified");
        }
    }

    private static (IUICommand defaultCommand, IUICommand? secondaryCommand, IUICommand? cancelCommand) ResolveCommands(
        IList<IUICommand>? commands,
        uint defaultCommandIndex,
        uint cancelCommandIndex)
    {
        IUICommand defaultCommand = new UICommand("MsgBox_OK".GetLocalizedOrKey());
        IUICommand? cancelCommand = null;

        if (commands == null)
        {
            return (defaultCommand, null, cancelCommand);
        }

        defaultCommand = commands.Count > defaultCommandIndex
            ? commands[(int)defaultCommandIndex]
            : commands.FirstOrDefault() ?? defaultCommand;

        cancelCommand = commands.Count > cancelCommandIndex
            ? commands[(int)cancelCommandIndex]
            : null;

        var secondaryCommand = commands.FirstOrDefault(c => c != defaultCommand && c != cancelCommand);
        return (defaultCommand, secondaryCommand, cancelCommand);
    }

    private static ContentDialog BuildDialog(
        string title,
        string content,
        IUICommand defaultCommand,
        IUICommand? secondaryCommand,
        IUICommand? cancelCommand)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = App.MainWindow.Content.XamlRoot,
            Content = new TextBlock { Text = content },
            Title = title,
            PrimaryButtonText = defaultCommand.Label
        };

        if (secondaryCommand != null)
        {
            dialog.SecondaryButtonText = secondaryCommand.Label;
        }

        if (cancelCommand != null)
        {
            dialog.CloseButtonText = cancelCommand.Label;
        }

        return dialog;
    }

    private static void InvokeCommandForResult(
        ContentDialogResult result,
        IUICommand defaultCommand,
        IUICommand? secondaryCommand,
        IUICommand? cancelCommand)
    {
        var command = result switch
        {
            ContentDialogResult.Primary => defaultCommand,
            ContentDialogResult.Secondary => secondaryCommand,
            ContentDialogResult.None => cancelCommand,
            _ => null
        };

        command?.Invoked?.Invoke(command);
    }

    internal static string GetExceptionMessage(FileExceptionEntry entry)
    {
        // Engine texts always use the German culture set in App, so take this one from the app's resources.
        if (entry.Exception is DatabaseFileNotUpdatedException)
        {
            return "Status_DatabaseNotUpdated_Text".GetLocalizedOrKey();
        }

        if (entry.Exception is FileNotProcessedException && entry.Exception.InnerException != null)
        {
            return entry.Exception.InnerException.Message;
        }

        return entry.Exception.Message;
    }

    private static void OpenShellTarget(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            // Opening support/log targets is best-effort, matching legacy behavior.
            Log.Warning(ex, "PresentationService.OpenShellTarget ignored an exception.");
        }
    }

    private static void DeleteDatabaseFiles(string databaseFile)
    {
        foreach (var path in new[] { databaseFile, databaseFile + "-wal", databaseFile + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public async Task ShowExcludeFileFolderWindowAsync()
    {
        await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new FilterWindow();
            await dialog.ShowDialogAsync();
        });
    }

    public async Task ShowCompressionExclusionsWindowAsync()
    {
        await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new CompressionExclusionsWindow();
            await dialog.ShowDialogAsync();
        });
    }

    public async Task ShowScheduleEditorWindowAsync()
    {
        await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new ScheduleEditorWindow();
            await dialog.ShowDialogAsync();
        });
    }

    public async Task<bool> ShowSwitchStorageWindowAsync()
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var dialog = new SwitchStorageWindow();
            return await dialog.ShowDialogAsync();
        });
    }
}
