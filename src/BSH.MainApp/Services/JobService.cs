// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Runtime.Ports;
using BSH.MainApp.Contracts.Services;
using Serilog;

namespace BSH.MainApp.Services;

public class JobService : IJobService, IDisposable
{
    private readonly ILogger _logger = Log.ForContext<JobService>();

    private readonly IBackupService backupService;

    private readonly IConfigurationManager configurationManager;
    private readonly IStatusService statusService;
    private readonly IPresentationService presentationService;
    private readonly ICompletionActionService completionActionService;
    private readonly Func<IWaitForMediaService> waitForMediaServiceFactory;
    private readonly JobRuntime jobRuntime;
    private readonly JobSessionRunner jobSessionRunner;
    private readonly WinUIJobSessionPresenter presenter;

    /// <summary>
    /// Initializes a new instance of the JobService given the BackupService and
    /// ConfigurationManager instance.
    /// </summary>
    /// <param name="backupService"></param>
    /// <param name="configurationManager"></param>
    public JobService(
        IBackupService backupService,
        IConfigurationManager configurationManager,
        IStatusService statusService,
        IPresentationService presentationService,
        ICompletionActionService completionActionService,
        IStoredPasswordAdapter storedPasswordAdapter,
        Func<IWaitForMediaService> waitForMediaServiceFactory)
    {
        ArgumentNullException.ThrowIfNull(waitForMediaServiceFactory);
        ArgumentNullException.ThrowIfNull(storedPasswordAdapter);

        this.backupService = backupService;
        this.configurationManager = configurationManager;
        this.statusService = statusService;
        this.presentationService = presentationService;
        this.completionActionService = completionActionService;
        this.waitForMediaServiceFactory = waitForMediaServiceFactory;

        this.jobRuntime = new JobRuntime(
            backupService,
            () => this.statusService.IsTaskRunning(),
            this.ShouldPromptForMedia,
            async (action, cancellationTokenSource) =>
            {
                var waitForMediaService = this.waitForMediaServiceFactory();
                return await waitForMediaService.ExecuteAsync(cancellationTokenSource, action.RequiresWriteAccess());
            });
        this.presenter = new WinUIJobSessionPresenter(this.presentationService, this.statusService, this.Cancel, this.completionActionService);
        this.jobSessionRunner = new JobSessionRunner(
            backupService,
            this.jobRuntime,
            () => this.configurationManager.Encrypt == 1,
            () => this.configurationManager.EncryptPassMD5,
            storedPasswordAdapter,
            new BackupResultRecorder(this.configurationManager));
    }

    private bool ShouldPromptForMedia(bool silent)
    {
        return configurationManager.Medium == "1"
            && (!silent || configurationManager.ShowWaitOnMediaAutoBackups == "1");
    }

    /// <summary>
    /// Cancels the current executed task.
    /// </summary>
    public void Cancel()
    {
        _logger.Debug("Cancellation of current task requested by user.");
        jobRuntime.Cancel();
    }

    /// <summary>
    /// Stops the current task because the backup system stops. An interrupted backup continues later.
    /// </summary>
    public void Interrupt()
    {
        _logger.Debug("Interruption of current task requested by the system.");
        jobRuntime.Interrupt();
    }

    /// <summary>
    /// Checks if the currently selected backup media is available.
    /// </summary>
    /// <param name="action">Specifies the action that should be checked.</param>
    /// <param name="silent">Specifies if no user visualization should be shown.</param>
    /// <returns>Returns true, if the backup media is available, otherwise false.</returns>
    public async Task<bool> CheckMediaAsync(ActionType action, bool silent = false)
    {
        return await jobRuntime.CheckMediaAsync(action, silent);
    }

    /// <summary>
    /// Runs a new backup task given the corresponding options.
    /// </summary>
    /// <param name="title">Specifies the title of the backup.</param>
    /// <param name="description">Specifies the description of the backup.</param>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <param name="fullBackup">Specifies if the backup should be a full backup.</param>
    /// <param name="shutdownPC">Specifies if the computer should be shut down after completion.</param>
    /// <param name="sourceFolders">Specifies the source folders to consider for the backup.</param>
    /// <param name="deferDiskSpaceError">Holds back the error for a full backup medium because the caller may retry.</param>
    /// <returns></returns>
    public async Task<JobSessionResult> CreateBackupAsync(string title, string description, bool statusDialog = true, bool fullBackup = false, bool shutdownPC = false, string sourceFolders = "", bool deferDiskSpaceError = false)
    {
        _logger.Debug("Backup task is started with title: {Title}, description: {Description}, statusDialog: {StatusDialog}, fullBackup: {FullBackup}",
            title, description, statusDialog, fullBackup);

        var result = await jobSessionRunner.RunSingleBackupAsync(title, description, presenter, statusDialog, fullBackup, sourceFolders, deferDiskSpaceError);
        if (!await HandleSessionStartAsync(result, "backup", statusDialog))
        {
            return result;
        }

        await presenter.CompleteAsync(triggerShutdown: shutdownPC && !result.Canceled, honorCompletionActions: !result.Canceled);
        return result;
    }

    /// <summary>
    /// Shows the disk-space error that a silent backup deferred.
    /// </summary>
    public Task ReportInsufficientDiskSpaceAsync(JobSessionResult result)
    {
        return JobSessionRunner.ReportInsufficientDiskSpaceAsync(result, presenter, silent: true);
    }

