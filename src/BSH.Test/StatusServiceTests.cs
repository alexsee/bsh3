// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

public class StatusServiceTests
{
    [Test]
    public void AddObserverReplaysProgressWhenJobIsRunning()
    {
        var statusService = CreateService();
        statusService.ReportState(JobState.RUNNING);
        statusService.ReportStatus("Copying", "Working");
        statusService.ReportProgress(12, 4);
        statusService.ReportFileProgress(@"C:\file.txt");

        var observer = new RecordingStatusReport();
        statusService.AddObserver(observer, triggerLastState: true);

        Assert.That(observer.States, Does.Contain(JobState.RUNNING));
        Assert.That(observer.StatusTitles, Does.Contain("Copying"));
        Assert.That(observer.ProgressUpdates, Does.Contain((12, 4)));
        Assert.That(observer.FileUpdates, Does.Contain(@"C:\file.txt"));
    }

    [Test]
    public void RemoveObserverDuringNotifyDoesNotThrow()
    {
        var statusService = CreateService();
        var first = new RecordingStatusReport();
        var second = new RecordingStatusReport();
        first.OnProgress = () => statusService.RemoveObserver(second);

        statusService.AddObserver(first);
        statusService.AddObserver(second);

        Assert.DoesNotThrow(() => statusService.ReportProgress(5, 1));
        Assert.That(first.ProgressUpdates, Does.Contain((5, 1)));
    }

