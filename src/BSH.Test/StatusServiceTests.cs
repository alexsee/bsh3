// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts;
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

    private sealed class RecordingStatusReport : IStatusReport
    {
        public List<JobState> States { get; } = [];
        public List<string> StatusTitles { get; } = [];
        public List<(int Total, int Current)> ProgressUpdates { get; } = [];
        public List<string> FileUpdates { get; } = [];
        public Action? OnProgress { get; set; }

        public void ReportAction(ActionType action, bool silent) { }
        public void ReportState(JobState jobState) => States.Add(jobState);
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