    /// <summary>
    /// Runs a restore backup task to restore an entire backup.
    /// </summary>
    /// <param name="version">Specifies the version to restore.</param>
    /// <param name="file">Specifies the file to restore.</param>
    /// <param name="destination">Specifies the destination to restore the files to.</param>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <returns></returns>
    public async Task RestoreBackupAsync(string version, string file, string destination, bool statusDialog = true)
    {
        _logger.Debug("Restore task for version {Version} and file \"{File}\" to \"{Destination}\" started.",
            version, file, destination);

        var result = await jobSessionRunner.RunSingleRestoreAsync(version, file, destination, presenter, statusDialog);
        if (!await HandleSessionStartAsync(result, "restore", statusDialog))
        {
            return;
        }

        await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
    }

    /// <summary>
    /// Runs a restore backup task with the specifies files and destination.
    /// </summary>
    /// <param name="version">Specifies the version to restore.</param>
    /// <param name="files">Specifies the files to restore.</param>
    /// <param name="destination">Specifies the destination to restore the files to.</param>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <returns></returns>
    public async Task RestoreBackupAsync(string version, List<string> files, string destination, bool statusDialog = true)
    {
        _logger.Debug("Restore task for version {Version} and {Files} files to \"{Destination}\" started.",
            version, files.Count, destination);
        var result = await jobSessionRunner.RunBatchRestoreAsync(version, files, destination, presenter, statusDialog);
        if (!await HandleSessionStartAsync(result, "restore", statusDialog))
        {
            return;
        }

        await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
    }

    /// <summary>
    /// Runs a delete backup task to delete a single version from the backup.
    /// </summary>
    /// <param name="version">Specifies the version to delete.</param>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <returns>The completion outcome of the delete session.</returns>
    public async Task<JobSessionResult> DeleteBackupAsync(string version, bool statusDialog = true)
    {
        _logger.Debug("Delete task started for version {Version}.", version);

        var result = await jobSessionRunner.RunSingleDeleteAsync(version, presenter, statusDialog);
        if (!await HandleSessionStartAsync(result, "delete", statusDialog))
        {
            return result;
        }

        await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
        return result;
    }

    /// <summary>
    /// Runs a delete backup task to delete multiple version from the backup.
    /// </summary>
    /// <param name="versions">Specifies the versions to delete.</param>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <returns>The completion outcome of the delete session.</returns>
    public async Task<JobSessionResult> DeleteBackupsAsync(List<string> versions, bool statusDialog = true)
    {
        _logger.Debug("Delete task started for {Versions} versions.", versions.Count);
        var result = await jobSessionRunner.RunBatchDeleteAsync(versions, presenter, statusDialog);
        if (!await HandleSessionStartAsync(result, "delete", statusDialog))
        {
            return result;
        }

        await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
        return result;
    }

    /// <summary>
    /// Runs a new delete single file task which deletes files in backups given the 
    /// corresponding filters. When <paramref name="versionIds"/> is provided, only those
    /// backup versions are targeted; otherwise the file is removed from all backups.
    /// </summary>
    /// <param name="fileFilter">Specifies the files to delete.</param>
    /// <param name="folderFilter">Specifies the folders to delete.</param>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <param name="versionIds">Optional version IDs to scope the delete.</param>
    /// <returns></returns>
    public async Task DeleteSingleFileAsync(string fileFilter, string folderFilter, bool statusDialog = true, IReadOnlyList<int>? versionIds = null)
    {
        _logger.Debug("Delete task started for file and folder filter.");

        var result = await jobSessionRunner.RunSingleDeleteSingleAsync(fileFilter, folderFilter, presenter, statusDialog, versionIds);
        if (!await HandleSessionStartAsync(result, "delete", statusDialog))
        {
            return;
        }

        await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
    }

    public async Task DeleteSelectedFilesAsync(IReadOnlyList<DeleteContentTarget> targets)
    {
        var result = await jobSessionRunner.RunBatchDeleteSingleAsync(targets, presenter);
        if (await HandleSessionStartAsync(result, "delete", statusDialog: true))
        {
            await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
        }
    }

    /// <summary>
    /// Runs a modify backup task to edit the backup.
    /// </summary>
    /// <param name="statusDialog">Specifies if the user should be shown a status user interface.</param>
    /// <returns></returns>
    public async Task ModifyBackupAsync(bool statusDialog = true)
    {
        _logger.Debug("Modify task started.");

        var result = await jobSessionRunner.RunSingleModifyAsync(presenter, statusDialog);
        if (!await HandleSessionStartAsync(result, "modify", statusDialog))
        {
            return;
        }

        await presenter.CompleteAsync(honorCompletionActions: !result.Canceled);
    }

    /// <summary>
    /// Requests the password from the user by either showing a corresponding password window
    /// or returning the last used password if stored temporarily.
    /// </summary>
    /// <returns>Returns true, if the password was provided, otherwise false.</returns>
    public async Task<bool> RequestPassword()
    {
        return await jobSessionRunner.EnsurePasswordResolvedAsync(presenter);
    }

    public void Dispose()
    {
        jobRuntime.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<bool> HandleSessionStartAsync(JobSessionResult result, string operationName, bool statusDialog)
    {
        if (result.Started)
        {
            return true;
        }

        LogSingleOperationStartFailure(result.Failure, operationName);
        if (statusDialog)
        {
            await presenter.CompleteAsync(honorCompletionActions: false);
        }
        return false;
    }

    private void LogSingleOperationStartFailure(JobSessionStartFailure failure, string operationName)
    {
        switch (failure)
        {
            case JobSessionStartFailure.TaskRunning:
                _logger.Error("Another task is running, so the {OperationName} task will not be started.", operationName);
                break;
            case JobSessionStartFailure.DeviceNotReady:
                _logger.Error("Device is not ready, so the {OperationName} task will not be started.", operationName);
                break;
            case JobSessionStartFailure.PasswordRequired:
                _logger.Error("Password request was cancelled, so the {OperationName} task will not be started.", operationName);
                break;
        }
    }
}