    [TestCase(ActionType.Backup)]
    [TestCase(ActionType.Restore)]
    [TestCase(ActionType.Delete)]
    [TestCase(ActionType.Modify)]
    public void ReportExceptionsPassesTheRunningActionToTheDialog(ActionType action)
    {
        var presentationService = new RecordingPresentationService();
        var statusService = new StatusService(new FakeConfigurationManager(), presentationService);

        statusService.ReportAction(action, silent: false);
        statusService.ReportExceptions([new FileExceptionEntry { Exception = new DatabaseFileNotUpdatedException() }], silent: false);

        Assert.That(presentationService.ExceptionActions, Is.EqualTo(new[] { action }));
    }

    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(true, false)]
    public async Task ErrorsInTheBackgroundNotifyInsteadOfOpeningTheReport(bool silent, bool mainWindowOnScreen)
    {
        var presentationService = new RecordingPresentationService { MainWindowOnScreen = mainWindowOnScreen };
        var notifications = new RecordingNotificationService();
        // The setting for completed backups does not hide errors, and its own notification does not come on top.
        var statusService = new StatusService(new FakeConfigurationManager { InfoBackupDone = "1" }, presentationService, notifications);
        var changes = 0;
        statusService.UnseenErrorsChanged += (_, _) => changes++;

        ReportFailedJob(statusService, ActionType.Backup, silent);

        Assert.That(presentationService.ExceptionActions, Is.Empty);
        Assert.That(notifications.Payloads, Has.Count.EqualTo(1));
        Assert.That(notifications.Payloads[0], Does.Contain("action=errors"));
        Assert.That(statusService.HasUnseenErrors, Is.True);

        await statusService.ShowErrorsAsync();

        Assert.That(presentationService.ExceptionActions, Is.EqualTo(new[] { ActionType.Backup }));
        Assert.That(statusService.HasUnseenErrors, Is.False);
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void ErrorsOpenTheReportWhileTheMainWindowIsOnScreen()
    {
        var presentationService = new RecordingPresentationService();
        var notifications = new RecordingNotificationService();
        var statusService = new StatusService(new FakeConfigurationManager(), presentationService, notifications);

        ReportFailedJob(statusService, ActionType.Backup, silent: false);

        Assert.That(presentationService.ExceptionActions, Is.EqualTo(new[] { ActionType.Backup }));
        Assert.That(notifications.Payloads, Is.Empty);
        Assert.That(statusService.HasUnseenErrors, Is.False);
    }

    [TestCase(ActionType.Backup, false)]
    [TestCase(ActionType.Delete, true)]
    public void OnlyASuccessfulJobOfTheSameKindClearsUnseenErrors(ActionType nextAction, bool stillUnseen)
    {
        var statusService = CreateService();
        ReportFailedJob(statusService, ActionType.Backup, silent: true);

        statusService.ReportAction(nextAction, silent: true);
        statusService.ReportState(JobState.FINISHED);

        Assert.That(statusService.HasUnseenErrors, Is.EqualTo(stillUnseen));
    }

    [Test]
    public void SeveralFailedJobsOfOneActionShareANotification()
    {
        var notifications = new RecordingNotificationService();
        var statusService = new StatusService(new FakeConfigurationManager(), new RecordingPresentationService(), notifications);

        statusService.ReportAction(ActionType.Delete, silent: true);
        statusService.ReportExceptions(CreateErrors(), silent: true);
        statusService.ReportExceptions(CreateErrors(), silent: true);

        Assert.That(notifications.Payloads, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AfterARestartTheStoredBackupResultOpens()
    {
        var stored = new LastBackupResult { FailedFileCount = 1, FailedFiles = [new LastBackupFailedFile { Path = @"C:\a.txt" }] };
        var presentationService = new RecordingPresentationService();
        var configuration = new FakeConfigurationManager { LastBackupResult = stored.ToJson() };
        var statusService = new StatusService(configuration, presentationService);

        await statusService.ShowErrorsAsync();
        configuration.LastBackupResult = "";
        await statusService.ShowErrorsAsync();

        Assert.That(presentationService.StoredResults, Is.EqualTo(1));
        Assert.That(presentationService.MainWindowCalls, Is.EqualTo(1));
    }

    [TestCase(ActionType.Backup, "Status_Errors_Backup_Title")]
    [TestCase(ActionType.Restore, "Status_Errors_Restore_Title")]
    [TestCase(ActionType.Delete, "Status_Errors_Delete_Title")]
    [TestCase(ActionType.Modify, "Status_Errors_Modify_Title")]
    [TestCase(ActionType.Check, "Status_Errors_Other_Title")]
    public void FileExceptionsTitleFitsTheAction(ActionType action, string expectedKey)
    {
        Assert.That(FileErrorReport.GetTitleKey(action), Is.EqualTo(expectedKey));
    }

    [Test]
    public void DatabaseErrorUsesTheLocalizedAppText()
    {
        var message = PresentationService.GetExceptionMessage(new FileExceptionEntry { Exception = new DatabaseFileNotUpdatedException() });

        Assert.That(message, Is.EqualTo("Status_DatabaseNotUpdated_Text".GetLocalizedOrKey()));
    }

    [Test]
    public async Task DiskSpaceErrorNamesTheFullLocationOfTheCurrentJobOnly()
    {
        var presentationService = new RecordingPresentationService();
        var statusService = new StatusService(new FakeConfigurationManager { FreeSpace = "1000" }, presentationService);

        statusService.ReportAction(ActionType.Backup, silent: false);
        statusService.ReportInsufficientDiskSpace(5000);
        await statusService.RequestShowErrorInsufficientDiskSpaceAsync();

        // Without the report, only the temporary folder of this computer is full.
        statusService.ReportAction(ActionType.Backup, silent: false);
        await statusService.RequestShowErrorInsufficientDiskSpaceAsync();

        Assert.That(presentationService.DiskSpaceShortages, Is.EqualTo(new[]
        {
            new DiskSpaceShortage(true, 5000, 1000),
            new DiskSpaceShortage(false, 0, 1000)
        }));
    }

    [TestCase(true, true, true)]
    [TestCase(false, false, false)]
    public async Task DiskSpaceErrorInTheBackgroundNotifiesInsteadOfOpeningTheWindow(bool silent, bool mainWindowOnScreen, bool locationFull)
    {
        var presentationService = new RecordingPresentationService { MainWindowOnScreen = mainWindowOnScreen };
        var notifications = new RecordingNotificationService();
        var statusService = new StatusService(
            new FakeConfigurationManager { InfoBackupDone = "1", FreeSpace = "1000" }, presentationService, notifications);

        statusService.ReportAction(ActionType.Backup, silent);
        if (locationFull)
        {
            statusService.ReportInsufficientDiskSpace(5000);
        }

        await statusService.RequestShowErrorInsufficientDiskSpaceAsync();
        // A backup that fills the disk also reports the file it could not copy.
        statusService.ReportExceptions(CreateErrors(), silent);
        statusService.ReportState(JobState.ERROR);

        Assert.That(presentationService.DiskSpaceShortages, Is.Empty);
        Assert.That(notifications.Payloads, Has.Count.EqualTo(1));
        Assert.That(notifications.Payloads[0], Does.Contain("action=errors"));
        Assert.That(statusService.HasUnseenErrors, Is.True);

        await statusService.ShowErrorsAsync();

        Assert.That(presentationService.DiskSpaceShortages.Single().IsBackupLocationFull, Is.EqualTo(locationFull));
        Assert.That(presentationService.ExceptionActions, Is.Empty);
        Assert.That(statusService.HasUnseenErrors, Is.False);
    }

    [Test]
    public async Task DeferredDiskSpaceErrorSendsOneNotification()
    {
        var notifications = new RecordingNotificationService();
        var statusService = new StatusService(
            new FakeConfigurationManager { InfoBackupDone = "1" }, new RecordingPresentationService(), notifications);
        var presenter = new WinUIJobSessionPresenter(new RecordingPresentationService(), statusService, () => { }, new UnusedCompletionActions());

        await JobSessionRunner.ReportInsufficientDiskSpaceAsync(
            new JobSessionResult { Started = true, HasErrors = true, InsufficientDiskSpace = true, RequiredDiskSpaceBytes = 5000 }, presenter, silent: true);

        Assert.That(notifications.Payloads, Has.Count.EqualTo(1));
        Assert.That(notifications.Payloads[0], Does.Contain("action=errors"));
    }

    [Test]
    public async Task ASuccessfulBackupClearsTheDiskSpaceError()
    {
        var presentationService = new RecordingPresentationService();
        var statusService = new StatusService(new FakeConfigurationManager(), presentationService);
        statusService.ReportAction(ActionType.Backup, silent: true);
        await statusService.RequestShowErrorInsufficientDiskSpaceAsync();

        // The cleanup of old backups does not mean that the backup worked.
        statusService.ReportAction(ActionType.Delete, silent: true);
        statusService.ReportState(JobState.FINISHED);
        Assert.That(statusService.HasUnseenErrors, Is.True);

        statusService.ReportAction(ActionType.Backup, silent: true);
        statusService.ReportState(JobState.FINISHED);
        Assert.That(statusService.HasUnseenErrors, Is.False);

        await statusService.ShowErrorsAsync();
        Assert.That(presentationService.DiskSpaceShortages, Is.Empty);
    }

    private static void ReportFailedJob(StatusService statusService, ActionType action, bool silent)
    {
        statusService.ReportAction(action, silent);
        statusService.ReportExceptions(CreateErrors(), silent);
        statusService.ReportState(JobState.ERROR);
    }

    private static Collection<FileExceptionEntry> CreateErrors() =>
        [new FileExceptionEntry { Exception = new DatabaseFileNotUpdatedException() }];

    [Test]
    public void Canceling_ReachesEveryViewUntilTheJobEnds()
    {
        var statusService = CreateService();
        var overview = new RecordingStatusReport();
        statusService.AddObserver(overview);

        statusService.ReportCanceling();
        Assert.That(statusService.IsCanceling, Is.False, "No job is running.");

        statusService.ReportState(JobState.RUNNING);
        statusService.ReportCanceling();
        // Deleting several backups can report the state again.
        statusService.ReportState(JobState.RUNNING);
        var openedLater = new RecordingStatusReport();
        statusService.AddObserver(openedLater, triggerLastState: true);

        Assert.That(statusService.IsCanceling, Is.True);
        Assert.That(overview.Cancellations, Is.EqualTo(1));
        Assert.That(openedLater.Cancellations, Is.EqualTo(1));

        statusService.ReportState(JobState.CANCELED);
        Assert.That(statusService.IsCanceling, Is.False);
    }

    private static StatusService CreateService()
    {
        return new StatusService(
            new FakeConfigurationManager(),
            new FakePresentationService());
    }

    private sealed class RecordingPresentationService : FakePresentationService
    {
        public List<ActionType> ExceptionActions { get; } = [];
        public List<DiskSpaceShortage> DiskSpaceShortages { get; } = [];
        public bool MainWindowOnScreen { get; init; } = true;
        public int StoredResults { get; private set; }
        public int MainWindowCalls { get; private set; }

        public override Task<bool> IsMainWindowOnScreenAsync() => Task.FromResult(MainWindowOnScreen);

        public override Task ShowLastBackupFailedFilesAsync(LastBackupResult result)
        {
            StoredResults++;
            return Task.CompletedTask;
        }

        public override Task ShowMainWindowAsync()
        {
            MainWindowCalls++;
            return Task.CompletedTask;
        }

        public override Task ShowErrorInsufficientDiskSpaceAsync(DiskSpaceShortage shortage)
        {
            DiskSpaceShortages.Add(shortage);
            return Task.CompletedTask;
        }

        public override Task ShowFileExceptionsAsync(IReadOnlyCollection<FileExceptionEntry> files, ActionType action)
        {
            ExceptionActions.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed class UnusedCompletionActions : ICompletionActionService
    {
        public Task ExecuteAsync(TaskCompleteAction action) => throw new NotSupportedException();
    }

    private sealed class RecordingNotificationService : IAppNotificationService
    {
        public List<string> Payloads { get; } = [];

        public void Initialize() { }
        public void Activate(string? arguments) { }
        public void Unregister() { }
        public bool Show(string payload)
        {
            Payloads.Add(payload);
            return true;
        }
    }

    private sealed class RecordingStatusReport : IStatusReport
    {
        public List<JobState> States { get; } = [];
        public List<string> StatusTitles { get; } = [];
        public List<(int Total, int Current)> ProgressUpdates { get; } = [];
        public List<string> FileUpdates { get; } = [];
        public Action? OnProgress { get; set; }

        public void ReportAction(ActionType action, bool silent) { }
        public void ReportState(JobState jobState) => States.Add(jobState);
        public int Cancellations { get; private set; }
        public void ReportCanceling() => Cancellations++;
        public void ReportStatus(string title, string text) => StatusTitles.Add(title);
        public void ReportProgress(int total, int current)
        {
            ProgressUpdates.Add((total, current));
            OnProgress?.Invoke();
        }
        public void ReportFileProgress(string file) => FileUpdates.Add(file);
        public void ReportSystemStatus(SystemStatus systemStatus) { }
    }
}
