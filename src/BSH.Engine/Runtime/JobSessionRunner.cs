// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime.Ports;
using Brightbits.BSH.Engine.Security;

namespace Brightbits.BSH.Engine.Runtime;

public enum JobSessionStartFailure
{
    None = 0,
    TaskRunning = 1,
    DeviceNotReady = 2,
    PasswordRequired = 3
}

/// <summary>
/// Represents the outcome of running a job session.
/// </summary>
public readonly struct JobSessionResult
{
    /// <summary>
    /// Gets a value indicating whether the job session was prepared and started.
    /// </summary>
    public bool Started { get; init; }

    /// <summary>
    /// Gets a value indicating whether cancellation was requested for the running session.
    /// </summary>
    public bool Canceled { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session completed with one or more reported errors.
    /// </summary>
    public bool HasErrors { get; init; }

    /// <summary>
    /// Gets a value indicating whether the session started and completed without cancellation or errors.
    /// </summary>
    public bool Succeeded => Started && !Canceled && !HasErrors;

    /// <summary>
    /// Gets a value indicating whether the backup failed because the backup medium is too full.
    /// False when the user canceled the backup.
    /// </summary>
    public bool InsufficientDiskSpace { get; init; }

    /// <summary>
    /// Gets the estimated space the backup needs, or 0 when unknown. Set with <see cref="InsufficientDiskSpace"/>.
    /// </summary>
    public long RequiredDiskSpaceBytes { get; init; }

    /// <summary>
    /// Gets a value indicating whether a new backup version was stored on the medium although some files
    /// failed. False when no version was saved or a whole source folder could not be read.
    /// </summary>
    public bool SavedWithFileErrors { get; init; }

    /// <summary>
    /// Gets the startup failure reason when the session could not be started.
    /// </summary>
    public JobSessionStartFailure Failure { get; init; }
}

/// <summary>
/// Executes shared job-session orchestration flows on top of <see cref="JobRuntime"/>
/// and <see cref="IBackupService"/>.
/// </summary>
public sealed class JobSessionRunner
{
    private readonly IBackupService backupService;
    private readonly JobRuntime jobRuntime;
    private readonly Func<bool> shouldResolvePassword;
    private readonly Func<string> expectedPasswordHashProvider;
    private readonly IStoredPasswordAdapter storedPasswordAdapter;
    private readonly BackupResultRecorder backupResultRecorder;

    /// <summary>
    /// Initializes a new instance of the <see cref="JobSessionRunner"/> class.
    /// </summary>
    /// <param name="backupService">Backup engine service used to execute backup operations.</param>
    /// <param name="jobRuntime">Shared runtime responsible for session preparation and cancellation lifecycle.</param>
    /// <param name="backupResultRecorder">Optional recorder that persists the outcome of each backup run.</param>
    public JobSessionRunner(IBackupService backupService, JobRuntime jobRuntime, Func<bool> shouldResolvePassword = null, Func<string> expectedPasswordHashProvider = null, IStoredPasswordAdapter storedPasswordAdapter = null, BackupResultRecorder backupResultRecorder = null)
    {
        ArgumentNullException.ThrowIfNull(backupService);
        ArgumentNullException.ThrowIfNull(jobRuntime);

        this.backupService = backupService;
        this.jobRuntime = jobRuntime;
        this.shouldResolvePassword = shouldResolvePassword ?? (() => false);
        this.expectedPasswordHashProvider = expectedPasswordHashProvider ?? (() => string.Empty);
        this.storedPasswordAdapter = storedPasswordAdapter;
        this.backupResultRecorder = backupResultRecorder;
    }

    /// <summary>
    /// Runs a single-backup session with full error handling and user dialogs.
    /// </summary>
    /// <param name="deferDiskSpaceError">
    /// Holds back the error for a full backup medium because the caller may retry. The caller then shows it
    /// with <see cref="ReportInsufficientDiskSpaceAsync"/>.
    /// </param>
    public async Task<JobSessionResult> RunSingleBackupAsync(
        string title,
        string description,
        IJobSessionPresenter presenter,
        bool statusDialog = true,
        bool fullBackup = false,
        string sourceFolders = "",
        bool deferDiskSpaceError = false)
    {
        var checkpoint = backupResultRecorder?.CaptureCheckpoint();
        BackupSessionObservation observation = null;

        var result = await RunSingleOperationAsync(
            ActionType.Backup,
            presenter,
            statusDialog,
            requirePassword: true,
            async (jobReport, cancellationToken) =>
            {
                await backupService.StartBackup(title, description, jobReport, cancellationToken, fullBackup, sourceFolders, !statusDialog, jobRuntime.InterruptToken);
            },
            completed => observation = completed,
            deferDiskSpaceError);

        backupResultRecorder?.Record(checkpoint, observation ?? new BackupSessionObservation { Result = result });
        if (backupResultRecorder != null && (result.Started || result.Failure == JobSessionStartFailure.DeviceNotReady))
        {
            if (!result.Started)
            {
                presenter.ReportAction(ActionType.Backup, !statusDialog);
            }
            // Completion observers refresh the overview, so publish only after the result is saved.
            var finalState = result switch
            {
                { Canceled: true } => JobState.CANCELED,
                { InsufficientDiskSpace: true } when deferDiskSpaceError => JobState.CANCELED,
                { Succeeded: true } => JobState.FINISHED,
                _ => JobState.ERROR
            };
            presenter.ReportState(finalState);
        }
        return result;
    }

    /// <summary>
    /// Shows the disk-space error that <see cref="RunSingleBackupAsync"/> deferred.
    /// </summary>
    public static async Task ReportInsufficientDiskSpaceAsync(JobSessionResult result, IJobSessionPresenter presenter, bool silent)
    {
        ArgumentNullException.ThrowIfNull(presenter);

        // A backup that stopped while copying already ended as canceled.
        if (!result.Canceled)
        {
            presenter.ReportAction(ActionType.Backup, silent);
        }

        // The reason comes before the state, so that the shell does not announce an unknown error first.
        presenter.ReportInsufficientDiskSpace(result.RequiredDiskSpaceBytes);
        if (!result.Canceled)
        {
            presenter.ReportState(JobState.ERROR);
        }

        await presenter.RequestShowErrorInsufficientDiskSpaceAsync();
    }

    /// <summary>
    /// Runs a single restore session with shared session preparation and error handling.
    /// </summary>
    public async Task<JobSessionResult> RunSingleRestoreAsync(
        string version,
        string file,
        string destination,
        IJobSessionPresenter presenter,
        bool statusDialog = true,
        FileOverwrite overwrite = FileOverwrite.Ask)
    {
        return await RunSingleOperationAsync(
            ActionType.Restore,
            presenter,
            statusDialog,
            requirePassword: true,
            async (jobReport, cancellationToken) =>
            {
                await backupService.StartRestore(version, file, destination, jobReport, cancellationToken, overwrite, !statusDialog);
            });
    }

    /// <summary>
    /// Runs a batch restore session with shared lifecycle orchestration, overwrite carry-forward,
    /// exception aggregation, and final-state reporting.
    /// </summary>
    public async Task<JobSessionResult> RunBatchRestoreAsync(
        string version,
        IReadOnlyList<string> files,
        string destination,
        IJobSessionPresenter presenter,
        bool statusDialog = true)
    {
        ArgumentNullException.ThrowIfNull(files);

        var overwrite = FileOverwrite.Ask;

        return await RunBatchOperationAsync(
            ActionType.Restore,
            presenter,
            statusDialog,
            requirePassword: true,
            files.Count,
            async (jobReport, cancellationToken, index) =>
            {
                var file = files[index];
                await backupService.StartRestore(version, file, destination, jobReport, cancellationToken, overwrite, !statusDialog);
                overwrite = presenter.ResolveBatchOverwriteChoice(overwrite);
            });
    }

    /// <summary>
    /// Runs a single delete session with shared session preparation and error handling.
    /// </summary>
    public async Task<JobSessionResult> RunSingleDeleteAsync(
        string version,
        IJobSessionPresenter presenter,
        bool statusDialog = true)
    {
        return await RunSingleOperationAsync(
            ActionType.Delete,
            presenter,
            statusDialog,
            requirePassword: false,
            async (jobReport, cancellationToken) =>
            {
                await backupService.StartDelete(version, jobReport, cancellationToken, !statusDialog);
            });
    }

    /// <summary>
    /// Runs a batch delete session with shared lifecycle orchestration, exception aggregation,
    /// and final-state reporting. Without versions, files of unfinished backups are removed if there is
    /// no finished backup, because the user cannot see and select these backups.
    /// </summary>
    public async Task<JobSessionResult> RunBatchDeleteAsync(
        IReadOnlyList<string> versions,
        IJobSessionPresenter presenter,
        bool statusDialog = true)
    {
        ArgumentNullException.ThrowIfNull(versions);
        if (versions.Count == 0)
        {
            versions = [null];
        }

        return await RunBatchOperationAsync(
            ActionType.Delete,
            presenter,
            statusDialog,
            requirePassword: false,
            versions.Count,
            async (jobReport, cancellationToken, index) =>
            {
                var version = versions[index];
                await backupService.StartDelete(version, jobReport, cancellationToken, !statusDialog);
            });
    }

    /// <summary>
    /// Runs a single delete-single-file session with shared session preparation and error handling.
    /// When <paramref name="versionIds"/> is provided, only those backup versions are targeted.
    /// </summary>
    public async Task<JobSessionResult> RunSingleDeleteSingleAsync(
        string fileFilter,
        string pathFilter,
        IJobSessionPresenter presenter,
        bool statusDialog = true,
        IReadOnlyList<int> versionIds = null)
    {
        return await RunSingleOperationAsync(
            ActionType.Delete,
            presenter,
            statusDialog,
            requirePassword: false,
            async (jobReport, cancellationToken) =>
            {
                await backupService.StartDeleteSingle(fileFilter, pathFilter, jobReport, cancellationToken, !statusDialog, versionIds);
            });
    }

    public Task<JobSessionResult> RunBatchDeleteSingleAsync(
        IReadOnlyList<DeleteContentTarget> targets,
        IJobSessionPresenter presenter,
        bool statusDialog = true)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return RunBatchOperationAsync(
            ActionType.Delete,
            presenter,
            statusDialog,
            requirePassword: false,
            targets.Count,
            (jobReport, cancellationToken, index) =>
            {
                var target = targets[index];
                return backupService.StartDeleteSingle(
                    target.FileName ?? string.Empty, target.Path, jobReport, cancellationToken, !statusDialog, target.VersionIds);
            });
    }

    /// <summary>
    /// Runs a single modify session with shared session preparation and error handling.
    /// </summary>
    public async Task<JobSessionResult> RunSingleModifyAsync(
        IJobSessionPresenter presenter,
        bool statusDialog = true)
    {
        return await RunSingleOperationAsync(
            ActionType.Modify,
            presenter,
            statusDialog,
            requirePassword: true,
            async (jobReport, cancellationToken) =>
            {
                await backupService.StartEdit(jobReport, cancellationToken, !statusDialog);
            });
    }

    private async Task<JobSessionResult> RunSingleOperationAsync(
        ActionType action,
        IJobSessionPresenter presenter,
        bool statusDialog,
        bool requirePassword,
        Func<IJobReport, CancellationToken, Task> startAsync,
        Action<BackupSessionObservation> onCompleted = null,
        bool deferDiskSpaceError = false)
    {
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentNullException.ThrowIfNull(startAsync);

        var sessionPrepared = false;
        try
        {
            if (statusDialog)
            {
                await presenter.ShowStatusWindowAsync();
            }

            var cancellationToken = await jobRuntime.PrepareAsync(action, statusDialog);
            sessionPrepared = true;

            if (requirePassword)
            {
                await ResolvePasswordAsync(presenter, action);
            }

            var operationCanceled = false;
            var trackingJobReport = new TrackingJobReport(presenter, deferCompletion: action == ActionType.Backup && backupResultRecorder != null, deferDiskSpaceError);

            try
            {
                await startAsync(trackingJobReport, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                operationCanceled = true;
            }
            catch (TaskRunningException)
            {
                throw;
            }
            catch (Exception ex)
            {
                trackingJobReport.ReportExceptions(new Collection<FileExceptionEntry> { new() { Exception = ex } }, !statusDialog);
            }

            var canceledByUser = operationCanceled || cancellationToken.IsCancellationRequested;

            // Delete jobs report cancellation using their metadata finalization boundary.
            var result = new JobSessionResult()
            {
                Started = true,
                Canceled = operationCanceled || trackingJobReport.WasCanceled ||
                    (action != ActionType.Delete && cancellationToken.IsCancellationRequested),
                HasErrors = trackingJobReport.HasErrors,
                InsufficientDiskSpace = trackingJobReport.InsufficientDiskSpace && !canceledByUser,
                RequiredDiskSpaceBytes = trackingJobReport.RequiredDiskSpaceBytes,
                SavedWithFileErrors = trackingJobReport.SavedWithFileErrors && !canceledByUser,
                Failure = JobSessionStartFailure.None
            };

            onCompleted?.Invoke(new BackupSessionObservation
            {
                Result = result,
                CanceledByUser = canceledByUser,
                InsufficientDiskSpaceReported = trackingJobReport.InsufficientDiskSpaceReported,
                Errors = trackingJobReport.Errors
            });

            return result;
        }
        catch (Exception ex)
        {
            return await HandleSessionStartFailureAsync(ex, presenter, statusDialog);
        }
        finally
        {
            if (sessionPrepared)
            {
                jobRuntime.CompleteSession();
            }
        }
    }

    private async Task<JobSessionResult> RunBatchOperationAsync(
        ActionType action,
        IJobSessionPresenter presenter,
        bool statusDialog,
        bool requirePassword,
        int itemCount,
        Func<IJobReport, CancellationToken, int, Task> runItemAsync)
    {
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentNullException.ThrowIfNull(runItemAsync);

        var sessionPrepared = false;
        try
        {
            if (statusDialog)
            {
                await presenter.ShowStatusWindowAsync();
            }

            var cancellationToken = await jobRuntime.PrepareAsync(action, statusDialog);
            sessionPrepared = true;

            if (requirePassword)
            {
                await ResolvePasswordAsync(presenter, action);
            }

            presenter.ReportAction(action, !statusDialog);
            presenter.ReportState(JobState.RUNNING);

            var forwardJobReport = new ForwardJobReport(presenter);
            var operationCanceled = false;

            for (var i = 0; i < itemCount; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    operationCanceled = true;
                    break;
                }

                try
                {
                    presenter.ReportProgress(itemCount, i + 1);
                    await runItemAsync(forwardJobReport, cancellationToken, i);
                }
                catch (OperationCanceledException)
                {
                    operationCanceled = true;
                }
                catch (TaskRunningException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    forwardJobReport.ReportExceptions(new Collection<FileExceptionEntry> { new() { Exception = ex } }, !statusDialog);
                }

                if (operationCanceled || forwardJobReport.WasCanceled)
                {
                    break;
                }
            }

            var canceled = operationCanceled || forwardJobReport.WasCanceled ||
                (action != ActionType.Delete && cancellationToken.IsCancellationRequested);
            forwardJobReport.ForwardExceptions(!statusDialog);

            var finalState = canceled
                ? JobState.CANCELED
                : (forwardJobReport.HasErrors ? JobState.ERROR : JobState.FINISHED);
            presenter.ReportState(finalState);

            return new JobSessionResult()
            {
                Started = true,
                Canceled = canceled,
                HasErrors = forwardJobReport.HasErrors,
                Failure = JobSessionStartFailure.None
            };
        }
        catch (Exception ex)
        {
            return await HandleSessionStartFailureAsync(ex, presenter, statusDialog);
        }
        finally
        {
            if (sessionPrepared)
            {
                jobRuntime.CompleteSession();
            }
        }
    }

    private static async Task<JobSessionResult> HandleSessionStartFailureAsync(
        Exception exception,
        IJobSessionPresenter presenter,
        bool statusDialog)
    {
        if (exception is TaskRunningException)
        {
            if (statusDialog)
            {
                await presenter.ShowErrorTaskRunningAsync();
            }

            return new JobSessionResult() { Failure = JobSessionStartFailure.TaskRunning };
        }

        if (exception is DeviceNotReadyException or DeviceContainsWrongStateException)
        {
            if (statusDialog)
            {
                await presenter.ShowErrorDeviceNotReadyAsync();
            }

            return new JobSessionResult() { Failure = JobSessionStartFailure.DeviceNotReady };
        }

        if (exception is PasswordRequiredException)
        {
            if (statusDialog)
            {
                await presenter.ShowErrorPasswordRequiredAsync();
            }

            return new JobSessionResult() { Failure = JobSessionStartFailure.PasswordRequired };
        }

        ExceptionDispatchInfo.Throw(exception);
        return default; // Unreachable, but the compiler requires a return.
    }

    public async Task<bool> EnsurePasswordResolvedAsync(IJobSessionPresenter presenter, ActionType action)
    {
        try
        {
            await ResolvePasswordAsync(presenter, action);
            return true;
        }
        catch (PasswordRequiredException)
        {
            return false;
        }
    }

    private async Task ResolvePasswordAsync(IJobSessionPresenter presenter, ActionType action)
    {
        if (backupService.HasPassword() || !shouldResolvePassword())
        {
            return;
        }

        var storedPassword = storedPasswordAdapter == null
            ? string.Empty
            : await storedPasswordAdapter.GetPasswordAsync();
        if (IsValidPassword(storedPassword))
        {
            backupService.SetPassword(storedPassword);
            return;
        }

        var request = await presenter.RequestPasswordAsync(action);
        while (!string.IsNullOrEmpty(request.Password))
        {
            var password = LegacyPasswords.GetCandidates(request.Password).FirstOrDefault(IsValidPassword);
            if (password != null)
            {
                backupService.SetPassword(password);

                if (request.Persist)
                {
                    if (storedPasswordAdapter != null)
                    {
                        await storedPasswordAdapter.StorePasswordAsync(password);
                    }
                }

                return;
            }

            await presenter.ShowErrorPasswordWrongAsync();
            request = await presenter.RequestPasswordAsync(action);
        }

        throw new PasswordRequiredException();
    }

    private bool IsValidPassword(string password)
    {
        var expectedPasswordHash = expectedPasswordHashProvider() ?? string.Empty;
        return !string.IsNullOrEmpty(password) &&
            string.Equals(Hash.GetMD5Hash(password) ?? string.Empty, expectedPasswordHash, StringComparison.Ordinal);
    }

    private sealed class TrackingJobReport : IJobReport
    {
        private readonly IJobReport report;
        private readonly bool deferCompletion;
        private readonly bool deferDiskSpaceError;

        public bool HasErrors { get; private set; }
        public bool WasCanceled { get; private set; }
        public bool InsufficientDiskSpaceReported { get; private set; }
        public bool InsufficientDiskSpace { get; private set; }
        public long RequiredDiskSpaceBytes { get; private set; }
        public bool SavedWithFileErrors { get; private set; }
        public List<FileExceptionEntry> Errors { get; } = [];

        public TrackingJobReport(IJobReport report, bool deferCompletion, bool deferDiskSpaceError)
        {
            this.report = report;
            this.deferCompletion = deferCompletion;
            this.deferDiskSpaceError = deferDiskSpaceError;
        }

        public void ReportAction(ActionType action, bool silent) => report.ReportAction(action, silent);

        public void ReportState(JobState jobState)
        {
            HasErrors |= jobState == JobState.ERROR;
            WasCanceled |= jobState == JobState.CANCELED;
            if (!deferCompletion || jobState is not (JobState.FINISHED or JobState.ERROR or JobState.CANCELED))
            {
                report.ReportState(jobState);
            }
        }

        public void ReportStatus(string title, string text) => report.ReportStatus(title, text);

        public void ReportProgress(int total, int current) => report.ReportProgress(total, current);

        public void ReportFileProgress(string file) => report.ReportFileProgress(file);

        public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent)
        {
            HasErrors |= files.Count > 0;
            Errors.AddRange(files);
            report.ReportExceptions(files, silent);
        }

        public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile) =>
            report.RequestOverwrite(localFile, remoteFile);

        public Task RequestShowErrorInsufficientDiskSpaceAsync()
        {
            InsufficientDiskSpaceReported = true;
            return deferDiskSpaceError && InsufficientDiskSpace
                ? Task.CompletedTask
                : report.RequestShowErrorInsufficientDiskSpaceAsync();
        }

        public void ReportInsufficientDiskSpace(long requiredBytes)
        {
            InsufficientDiskSpace = true;
            RequiredDiskSpaceBytes = requiredBytes;
            report.ReportInsufficientDiskSpace(requiredBytes);
        }

        public void ReportSavedWithFileErrors() => SavedWithFileErrors = true;
    }
}
