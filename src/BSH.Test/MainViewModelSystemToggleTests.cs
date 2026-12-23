// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels;
using BSH.MainApp.ViewModels.Windows;
using BSH.Test.Fakes;
using Microsoft.UI.Dispatching;
using NUnit.Framework;

namespace BSH.Test;

public class MainViewModelSystemToggleTests
{
    private DispatcherQueueController dispatcher;

    [SetUp]
    public void CreateDispatcher()
    {
        dispatcher = DispatcherQueueController.CreateOnDedicatedThread();
    }

    [TearDown]
    public async Task ShutDownDispatcher()
    {
        await dispatcher.ShutdownQueueAsync();
    }

    [Test]
    public async Task OverviewReflectsTheSavedSystemStateWithoutStartingIt()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var orchestration = new ScriptedOrchestration(configuration);
        var viewModel = Create(configuration, orchestration, new ToggleStatusService());

        Assert.That(viewModel.IsSystemEnabled, Is.True);
        Assert.That(viewModel.CanToggleSystem, Is.True);
        Assert.That(orchestration.Starts, Is.EqualTo(0));

        viewModel.ReportState(JobState.RUNNING);
        await WaitUntil(() => viewModel.CanToggleSystem == false);
        viewModel.ReportState(JobState.NOT_STARTED);
        await WaitUntil(() => viewModel.CanToggleSystem);
    }

    [Test]
    public async Task ASecondClickDoesNotStartAnotherOrchestrationCall()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "1" };
        var orchestration = new ScriptedOrchestration(configuration) { HoldStart = true };
        var viewModel = Create(configuration, orchestration, new ToggleStatusService());

        viewModel.IsSystemEnabled = true;

        Assert.That(orchestration.Starts, Is.EqualTo(1));
        Assert.That(viewModel.CanToggleSystem, Is.False);

        viewModel.IsSystemEnabled = false;
        Assert.That(orchestration.Stops, Is.EqualTo(0));

        orchestration.StartGate.TrySetResult();
        await WaitUntil(() => viewModel.CanToggleSystem && viewModel.IsSystemEnabled);
        Assert.That(orchestration.Starts, Is.EqualTo(1));
        Assert.That(orchestration.Stops, Is.EqualTo(0));
    }

    [Test]
    public void TurningTheSystemOffPersistsTheStoppedState()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var orchestration = new ScriptedOrchestration(configuration);
        var viewModel = Create(configuration, orchestration, new ToggleStatusService());

        viewModel.IsSystemEnabled = false;

        Assert.That(orchestration.Stops, Is.EqualTo(1));
        Assert.That(configuration.DbStatus, Is.EqualTo("1"));
        Assert.That(viewModel.IsSystemEnabled, Is.False);
        Assert.That(viewModel.CanToggleSystem, Is.True);
    }

    [Test]
    public void AFailedStartLeavesTheToggleUsable()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "1" };
        var orchestration = new ScriptedOrchestration(configuration)
        {
            StartError = new InvalidOperationException("start failed")
        };
        var viewModel = Create(configuration, orchestration, new ToggleStatusService());

        viewModel.IsSystemEnabled = true;

        Assert.That(orchestration.Starts, Is.EqualTo(1));
        Assert.That(viewModel.IsSystemEnabled, Is.False);
        Assert.That(viewModel.CanToggleSystem, Is.True);
    }

    [Test]
    public async Task OverviewUpdatesSurviveACallbackFailure()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration), new ToggleStatusService());
        System.ComponentModel.PropertyChangedEventHandler failUpdate = (_, _) => throw new InvalidOperationException("ui");
        viewModel.PropertyChanged += failUpdate;

        viewModel.ReportState(JobState.RUNNING);
        await DrainDispatcherAsync();
        Assert.That(viewModel.ProgressGridVisibility, Is.False);

        viewModel.PropertyChanged -= failUpdate;
        viewModel.ReportState(JobState.RUNNING);
        await DrainDispatcherAsync();
        Assert.That(viewModel.ProgressGridVisibility, Is.True);
        Assert.That(viewModel.NextBackupGridVisibility, Is.False);
    }

    [Test]
    public async Task RunningJob_HidesActionsUntilItEnds()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration), status);
        Assert.That(viewModel.HasActionItems, Is.True, "no backup yet offers Back up now");

        status.JobState = JobState.RUNNING;
        viewModel.ReportState(JobState.RUNNING);
        await DrainDispatcherAsync();
        Assert.That(viewModel.HasActionItems, Is.False);
        Assert.That(viewModel.ActionItems, Is.Empty);

        status.JobState = JobState.CANCELED;
        viewModel.ReportState(JobState.CANCELED);
        await WaitUntil(() => viewModel.HasActionItems);
    }

    [Test]
    public async Task ManyProcessedFiles_DoNotFloodTheUiAndTheErrorResultIsShown()
    {
        const int fileCount = 5000;
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED, JobState = JobState.RUNNING };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration), status);
        var statusWindow = new StatusViewModel(dispatcher.DispatcherQueue);
        var overviewUpdates = CountUpdates(viewModel, nameof(MainViewModel.CurrentFilePath));
        var statusWindowUpdates = CountUpdates(statusWindow, nameof(StatusViewModel.CurrentFilePath));
        viewModel.ReportState(JobState.RUNNING);

        var elapsed = Stopwatch.StartNew();
        for (var i = 1; i <= fileCount; i++)
        {
            foreach (var observer in new IStatusReport[] { viewModel, statusWindow })
            {
                observer.ReportProgress(fileCount, i);
                observer.ReportFileProgress($@"C:\data\{i}.bin");
            }
        }

        var lastFile = $@"C:\data\{fileCount}.bin";
        await WaitUntil(() => viewModel.CurrentFilePath == lastFile && statusWindow.CurrentFilePath == lastFile);
        await DrainDispatcherAsync();
        Assert.That(viewModel.CurrentProgressValue, Is.EqualTo(fileCount));
        Assert.That(statusWindow.CurrentProgress, Is.EqualTo(fileCount));
        var allowedUpdates = 3 + (elapsed.ElapsedMilliseconds / JobProgressThrottle.DefaultInterval.TotalMilliseconds);
        Assert.That(overviewUpdates(), Is.LessThanOrEqualTo(allowedUpdates));
        Assert.That(statusWindowUpdates(), Is.LessThanOrEqualTo(allowedUpdates));

        configuration.LastBackupResult = new LastBackupResult
        {
            CompletedAt = DateTime.Now,
            Outcome = BackupOutcome.CompletedWithErrors,
            FailedFileCount = 40
        }.ToJson();
        status.JobState = JobState.ERROR;
        viewModel.ReportState(JobState.ERROR);
        await WaitUntil(() => viewModel.LastBackupResultSeverity == OverviewSeverity.Warning);
        await DrainDispatcherAsync();
        Assert.That(viewModel.ActionItems.Any(item => item.Kind == OverviewIssueKind.FilesSkipped), Is.True);
        Assert.That(viewModel.ProgressGridVisibility, Is.False);
        Assert.That(viewModel.NextBackupGridVisibility, Is.True);
    }

    [Test]
    public async Task ProgressOfAFinishedJob_IsNotShownForTheNextJob()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var status = new ToggleStatusService { JobState = JobState.RUNNING };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration), status);
        viewModel.ReportState(JobState.RUNNING);
        viewModel.ReportProgress(10, 1);
        await DrainDispatcherAsync();

        // This update waits for the next interval while the job ends and another one starts.
        viewModel.ReportProgress(10, 9);
        viewModel.ReportFileProgress(@"C:\data\old.bin");
        viewModel.ReportState(JobState.FINISHED);
        viewModel.ReportState(JobState.RUNNING);
        await Task.Delay(JobProgressThrottle.DefaultInterval * 3);
        await DrainDispatcherAsync();

        Assert.That(viewModel.CurrentProgressValue, Is.Zero);
        Assert.That(viewModel.CurrentFilePath, Is.Null);
    }

    private static Func<int> CountUpdates(System.ComponentModel.INotifyPropertyChanged source, string propertyName)
    {
        var count = 0;
        source.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == propertyName)
            {
                Interlocked.Increment(ref count);
            }
        };
        return () => Volatile.Read(ref count);
    }

    private async Task DrainDispatcherAsync()
    {
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.That(dispatcher.DispatcherQueue.TryEnqueue(() => drained.SetResult()), Is.True);
        await drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task WrongStateBackupDevice_ShowsLocationWarning()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration),
            new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED }, new WrongStateBackupService());

        viewModel.OnNavigatedTo(null);

        await WaitUntil(() => viewModel.LocationConnectionSeverity == OverviewSeverity.Error);
        await DrainDispatcherAsync();
        Assert.That(viewModel.ActionItems.Any(item => item.Kind == OverviewIssueKind.BackupLocationUnavailable), Is.True);
    }

    [TestCase(MediaType.LocalDevice)]
    [TestCase(MediaType.FileTransferServer)]
    [Category("Smoke")]
    public async Task RunningBackup_UsesTheJobMediaCheckUntilItEnds(MediaType mediumType)
    {
        var configuration = new FakeConfigurationManager
        {
            DbStatus = "0",
            MediumType = mediumType,
            BackupFolder = @"\\server\backups",
            FtpHost = "server",
            FtpFolder = "/backups",
        };
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration), status, new WrongStateBackupService());

        viewModel.OnNavigatedTo(null);
        await WaitUntil(() => viewModel.LocationConnectionSeverity == OverviewSeverity.Error);

        status.JobState = JobState.RUNNING;
        viewModel.ReportState(JobState.RUNNING);
        await DrainDispatcherAsync();
        Assert.That(viewModel.LocationConnectionSeverity, Is.EqualTo(OverviewSeverity.Protected));

        status.JobState = JobState.FINISHED;
        viewModel.ReportState(JobState.FINISHED);
        await WaitUntil(() => viewModel.LocationConnectionSeverity == OverviewSeverity.Error);
    }

    private MainViewModel Create(
        IConfigurationManager configuration,
        IOrchestrationService orchestration,
        IStatusService status,
        IBackupService backupService = null)
    {
        return new MainViewModel(
            presentationService: null,
            statusService: status,
            queryManager: null,
            jobService: null,
            scheduledBackupService: null,
            configurationManager: configuration,
            orchestrationService: orchestration,
            dispatcherQueue: dispatcher.DispatcherQueue,
            backupService: backupService);
    }

    private sealed class WrongStateBackupService : FakeBackupService
    {
        public override Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true) => throw new DeviceContainsWrongStateException();
        public override string GetPassword() => throw new NotSupportedException();
        public override bool HasPassword() => throw new NotSupportedException();
        public override void SetPassword(string password) => throw new NotSupportedException();
        public override Task SetStableAsync(string version, bool stable) => throw new NotSupportedException();
        public override Task UpdateVersionAsync(string version, VersionDetails details) => throw new NotSupportedException();
        public override Task StartBackup(string title, string description, IJobReport report, CancellationToken token, bool fullBackup = false, string sources = "", bool silent = false, CancellationToken interruptToken = default) => throw new NotSupportedException();
        public override Task StartDelete(string version, IJobReport report, CancellationToken token, bool silent = false) => throw new NotSupportedException();
        public override Task StartDeleteSingle(string fileFilter, string pathFilter, IJobReport report, CancellationToken token, bool silent = false, IReadOnlyList<int> versionIds = null) => throw new NotSupportedException();
        public override Task StartEdit(IJobReport report, CancellationToken token, bool silent = false) => throw new NotSupportedException();
        public override Task StartRestore(string version, string file, string destination, IJobReport report, CancellationToken token, FileOverwrite overwrite = FileOverwrite.Ask, bool silent = false) => throw new NotSupportedException();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.That(condition(), Is.True);
    }

    private sealed class ScriptedOrchestration : IOrchestrationService
    {
        private readonly FakeConfigurationManager configuration;

        public ScriptedOrchestration(FakeConfigurationManager configuration)
        {
            this.configuration = configuration;
        }

        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public bool HoldStart { get; set; }

        public Exception StartError { get; set; }

        public TaskCompletionSource StartGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task InitializeAsync() => Task.CompletedTask;

        public async Task StartAsync(bool turnOn = false)
        {
            Starts++;
            if (StartError != null)
            {
                throw StartError;
            }

            if (HoldStart)
            {
                await StartGate.Task;
            }

            configuration.DbStatus = "0";
        }

        public Task StopAsync(bool turnOff = false)
        {
            Stops++;
            configuration.DbStatus = "1";
            return Task.CompletedTask;
        }

        public Task RefreshAutomationAsync() => Task.CompletedTask;
    }

    private sealed class ToggleStatusService : IStatusService
    {
        public JobState JobState { get; set; }

        public RequestOverwriteResult LastFileOverwriteChoice => RequestOverwriteResult.None;

        public string LastFileProgress { get; set; } = "";

        public Collection<FileExceptionEntry> LastFilesException { get; set; } = new Collection<FileExceptionEntry>();

        public int LastProgressCurrent { get; set; }

        public int LastProgressTotal { get; set; }

        public string LastStatusText { get; set; } = "";

        public string LastStatusTitle { get; set; } = "";

        public SystemStatus SystemStatus { get; set; }

        public void AddObserver(IStatusReport jobReport, bool triggerLastState = false)
        {
        }

        public bool IsTaskRunning() => false;

        public void RemoveObserver(IStatusReport jobReport)
        {
        }

        public void ReportAction(ActionType action, bool silent)
        {
        }

        public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent)
        {
        }

        public void ReportFileProgress(string file)
        {
        }

        public void ReportProgress(int total, int current)
        {
        }

        public void ReportState(JobState jobState)
        {
        }

        public void ReportStatus(string title, string text)
        {
        }

        public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile)
        {
            return Task.FromResult(RequestOverwriteResult.None);
        }

        public Task RequestShowErrorInsufficientDiskSpaceAsync() => Task.CompletedTask;

        public void SetSystemStatus(SystemStatus status)
        {
            SystemStatus = status;
        }

        public void ShowExceptionDialog()
        {
        }

        public void Initialize()
        {
        }
    }
}
