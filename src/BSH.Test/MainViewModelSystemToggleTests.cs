// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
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
        viewModel.OnNavigatedTo(null);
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
    public async Task CancelingJob_IsShownUntilItEndsWhereverItWasCanceled()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var status = new ToggleStatusService { JobState = JobState.RUNNING };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration), status);
        viewModel.ReportState(JobState.RUNNING);
        await DrainDispatcherAsync();
        Assert.That(viewModel.CancelBackupText, Is.EqualTo("Status_Cancel".GetLocalizedOrKey()));
        Assert.That(viewModel.CancelBackupCommand.CanExecute(null), Is.True);

        status.IsCanceling = true;
        viewModel.ReportCanceling();
        await DrainDispatcherAsync();
        Assert.That(viewModel.CancelBackupText, Is.EqualTo("Status_Canceling".GetLocalizedOrKey()));
        Assert.That(viewModel.CancelBackupCommand.CanExecute(null), Is.False);

        status.IsCanceling = false;
        status.JobState = JobState.CANCELED;
        viewModel.ReportState(JobState.CANCELED);
        await DrainDispatcherAsync();
        Assert.That(viewModel.CancelBackupText, Is.EqualTo("Status_Cancel".GetLocalizedOrKey()));
        Assert.That(viewModel.CancelBackupCommand.CanExecute(null), Is.True);
    }

    [Test]
    public async Task FastJob_UpdatesProgressOnceWhenTheUiIsBusy()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var overview = Create(configuration, new ScriptedOrchestration(configuration), new ToggleStatusService());
        var statusWindow = new StatusViewModel(dispatcher.DispatcherQueue);
        await DrainDispatcherAsync();

        var overviewUpdates = 0;
        var statusWindowUpdates = 0;
        overview.PropertyChanged += (_, args) => overviewUpdates += args.PropertyName == nameof(MainViewModel.CurrentFilePath) ? 1 : 0;
        statusWindow.PropertyChanged += (_, args) => statusWindowUpdates += args.PropertyName == nameof(StatusViewModel.CurrentFilePath) ? 1 : 0;

        using var uiIsFree = new ManualResetEventSlim();
        Assert.That(dispatcher.DispatcherQueue.TryEnqueue(() => uiIsFree.Wait(TimeSpan.FromSeconds(5))), Is.True);
        for (var i = 1; i <= 1000; i++)
        {
            overview.ReportProgress(1000, i);
            overview.ReportFileProgress($"file{i}.txt");
            statusWindow.ReportProgress(1000, i);
            statusWindow.ReportFileProgress($"file{i}.txt");
        }

        uiIsFree.Set();
        await DrainDispatcherAsync(DispatcherQueuePriority.Low);

        Assert.That(overviewUpdates, Is.EqualTo(1));
        Assert.That(statusWindowUpdates, Is.EqualTo(1));
        Assert.That(overview.CurrentFilePath, Is.EqualTo("file1000.txt"));
        Assert.That(statusWindow.CurrentFilePath, Is.EqualTo("file1000.txt"));
        Assert.That(overview.CurrentProgressValue, Is.EqualTo(1000));
        Assert.That(statusWindow.CurrentProgress, Is.EqualTo(1000));
    }

    private async Task DrainDispatcherAsync(DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.That(dispatcher.DispatcherQueue.TryEnqueue(priority, () => drained.SetResult()), Is.True);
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

    [Test]
    public async Task BackupLocation_IsCheckedWithoutARecentResult()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        var viewModel = Create(configuration, new ScriptedOrchestration(configuration),
            new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED }, new RemovedMediumBackupService());

        viewModel.OnNavigatedTo(null);

        await WaitUntil(() => viewModel.LocationConnectionSeverity == OverviewSeverity.Error);
    }

    [Test]
    public async Task ExistingBackups_NeverShowNoBackupWhileTheHistoryLoads()
    {
        var queries = new ScriptedQueryManager();
        var viewModel = CreateOverview(new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED }, queries);
        var titles = RecordTitles(viewModel);
        AssertHistoryUnknown(viewModel, LoadingTitle);

        viewModel.OnNavigatedTo(null);
        AssertHistoryUnknown(viewModel, LoadingTitle);

        queries.LastBackup.SetResult(ExistingBackup);
        await WaitUntil(() => viewModel.StatusTitle == ProtectedTitle);

        Assert.That(titles, Has.No.Member(NoBackupTitle));
        Assert.That(viewModel.HasLastBackup, Is.True);
        Assert.That(viewModel.HasNoBackupYet, Is.False);
    }

    [Test]
    public async Task EmptyHistory_ShowsNoBackupOnlyAfterLoading()
    {
        var queries = new ScriptedQueryManager();
        var viewModel = CreateOverview(new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED }, queries);

        viewModel.OnNavigatedTo(null);
        AssertHistoryUnknown(viewModel, LoadingTitle);

        queries.LastBackup.SetResult(null);
        await WaitUntil(() => viewModel.StatusTitle == NoBackupTitle && viewModel.HasActionItems);
        Assert.That(viewModel.HasNoBackupYet, Is.True);
    }

    [Test]
    public async Task FailedHistoryQuery_DoesNotClaimThatThereIsNoBackup()
    {
        var queries = new ScriptedQueryManager();
        var viewModel = CreateOverview(new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED }, queries);
        var titles = RecordTitles(viewModel);

        viewModel.OnNavigatedTo(null);
        queries.LastBackup.SetException(new InvalidOperationException("history"));

        await WaitUntil(() => viewModel.StatusTitle == UnavailableTitle);
        AssertHistoryUnknown(viewModel, UnavailableTitle);
        Assert.That(titles, Has.No.Member(NoBackupTitle));
    }

    [Test]
    public async Task FailedReloadAfterAJob_HidesTheOutdatedLastBackup()
    {
        var queries = new ScriptedQueryManager();
        queries.LastBackup.SetResult(ExistingBackup);
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED };
        var viewModel = CreateOverview(status, queries);
        viewModel.OnNavigatedTo(null);
        await WaitUntil(() => viewModel.StatusTitle == ProtectedTitle);
        Assert.That(viewModel.HasLastBackup, Is.True);

        queries.LastBackup = new TaskCompletionSource<VersionDetails>(TaskCreationOptions.RunContinuationsAsynchronously);
        queries.LastBackup.SetException(new InvalidOperationException("history"));
        status.JobState = JobState.ERROR;
        viewModel.ReportState(JobState.ERROR);

        await WaitUntil(() => viewModel.StatusTitle == UnavailableTitle);
        AssertHistoryUnknown(viewModel, UnavailableTitle);
        Assert.That(viewModel.HasLastBackup, Is.False);
    }

    [Test]
    public void NotConfigured_IsShownBeforeTheHistoryLoads()
    {
        var viewModel = CreateOverview(new ToggleStatusService { SystemStatus = SystemStatus.NOT_CONFIGURED }, new ScriptedQueryManager());

        Assert.That(viewModel.Severity, Is.EqualTo(OverviewSeverity.NotConfigured));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OpenedDuringAJob_ShowsTheJobAndNeverNoBackupAfterItFails(bool historyFails)
    {
        var queries = new ScriptedQueryManager();
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED, JobState = JobState.RUNNING };
        var viewModel = CreateOverview(status, queries);
        var titles = RecordTitles(viewModel);
        Assert.That(viewModel.StatusTitle, Is.EqualTo(RunningTitle));

        viewModel.OnNavigatedTo(null);
        // The status service replays the running state to a new observer.
        viewModel.ReportState(JobState.RUNNING);
        await DrainDispatcherAsync();
        Assert.That(viewModel.StatusTitle, Is.EqualTo(RunningTitle));
        Assert.That(viewModel.ProgressGridVisibility, Is.True);

        status.JobState = JobState.ERROR;
        viewModel.ReportState(JobState.ERROR);
        await WaitUntil(() => viewModel.StatusTitle == LoadingTitle);

        if (historyFails)
        {
            queries.LastBackup.SetException(new InvalidOperationException("history"));
        }
        else
        {
            queries.LastBackup.SetResult(ExistingBackup);
        }

        await WaitUntil(() => viewModel.StatusTitle == (historyFails ? UnavailableTitle : ProtectedTitle));
        Assert.That(titles, Has.No.Member(NoBackupTitle));
    }

    [Test]
    public async Task FirstBackupEnds_DoesNotRepeatTheOutdatedNoBackupStatus()
    {
        var queries = new ScriptedQueryManager();
        queries.LastBackup.SetResult(null);
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED };
        var viewModel = CreateOverview(status, queries);
        viewModel.OnNavigatedTo(null);
        await WaitUntil(() => viewModel.StatusTitle == NoBackupTitle && viewModel.HasActionItems);

        queries.LastBackup = new TaskCompletionSource<VersionDetails>(TaskCreationOptions.RunContinuationsAsynchronously);
        status.JobState = JobState.FINISHED;
        viewModel.ReportState(JobState.FINISHED);
        await DrainDispatcherAsync();
        AssertHistoryUnknown(viewModel, LoadingTitle);

        queries.LastBackup.SetResult(ExistingBackup);
        await WaitUntil(() => viewModel.StatusTitle == ProtectedTitle);
    }

    private static readonly string LoadingTitle = "Overview_HistoryLoading_Title".GetLocalizedOrKey();
    private static readonly string UnavailableTitle = "Overview_HistoryUnavailable_Title".GetLocalizedOrKey();
    private static readonly string NoBackupTitle = "Overview_NoBackup_Title".GetLocalizedOrKey();
    private static readonly string ProtectedTitle = "Overview_Protected_Title".GetLocalizedOrKey();
    private static readonly string RunningTitle = "Overview_Running_Backup_Title".GetLocalizedOrKey();

    private static VersionDetails ExistingBackup => new() { Id = "1", Title = "Backup", CreationDate = DateTime.Now.AddHours(-1) };

    private static void AssertHistoryUnknown(MainViewModel viewModel, string expectedTitle)
    {
        Assert.That(viewModel.StatusTitle, Is.EqualTo(expectedTitle));
        Assert.That(viewModel.Severity, Is.Not.EqualTo(OverviewSeverity.Protected));
        Assert.That(viewModel.HasActionItems, Is.False);
        Assert.That(viewModel.HasNoBackupYet, Is.False);
    }

    private static ConcurrentQueue<string> RecordTitles(MainViewModel viewModel)
    {
        var titles = new ConcurrentQueue<string>();
        titles.Enqueue(viewModel.StatusTitle);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.StatusTitle))
            {
                titles.Enqueue(viewModel.StatusTitle);
            }
        };
        return titles;
    }

    [Test]
    public async Task ViewingTheFailedFiles_MarksThemAsSeen()
    {
        var stored = new LastBackupResult { CompletedAt = DateTime.Now, FailedFileCount = 1, FailedFiles = [new LastBackupFailedFile { Path = @"C:\a.txt" }] };
        var configuration = new FakeConfigurationManager { DbStatus = "0", LastBackupResult = stored.ToJson() };
        var queries = new ScriptedQueryManager();
        queries.LastBackup.SetResult(ExistingBackup);
        var status = new ToggleStatusService { SystemStatus = SystemStatus.ACTIVATED };
        var viewModel = Create(
            configuration,
            new ScriptedOrchestration(configuration),
            status,
            queryManager: queries,
            presentationService: new FakePresentationService());
        viewModel.OnNavigatedTo(null);
        await WaitUntil(() => viewModel.HasLastBackup);

        await viewModel.ViewFailedFilesCommand.ExecuteAsync(null);

        Assert.That(status.ErrorsSeenCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task ManualBackup_UsesOnlyTheSelectedSourceFolders()
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0", SourceFolder = @"C:\Documents|D:\Photos" };
        var backup = new NewBackupViewModel(configuration);
        backup.SourceFolders[0].IsSelected = false;
        var jobs = new RecordingJobService();
        var viewModel = Create(
            configuration,
            new ScriptedOrchestration(configuration),
            new ToggleStatusService(),
            presentationService: new ConfirmedBackupPresentationService(backup),
            jobService: jobs);

        await viewModel.StartManualBackupCommand.ExecuteAsync(null);

        Assert.That(jobs.SourceFolders, Is.EqualTo(@"D:\Photos"));
    }

    private sealed class ConfirmedBackupPresentationService(NewBackupViewModel backup) : FakePresentationService
    {
        public override Task<(bool, NewBackupViewModel)> ShowCreateBackupWindowAsync() => Task.FromResult((true, backup));
    }

    private sealed class RecordingJobService : FakeJobService
    {
        public string SourceFolders { get; private set; }

        public override Task<JobSessionResult> CreateBackupAsync(string title, string description, bool statusDialog = true, bool fullBackup = false, bool shutdownPC = false, string sourceFolders = "", bool deferDiskSpaceError = false)
        {
            SourceFolders = sourceFolders;
            return base.CreateBackupAsync(title, description, statusDialog, fullBackup, shutdownPC, sourceFolders, deferDiskSpaceError);
        }
    }

    private MainViewModel CreateOverview(IStatusService status, IQueryManager queryManager)
    {
        var configuration = new FakeConfigurationManager { DbStatus = "0" };
        return Create(configuration, new ScriptedOrchestration(configuration), status, queryManager: queryManager);
    }

    private sealed class ScriptedQueryManager : FakeQueryManager
    {
        public TaskCompletionSource<VersionDetails> LastBackup { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<VersionDetails> GetLastBackupAsync() => LastBackup.Task;

        public override Task<VersionChangeStatistics> GetVersionChangeStatisticsAsync(string versionId) => Task.FromResult<VersionChangeStatistics>(null);
    }

    private MainViewModel Create(
        IConfigurationManager configuration,
        IOrchestrationService orchestration,
        IStatusService status,
        IBackupService backupService = null,
        IQueryManager queryManager = null,
        IPresentationService presentationService = null,
        IJobService jobService = null)
    {
        return new MainViewModel(
            presentationService: presentationService,
            statusService: status,
            queryManager: queryManager,
            jobService: jobService,
            scheduledBackupService: null,
            configurationManager: configuration,
            orchestrationService: orchestration,
            dispatcherQueue: dispatcher.DispatcherQueue,
            backupService: backupService);
    }

    /// <summary>The medium was removed shortly after a successful check.</summary>
    private sealed class RemovedMediumBackupService : FakeBackupService
    {
        public override Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true, bool useRecentResult = true) => Task.FromResult(useRecentResult);
    }

    private sealed class WrongStateBackupService : FakeBackupService
    {
        public override Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true, bool useRecentResult = true) => throw new DeviceContainsWrongStateException();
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

        public bool IsCanceling { get; set; }

        public void ReportCanceling() => IsCanceling = true;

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

        public void ReportInsufficientDiskSpace(long requiredBytes) { }
        public Task RequestShowErrorInsufficientDiskSpaceAsync() => Task.CompletedTask;

        public void SetSystemStatus(SystemStatus status)
        {
            SystemStatus = status;
        }

        public bool HasUnseenErrors => false;
        public event EventHandler? UnseenErrorsChanged { add { } remove { } }
        public Task ShowErrorsAsync() => Task.CompletedTask;
        public int ErrorsSeenCalls { get; private set; }
        public void MarkErrorsAsSeen() => ErrorsSeenCalls++;

        public void Initialize()
        {
        }
    }
}
