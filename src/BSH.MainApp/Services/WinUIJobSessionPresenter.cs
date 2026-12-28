// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime.Ports;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;

namespace BSH.MainApp.Services;

/// <summary>
/// WinUI implementation of <see cref="IJobSessionPresenter"/> using existing presentation
/// and status services.
/// </summary>
public sealed class WinUIJobSessionPresenter : IJobSessionPresenter
{
    private readonly Action cancelAction;
    private readonly ICompletionActionService completionActionService;
    private readonly IPresentationService presentationService;
    private readonly IStatusService statusService;
    private bool statusWindowShown;
    private bool passwordWasWrong;

    public WinUIJobSessionPresenter(
        IPresentationService presentationService,
        IStatusService statusService,
        Action cancelAction,
        ICompletionActionService completionActionService)
    {
        ArgumentNullException.ThrowIfNull(presentationService);
        ArgumentNullException.ThrowIfNull(statusService);
        ArgumentNullException.ThrowIfNull(cancelAction);
        ArgumentNullException.ThrowIfNull(completionActionService);

        this.cancelAction = cancelAction;
        this.completionActionService = completionActionService;
        this.presentationService = presentationService;
        this.statusService = statusService;
    }

    public async Task ShowStatusWindowAsync()
    {
        await presentationService.ShowStatusWindowAsync();
        statusWindowShown = true;
    }

    public async Task CompleteAsync(bool triggerShutdown = false, bool honorCompletionActions = true)
    {
        var action = TaskCompleteAction.NoAction;
        if (statusWindowShown)
        {
            action = await presentationService.CloseStatusWindowAsync();
            statusWindowShown = false;
        }

        var completionAction = ResolveCompletionAction(triggerShutdown, honorCompletionActions, action);
        if (completionAction != TaskCompleteAction.NoAction)
        {
            await completionActionService.ExecuteAsync(completionAction);
        }
    }

    /// <summary>
    /// The job did not start, so the status window is empty. It stays on top and would cover the message.
    /// </summary>
    private async Task CloseUnusedStatusWindowAsync()
    {
        if (statusWindowShown)
        {
            await presentationService.CloseStatusWindowAsync();
            statusWindowShown = false;
        }
    }

    private static TaskCompleteAction ResolveCompletionAction(
        bool triggerShutdown,
        bool honorCompletionActions,
        TaskCompleteAction selectedAction)
    {
        if (triggerShutdown)
        {
            return TaskCompleteAction.ShutdownPC;
        }

        return honorCompletionActions ? selectedAction : TaskCompleteAction.NoAction;
    }

    public async Task ShowErrorTaskRunningAsync()
    {
        await CloseUnusedStatusWindowAsync();
        await presentationService.ShowMessageBoxAsync(
            "MSG_TASK_RUNNING_TITLE".GetLocalizedOrKey(),
            "MSG_TASK_RUNNING_TEXT".GetLocalizedOrKey(),
            null,
            severity: MessageSeverity.Warning);
    }

    public async Task ShowErrorDeviceNotReadyAsync()
    {
        await CloseUnusedStatusWindowAsync();
        await presentationService.ShowMessageBoxAsync(
            "MSG_BACKUP_DEVICE_NOT_READY_TITLE".GetLocalizedOrKey(),
            "MSG_BACKUP_DEVICE_NOT_READY_TEXT".GetLocalizedOrKey(),
            null,
            severity: MessageSeverity.Warning);
    }

    public async Task ShowErrorPasswordRequiredAsync()
    {
        await CloseUnusedStatusWindowAsync();
        await presentationService.ShowMessageBoxAsync(
            "Password_Required_Title".GetLocalizedOrKey(),
            "Password_Required_Text".GetLocalizedOrKey(),
            null,
            severity: MessageSeverity.Warning);
    }

    public async Task<JobSessionPasswordRequest> RequestPasswordAsync(ActionType action)
    {
        var previousWasWrong = passwordWasWrong;
        passwordWasWrong = false;

        var (password, persist) = await presentationService.RequestPasswordAsync(action, previousWasWrong);
        return new JobSessionPasswordRequest(password, persist);
    }

    public Task ShowErrorPasswordWrongAsync()
    {
        // The engine asks again right away, and that prompt shows the error.
        passwordWasWrong = true;
        return Task.CompletedTask;
    }

    public FileOverwrite ResolveBatchOverwriteChoice(FileOverwrite currentOverwrite)
    {
        return statusService.LastFileOverwriteChoice switch
        {
            RequestOverwriteResult.OverwriteAll => FileOverwrite.Overwrite,
            RequestOverwriteResult.NoOverwriteAll => FileOverwrite.DontCopy,
            _ => currentOverwrite
        };
    }

    public void ReportAction(ActionType action, bool silent) => statusService.ReportAction(action, silent);

    public void ReportState(JobState jobState) => statusService.ReportState(jobState);

    public void ReportStatus(string title, string text) => statusService.ReportStatus(title, text);

    public void ReportProgress(int total, int current) => statusService.ReportProgress(total, current);

    public void ReportFileProgress(string file) => statusService.ReportFileProgress(file);

    public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent) => statusService.ReportExceptions(files, silent);

    public async Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile)
    {
        var result = await statusService.RequestOverwrite(localFile, remoteFile);
        if (result != RequestOverwriteResult.None)
        {
            return result;
        }

        cancelAction();
        return RequestOverwriteResult.NoOverwrite;
    }

    public void ReportInsufficientDiskSpace(long requiredBytes) => statusService.ReportInsufficientDiskSpace(requiredBytes);

    public Task RequestShowErrorInsufficientDiskSpaceAsync() => statusService.RequestShowErrorInsufficientDiskSpaceAsync();
}
