// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
using BSH.Test.Fakes;
using Microsoft.UI.Xaml.Controls;
using NUnit.Framework;
using Windows.UI.Popups;

namespace BSH.Test;

[TestFixture]
public class WinUIJobSessionPresenterTests
{
    [Test]
    public async Task RequestOverwrite_CancelSkipsFileAndCancelsJob()
    {
        var canceled = false;
        var presenter = CreatePresenter(RequestOverwriteResult.None, () => canceled = true);

        var result = await presenter.RequestOverwrite(new FileTableRow { FileName = "a.txt" }, new FileTableRow { FileName = "a.txt" });

        Assert.That(result, Is.EqualTo(RequestOverwriteResult.NoOverwrite));
        Assert.That(canceled, Is.True);
    }

    [Test]
    public async Task RequestOverwrite_OverwriteDoesNotCancelJob()
    {
        var canceled = false;
        var presenter = CreatePresenter(RequestOverwriteResult.Overwrite, () => canceled = true);

        var result = await presenter.RequestOverwrite(new FileTableRow { FileName = "a.txt" }, new FileTableRow { FileName = "a.txt" });

        Assert.That(result, Is.EqualTo(RequestOverwriteResult.Overwrite));
        Assert.That(canceled, Is.False);
    }

    [Test]
    public async Task RequestOverwrite_SkipDoesNotCancelJob()
    {
        var canceled = false;
        var presenter = CreatePresenter(RequestOverwriteResult.NoOverwrite, () => canceled = true);

        var result = await presenter.RequestOverwrite(new FileTableRow { FileName = "a.txt" }, new FileTableRow { FileName = "a.txt" });

        Assert.That(result, Is.EqualTo(RequestOverwriteResult.NoOverwrite));
        Assert.That(canceled, Is.False);
    }

    [Test]
    public async Task WrongPassword_IsShownInTheNextPromptOnly()
    {
        var presentationService = new RecordingPresentationService();
        var presenter = new WinUIJobSessionPresenter(presentationService, new StubStatusService(), () => { }, new CompletionActionService());

        await presenter.RequestPasswordAsync(ActionType.Restore);
        await presenter.ShowErrorPasswordWrongAsync();
        await presenter.RequestPasswordAsync(ActionType.Restore);
        await presenter.RequestPasswordAsync(ActionType.Backup);

        Assert.That(presentationService.Prompts, Is.EqualTo(new[]
        {
            (ActionType.Restore, false), (ActionType.Restore, true), (ActionType.Backup, false)
        }));
    }

    [TestCase("running")]
    [TestCase("medium")]
    [TestCase("password")]
    public async Task StartFailure_ClosesTheEmptyStatusWindowBeforeTheMessage(string failure)
    {
        var presentationService = new RecordingPresentationService();
        var presenter = new WinUIJobSessionPresenter(presentationService, new StubStatusService(), () => { }, new CompletionActionService());
        await presenter.ShowStatusWindowAsync();

        await (failure switch
        {
            "running" => presenter.ShowErrorTaskRunningAsync(),
            "medium" => presenter.ShowErrorDeviceNotReadyAsync(),
            _ => presenter.ShowErrorPasswordRequiredAsync()
        });
        await presenter.CompleteAsync(honorCompletionActions: false);

        Assert.That(presentationService.Windows, Is.EqualTo(new[] { "status opened", "status closed", "message" }));
    }

    [Test]
    public void ReportInsufficientDiskSpace_ReachesTheStatusService()
    {
        var statusService = new StubStatusService();
        var presenter = new WinUIJobSessionPresenter(new FakePresentationService(), statusService, () => { }, new CompletionActionService());

        presenter.ReportInsufficientDiskSpace(5000);

        Assert.That(statusService.RequiredDiskSpaceBytes, Is.EqualTo(5000));
    }

    private static WinUIJobSessionPresenter CreatePresenter(RequestOverwriteResult overwriteResult, Action cancel)
    {
        return new WinUIJobSessionPresenter(
            new FakePresentationService(),
            new StubStatusService { OverwriteResult = overwriteResult },
            cancel,
            new CompletionActionService());
    }

    private sealed class RecordingPresentationService : FakePresentationService
    {
        public List<string> Windows { get; } = [];

        public override Task ShowStatusWindowAsync()
        {
            Windows.Add("status opened");
            return Task.CompletedTask;
        }

        public override Task<TaskCompleteAction> CloseStatusWindowAsync()
        {
            Windows.Add("status closed");
            return Task.FromResult(TaskCompleteAction.NoAction);
        }

        public override Task<ContentDialogResult> ShowMessageBoxAsync(string title, string content, IList<IUICommand>? commands, uint defaultCommandIndex = 0, uint cancelCommandIndex = 1, MessageSeverity severity = MessageSeverity.Information)
        {
            Windows.Add("message");
            return Task.FromResult(ContentDialogResult.Primary);
        }

        public List<(ActionType Action, bool PreviousWasWrong)> Prompts { get; } = [];

        public override Task<(string? password, bool persist)> RequestPasswordAsync(ActionType action, bool previousWasWrong)
        {
            Prompts.Add((action, previousWasWrong));
            return base.RequestPasswordAsync(action, previousWasWrong);
        }
    }

    private sealed class StubStatusService : IStatusService
    {
        public RequestOverwriteResult OverwriteResult { get; set; } = RequestOverwriteResult.None;

        public JobState JobState { get; set; }
        public RequestOverwriteResult LastFileOverwriteChoice => RequestOverwriteResult.None;
        public string LastFileProgress { get; set; } = "";
        public Collection<FileExceptionEntry> LastFilesException { get; set; } = [];
        public int LastProgressCurrent { get; set; }
        public int LastProgressTotal { get; set; }
        public string LastStatusText { get; set; } = "";
        public string LastStatusTitle { get; set; } = "";
        public SystemStatus SystemStatus { get; set; }

        public void AddObserver(IStatusReport jobReport, bool triggerLastState = false) { }
        public bool IsCanceling { get; set; }
        public void ReportCanceling() => IsCanceling = true;
        public bool IsTaskRunning() => false;
        public void RemoveObserver(IStatusReport jobReport) { }
        public void ReportAction(ActionType action, bool silent) { }
        public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent) { }
        public void ReportFileProgress(string file) { }
        public void ReportProgress(int total, int current) { }
        public void ReportState(JobState jobState) => JobState = jobState;
        public void ReportStatus(string title, string text) { }
        public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile) => Task.FromResult(OverwriteResult);
        public long RequiredDiskSpaceBytes { get; private set; }
        public void ReportInsufficientDiskSpace(long requiredBytes) => RequiredDiskSpaceBytes = requiredBytes;
        public Task RequestShowErrorInsufficientDiskSpaceAsync() => Task.CompletedTask;
        public void SetSystemStatus(SystemStatus status) => SystemStatus = status;
        public bool HasUnseenErrors => false;
        public event EventHandler? UnseenErrorsChanged { add { } remove { } }
        public Task ShowErrorsAsync() => Task.CompletedTask;
        public void MarkErrorsAsSeen() { }
        public void Initialize() { }
    }
}
