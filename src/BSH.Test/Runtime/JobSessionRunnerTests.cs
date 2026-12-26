// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Runtime.Ports;
using Brightbits.BSH.Engine.Security;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test.Runtime;

public class JobSessionRunnerTests
{
    [TestCase(ActionType.Restore, false)]
    [TestCase(ActionType.Preview, false)]
    [TestCase(ActionType.Backup, true)]
    [TestCase(ActionType.Delete, true)]
    [TestCase(ActionType.Modify, true)]
    public async Task CheckMediaAsync_RequiresWriteAccessOnlyForActionsThatChangeTheMedium(ActionType action, bool expected)
    {
        var backupService = new BackupServiceStub();
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));

        await jobRuntime.CheckMediaAsync(action);

        Assert.That(backupService.LastCheckMediaRequiredWriteAccess, Is.EqualTo(expected));
    }

    [Test]
    public async Task RunSingleBackupAsync_ReturnsTaskRunning_WhenAnotherTaskIsRunning()
    {
        var backupService = new BackupServiceStub();
        using var jobRuntime = new JobRuntime(backupService, () => true, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.TaskRunning));
        Assert.That(backupService.StartBackupCalls, Is.EqualTo(0));
        Assert.That(presenter.ShowErrorTaskRunningCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task RunSingleBackupAsync_DoesNotResolvePassword_WhenAnotherTaskIsRunning()
    {
        var backupService = new BackupServiceStub { HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => true, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub
        {
            NextPasswordRequest = new JobSessionPasswordRequest("secret", true)
        };
        var storedPasswordAdapter = new StoredPasswordAdapterStub { StoredPassword = "secret" };
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("secret"), storedPasswordAdapter);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.TaskRunning));
        Assert.That(storedPasswordAdapter.GetPasswordCalls, Is.EqualTo(0));
        Assert.That(presenter.RequestPasswordCalls, Is.EqualTo(0));
        Assert.That(backupService.LastPasswordSet, Is.Null);
    }

    [Test]
    public async Task RunSingleBackupAsync_DoesNotShowStartupErrors_WhenStartedSilently()
    {
        var backupService = new BackupServiceStub();
        using var jobRuntime = new JobRuntime(backupService, () => true, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: false);

        Assert.That(result.Started, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.TaskRunning));
        Assert.That(presenter.ShowStatusWindowCalls, Is.EqualTo(0));
        Assert.That(presenter.ShowErrorTaskRunningCalls, Is.EqualTo(0));
        Assert.That(presenter.ShowErrorDeviceNotReadyCalls, Is.EqualTo(0));
        Assert.That(presenter.ShowErrorPasswordRequiredCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task RunSingleBackupAsync_ReturnsDeviceNotReady_WhenMediaIsMissing()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.DeviceNotReady));
        Assert.That(backupService.StartBackupCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task RunSingleBackupAsync_DoesNotResolvePassword_WhenMediaIsMissing()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = false, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub
        {
            NextPasswordRequest = new JobSessionPasswordRequest("secret", true)
        };
        var storedPasswordAdapter = new StoredPasswordAdapterStub { StoredPassword = "secret" };
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("secret"), storedPasswordAdapter);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.DeviceNotReady));
        Assert.That(storedPasswordAdapter.GetPasswordCalls, Is.EqualTo(0));
        Assert.That(presenter.RequestPasswordCalls, Is.EqualTo(0));
        Assert.That(backupService.LastPasswordSet, Is.Null);
    }

    [Test]
    public async Task RunSingleBackupAsync_ReturnsPasswordRequired_WhenPasswordRequestFails()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("secret"), new StoredPasswordAdapterStub());

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.PasswordRequired));
        Assert.That(backupService.StartBackupCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task RunSingleBackupAsync_StartsBackup_WhenSessionCanBePrepared()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true, fullBackup: true, sourceFolders: "C:\\Data");

        Assert.That(result.Started, Is.True);
        Assert.That(result.Canceled, Is.False);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.None));
        Assert.That(backupService.StartBackupCalls, Is.EqualTo(1));
        Assert.That(backupService.LastTitle, Is.EqualTo("title"));
        Assert.That(backupService.LastDescription, Is.EqualTo("description"));
        Assert.That(backupService.LastFullBackup, Is.True);
        Assert.That(backupService.LastSources, Is.EqualTo("C:\\Data"));
        Assert.That(backupService.LastSilent, Is.False);
    }

    [Test]
    public async Task RunSingleBackupAsync_UsesStoredPasswordBeforePrompting()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var storedPasswordAdapter = new StoredPasswordAdapterStub { StoredPassword = "secret" };
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("secret"), storedPasswordAdapter);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.LastPasswordSet, Is.EqualTo("secret"));
        Assert.That(presenter.RequestPasswordCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task RunSingleBackupAsync_PromptsForThePassword_WhenStoredPasswordIsStale()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub { NextPasswordRequest = new JobSessionPasswordRequest("new", false) };
        var storedPasswordAdapter = new StoredPasswordAdapterStub { StoredPassword = "old" };
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("new"), storedPasswordAdapter);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(presenter.RequestPasswordCalls, Is.EqualTo(1));
        Assert.That(backupService.LastPasswordSet, Is.EqualTo("new"));
    }

    [Test]
    public async Task RunSingleBackupAsync_PromptsAndPersistsPassword_WhenStoredPasswordIsUnavailable()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub
        {
            NextPasswordRequest = new JobSessionPasswordRequest("secret", true)
        };
        var storedPasswordAdapter = new StoredPasswordAdapterStub();
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("secret"), storedPasswordAdapter);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.LastPasswordSet, Is.EqualTo("secret"));
        Assert.That(storedPasswordAdapter.StoredPassword, Is.EqualTo("secret"));
    }

    [TestCase("ab\"cd", TestName = "RunSingleRestoreAsync_KeepsQuotationMarkInPassword")]
    [TestCase("abcd", TestName = "RunSingleRestoreAsync_AcceptsPasswordPastedIntoOlderRelease")]
    [TestCase("cdab", TestName = "RunSingleRestoreAsync_AcceptsPasswordTypedIntoOlderRelease")]
    public async Task RunSingleRestoreAsync_UsesThePasswordTheBackupWasEncryptedWith(string backupPassword)
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        presenter.PasswordRequests.Enqueue(new JobSessionPasswordRequest("ab\"cd", true));
        var storedPasswordAdapter = new StoredPasswordAdapterStub();
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash(backupPassword), storedPasswordAdapter);

        var result = await runner.RunSingleRestoreAsync("1", "file", "destination", presenter);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.LastPasswordSet, Is.EqualTo(backupPassword));
        Assert.That(storedPasswordAdapter.StoredPassword, Is.EqualTo(backupPassword));
        Assert.That(presenter.ShowErrorPasswordWrongCalls, Is.EqualTo(0));
    }

    [Test]
    public async Task RunSingleBackupAsync_RetriesPrompt_WhenPasswordIsWrong()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        presenter.PasswordRequests.Enqueue(new JobSessionPasswordRequest("wrong", false));
        presenter.PasswordRequests.Enqueue(new JobSessionPasswordRequest("secret", false));
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => Hash.GetMD5Hash("secret"), new StoredPasswordAdapterStub());

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(presenter.ShowErrorPasswordWrongCalls, Is.EqualTo(1));
        Assert.That(presenter.RequestPasswordCalls, Is.EqualTo(2));
        Assert.That(presenter.LastPasswordAction, Is.EqualTo(ActionType.Backup));
    }

    [Test]
    public async Task RunSingleBackupAsync_UsesLatestPasswordHash_WhenConfigurationChangesAfterConstruction()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, HasPasswordResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub
        {
            NextPasswordRequest = new JobSessionPasswordRequest("new-secret", false)
        };
        var currentHash = Hash.GetMD5Hash("old-secret");
        var runner = new JobSessionRunner(backupService, jobRuntime, () => true, () => currentHash, new StoredPasswordAdapterStub());

        currentHash = Hash.GetMD5Hash("new-secret");

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.LastPasswordSet, Is.EqualTo("new-secret"));
        Assert.That(presenter.ShowErrorPasswordWrongCalls, Is.EqualTo(0));
        Assert.That(presenter.RequestPasswordCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task RunSingleRestoreAsync_StartsRestore_WhenSessionCanBePrepared()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleRestoreAsync("5", "\\file.txt", "C:\\Restore", presenter, statusDialog: true, overwrite: FileOverwrite.Overwrite);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.StartRestoreCalls, Is.EqualTo(1));
        Assert.That(backupService.LastVersion, Is.EqualTo("5"));
        Assert.That(backupService.LastFile, Is.EqualTo("\\file.txt"));
        Assert.That(backupService.LastDestination, Is.EqualTo("C:\\Restore"));
        Assert.That(backupService.LastOverwrite, Is.EqualTo(FileOverwrite.Overwrite));
        Assert.That(backupService.LastSilent, Is.False);
    }

    [Test]
    public async Task RunSingleDeleteAsync_StartsDelete_WhenSessionCanBePrepared()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleDeleteAsync("7", presenter, statusDialog: false);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.StartDeleteCalls, Is.EqualTo(1));
        Assert.That(backupService.LastVersion, Is.EqualTo("7"));
        Assert.That(backupService.LastSilent, Is.True);
    }

    [Test]
    public async Task RunSingleDeleteSingleAsync_StartsDeleteSingle_WhenSessionCanBePrepared()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleDeleteSingleAsync("*.tmp", "\\cache\\", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.StartDeleteSingleCalls, Is.EqualTo(1));
        Assert.That(backupService.LastFileFilter, Is.EqualTo("*.tmp"));
        Assert.That(backupService.LastPathFilter, Is.EqualTo("\\cache\\"));
        Assert.That(backupService.LastVersionIds, Is.Null);
        Assert.That(backupService.LastSilent, Is.False);
    }

    [Test]
    public async Task RunSingleDeleteSingleAsync_ForwardsVersionIds_WhenProvided()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);
        IReadOnlyList<int> versionIds = [2, 5, 9];

        var result = await runner.RunSingleDeleteSingleAsync("report.txt", "\\docs\\", presenter, statusDialog: false, versionIds);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.StartDeleteSingleCalls, Is.EqualTo(1));
        Assert.That(backupService.LastFileFilter, Is.EqualTo("report.txt"));
        Assert.That(backupService.LastPathFilter, Is.EqualTo("\\docs\\"));
        Assert.That(backupService.LastVersionIds, Is.EqualTo(versionIds));
        Assert.That(backupService.LastSilent, Is.True);
    }

    [Test]
    public async Task RunSingleModifyAsync_StartsEdit_WhenSessionCanBePrepared()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleModifyAsync(presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.StartEditCalls, Is.EqualTo(1));
        Assert.That(backupService.LastSilent, Is.False);
    }

    [Test]
    public async Task RunSingleBackupAsync_ReturnsCanceled_WhenOperationRequestsCancellation()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        backupService.OnStartBackup = (_, _) =>
        {
            jobRuntime.Cancel();
            return Task.CompletedTask;
        };

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(result.Canceled, Is.True);
        Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.None));
        Assert.That(backupService.StartBackupCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task RunBatchRestoreAsync_CarriesForwardOverwriteChoice_AndReportsFinishedState()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        presenter.BatchOverwriteChoices.Enqueue(FileOverwrite.Overwrite);
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchRestoreAsync("11", new[] { "\\a.txt", "\\b.txt" }, "C:\\Restore", presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(backupService.StartRestoreCalls, Is.EqualTo(2));
        Assert.That(backupService.RestoreOverwrites, Is.EqualTo(new[] { FileOverwrite.Ask, FileOverwrite.Overwrite }));
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { JobState.RUNNING, JobState.FINISHED }));
        Assert.That(presenter.ProgressUpdates, Is.EqualTo(new[] { "2/1", "2/2" }));
    }

    [Test]
    public async Task RunBatchDeleteAsync_ReportsError_WhenAnyItemFails()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        backupService.DeleteFailures.Enqueue(new FileExceptionEntry() { Exception = new InvalidOperationException("boom") });
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchDeleteAsync(new[] { "5", "6" }, presenter, statusDialog: false);

        Assert.That(result.Started, Is.True);
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.HasErrors, Is.True);
        Assert.That(backupService.StartDeleteCalls, Is.EqualTo(2));
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { JobState.RUNNING, JobState.ERROR }));
        Assert.That(presenter.ReportedExceptions.Count, Is.EqualTo(1));
        Assert.That(presenter.ReportedExceptions[0].Exception.Message, Is.EqualTo("boom"));
    }

    [Test]
    public async Task RunBatchDeleteAsync_ReturnsSucceeded_WhenEveryItemFinishes()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchDeleteAsync(new[] { "5", "6" }, presenter, statusDialog: false);

        Assert.That(result.Succeeded, Is.True);
        Assert.That(backupService.StartDeleteCalls, Is.EqualTo(2));
    }

    [Test]
    public async Task RunBatchDeleteAsync_WithoutVersions_RemovesUnfinishedBackups()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchDeleteAsync([], new JobReportStub(), statusDialog: false);

        Assert.That(result.Succeeded, Is.True);
        Assert.That(backupService.StartDeleteCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task RunBatchDeleteAsync_ReturnsTaskRunning_WhenAnotherTaskIsRunning()
    {
        var backupService = new BackupServiceStub();
        using var jobRuntime = new JobRuntime(backupService, () => true, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchDeleteAsync(new[] { "5" }, presenter, statusDialog: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Failure, Is.EqualTo(JobSessionStartFailure.TaskRunning));
            Assert.That(backupService.StartDeleteCalls, Is.EqualTo(0));
            Assert.That(presenter.ShowErrorTaskRunningCalls, Is.EqualTo(1));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DeleteSessionPreservesCompletedOutcomeAfterLateCancellation(bool batch)
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);
        backupService.OnStartDelete = (report, _) =>
        {
            jobRuntime.Cancel();
            report.ReportState(JobState.FINISHED);
            return Task.CompletedTask;
        };

        var result = batch
            ? await runner.RunBatchDeleteAsync(["5"], presenter, statusDialog: false)
            : await runner.RunSingleDeleteAsync("5", presenter, statusDialog: false);

        Assert.That(result.Succeeded, Is.True);
        Assert.That(presenter.ReportedStates[^1], Is.EqualTo(JobState.FINISHED));
    }

    [Test]
    public async Task RunBatchDeleteAsync_ReportsCanceledAndStopsProcessing_WhenCancellationIsRequested()
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        backupService.OnStartDelete = (_, _) =>
        {
            jobRuntime.Cancel();
            return Task.CompletedTask;
        };

        var result = await runner.RunBatchDeleteAsync(new[] { "5", "6", "7" }, presenter, statusDialog: true);

        Assert.That(result.Started, Is.True);
        Assert.That(result.Canceled, Is.True);
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.HasErrors, Is.False);
        Assert.That(backupService.StartDeleteCalls, Is.EqualTo(1));
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { JobState.RUNNING, JobState.CANCELED }));
        Assert.That(presenter.ProgressUpdates, Is.EqualTo(new[] { "3/1" }));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task Interrupt_KeepsBackupUnlessTheUserCanceledItBefore(bool canceledBefore, bool interrupted)
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var runner = new JobSessionRunner(backupService, jobRuntime);
        backupService.OnStartBackup = (_, _) =>
        {
            if (canceledBefore)
            {
                jobRuntime.Cancel();
            }

            jobRuntime.Interrupt();
            Assert.That(backupService.LastInterruptToken.IsCancellationRequested, Is.EqualTo(interrupted));
            return Task.CompletedTask;
        };

        var result = await runner.RunSingleBackupAsync("title", "", new JobReportStub(), statusDialog: false);
        Assert.That(result.Canceled, Is.True);

        backupService.OnStartBackup = null;
        await runner.RunSingleBackupAsync("title", "", new JobReportStub(), statusDialog: false);
        Assert.That(backupService.LastInterruptToken.IsCancellationRequested, Is.False);
    }

    [Test]
    public async Task PrepareAsync_WhenTaskBecomesBusy_PreservesActiveCancellationToken()
    {
        var isTaskRunning = false;
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(
            backupService,
            () => isTaskRunning,
            _ => throw new AssertionException("Available media should bypass the prompt policy."),
            (_, _) => throw new AssertionException("Available media should bypass the prompt."));
        var activeToken = await jobRuntime.PrepareAsync(ActionType.Backup, statusDialog: false);
        isTaskRunning = true;

        Assert.ThrowsAsync<TaskRunningException>(async () => await jobRuntime.PrepareAsync(ActionType.Delete, statusDialog: false));

        jobRuntime.Cancel();
        Assert.That(activeToken.IsCancellationRequested, Is.True);
    }

    [Test]
    public async Task PrepareAsync_RejectsOverlapWhileFirstMediaCheckIsPending()
    {
        var waitStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishWait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource activeCancellation = null;
        var backupService = new BackupServiceStub { CheckMediaResult = false };
        using var jobRuntime = new JobRuntime(
            backupService,
            () => false,
            silent => !silent,
            async (_, cancellationTokenSource) =>
            {
                activeCancellation = cancellationTokenSource;
                waitStarted.SetResult(true);
                return await finishWait.Task;
            });

        var firstPreparation = jobRuntime.PrepareAsync(ActionType.Backup, statusDialog: true);
        await waitStarted.Task;

        Assert.ThrowsAsync<TaskRunningException>(async () => await jobRuntime.PrepareAsync(ActionType.Delete, statusDialog: true));
        jobRuntime.Cancel();
        Assert.That(activeCancellation.IsCancellationRequested, Is.True);

        finishWait.SetResult(false);
        Assert.ThrowsAsync<DeviceNotReadyException>(async () => await firstPreparation);
    }

    [Test]
    public async Task RunSingleBackupAsync_ReportsThrownExceptionAsErrorOutcome()
    {
        var backupService = new BackupServiceStub
        {
            CheckMediaResult = true,
            OnStartBackup = (_, _) => throw new InvalidOperationException("boom")
        };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: false);

        Assert.That(result.Started, Is.True);
        Assert.That(result.HasErrors, Is.True);
        Assert.That(result.Succeeded, Is.False);
        Assert.That(presenter.ReportedExceptions, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task RunSingleBackupAsync_UsesReportedCanceledStateInOutcome()
    {
        var backupService = new BackupServiceStub
        {
            CheckMediaResult = true,
            OnStartBackup = (report, _) =>
            {
                report.ReportState(JobState.CANCELED);
                return Task.CompletedTask;
            }
        };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: false);

        Assert.That(result.Canceled, Is.True);
        Assert.That(result.Succeeded, Is.False);
    }

    [Test]
    public async Task RunBatchDeleteAsync_StopsAfterOperationCanceledException()
    {
        var backupService = new BackupServiceStub
        {
            CheckMediaResult = true,
            OnStartDelete = (_, _) => Task.FromException(new OperationCanceledException())
        };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchDeleteAsync(new[] { "5", "6" }, presenter, statusDialog: false);

        Assert.That(result.Canceled, Is.True);
        Assert.That(result.Succeeded, Is.False);
        Assert.That(backupService.StartDeleteCalls, Is.EqualTo(1));
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { JobState.RUNNING, JobState.CANCELED }));
    }

    [Test]
    public async Task RunBatchDeleteAsync_UsesReportedErrorStateInOutcome()
    {
        var backupService = new BackupServiceStub
        {
            CheckMediaResult = true,
            OnStartDelete = (report, _) =>
            {
                report.ReportState(JobState.ERROR);
                return Task.CompletedTask;
            }
        };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var presenter = new JobReportStub();
        var runner = new JobSessionRunner(backupService, jobRuntime);

        var result = await runner.RunBatchDeleteAsync(new[] { "5" }, presenter, statusDialog: false);

        Assert.That(result.HasErrors, Is.True);
        Assert.That(result.Succeeded, Is.False);
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { JobState.RUNNING, JobState.ERROR }));
    }

    [Test]
    public async Task RunSingleBackupAsync_RecordsSucceededResult()
    {
        var configuration = new FakeConfigurationManager();
        LastBackupResult resultAtCompletion = null;
        var presenter = new JobReportStub
        {
            OnReportState = state =>
            {
                if (state == JobState.FINISHED)
                {
                    resultAtCompletion = LastBackupResult.FromJson(configuration.LastBackupResult);
                }
            }
        };
        var result = await RunRecordedBackupAsync(configuration, (report, _) =>
        {
            configuration.LastBackupDone = "17-10-2026 16-00-00";
            report.ReportState(JobState.FINISHED);
            return Task.CompletedTask;
        }, presenter);

        Assert.That(resultAtCompletion?.Outcome, Is.EqualTo(BackupOutcome.Succeeded), "completion observers must see the saved result");
        Assert.That(result.Outcome, Is.EqualTo(BackupOutcome.Succeeded));
        Assert.That(result.FailedFileCount, Is.Zero);
    }

    [Test]
    public async Task RunSingleBackupAsync_RecordsCompletedWithErrors_WhenVersionWasWrittenDespiteFileErrors()
    {
        var configuration = new FakeConfigurationManager { LastBackupDone = "16-10-2026 20-00-00" };
        var result = await RunRecordedBackupAsync(configuration, (report, _) =>
        {
            configuration.LastBackupDone = "17-10-2026 16-00-00";
            report.ReportExceptions(new Collection<FileExceptionEntry> { CreateFileError("locked.pst", "File is in use") }, true);
            report.ReportState(JobState.ERROR);
            return Task.CompletedTask;
        });

        Assert.That(result.Outcome, Is.EqualTo(BackupOutcome.CompletedWithErrors));
        Assert.That(result.FailedFileCount, Is.EqualTo(1));
        Assert.That(result.FailedFiles[0].Path, Does.EndWith("locked.pst"));
        Assert.That(result.FailedFiles[0].Message, Is.EqualTo("File is in use"));
        Assert.That(result.FailedFiles[0].Reason, Is.EqualTo(FileErrorReason.InUse));
    }

    [Test]
    public async Task RunSingleBackupAsync_RecordsFailure_WhenFileErrorsRolledBackTheVersion()
    {
        var configuration = new FakeConfigurationManager { LastBackupDone = "16-10-2026 20-00-00" };
        var result = await RunRecordedBackupAsync(configuration, (report, _) =>
        {
            report.ReportExceptions(new Collection<FileExceptionEntry> { CreateFileError("a.txt", "Access denied") }, true);
            report.ReportState(JobState.ERROR);
            return Task.CompletedTask;
        });

        Assert.That(result.Outcome, Is.EqualTo(BackupOutcome.Failed));
        Assert.That(result.FailureReason, Is.EqualTo(BackupFailureReason.Other));
        Assert.That(result.FailedFileCount, Is.EqualTo(1));
    }

    [Test]
    public async Task RunSingleBackupAsync_RecordsDeviceNotReady_WhenJobThrowsDeviceNotReady()
    {
        var configuration = new FakeConfigurationManager();
        var result = await RunRecordedBackupAsync(configuration, (_, _) => throw new DeviceNotReadyException());

        Assert.That(result.Outcome, Is.EqualTo(BackupOutcome.Failed));
        Assert.That(result.FailureReason, Is.EqualTo(BackupFailureReason.DeviceNotReady));
    }

    [Test]
    public async Task RunSingleBackupAsync_RecordsInsufficientDiskSpace_WhenJobAbortsForSpace()
    {
        var configuration = new FakeConfigurationManager();
        var result = await RunRecordedBackupAsync(configuration, async (report, _) =>
        {
            await report.RequestShowErrorInsufficientDiskSpaceAsync();
            report.ReportState(JobState.CANCELED);
        });

        Assert.That(result.Outcome, Is.EqualTo(BackupOutcome.Failed));
        Assert.That(result.FailureReason, Is.EqualTo(BackupFailureReason.InsufficientDiskSpace));
    }

    [Test]
    public async Task RunSingleBackupAsync_KeepsPreviousResult_WhenUserCancels()
    {
        var previous = new LastBackupResult { Outcome = BackupOutcome.Succeeded, CompletedAt = new DateTime(2026, 10, 16) };
        var configuration = new FakeConfigurationManager { LastBackupResult = previous.ToJson() };
        var backupService = new BackupServiceStub { CheckMediaResult = true };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var runner = new JobSessionRunner(backupService, jobRuntime, backupResultRecorder: new BackupResultRecorder(configuration));
        backupService.OnStartBackup = (_, _) =>
        {
            jobRuntime.Cancel();
            return Task.CompletedTask;
        };

        await runner.RunSingleBackupAsync("title", "description", new JobReportStub(), statusDialog: false);

        Assert.That(configuration.LastBackupResult, Is.EqualTo(previous.ToJson()));
    }

    [Test]
    public async Task RunSingleBackupAsync_RecordsDeviceNotReady_WhenSessionCannotStart()
    {
        var configuration = new FakeConfigurationManager();
        var backupService = new BackupServiceStub { CheckMediaResult = false };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var runner = new JobSessionRunner(backupService, jobRuntime, backupResultRecorder: new BackupResultRecorder(configuration));

        var presenter = new JobReportStub();
        await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: false);

        var result = LastBackupResult.FromJson(configuration.LastBackupResult);
        Assert.That(result.Outcome, Is.EqualTo(BackupOutcome.Failed));
        Assert.That(result.FailureReason, Is.EqualTo(BackupFailureReason.DeviceNotReady));
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { JobState.ERROR }));
    }

    [TestCase(false, 1, JobState.ERROR)]
    [TestCase(true, 0, JobState.CANCELED)]
    public async Task RunSingleBackupAsync_ReturnsInsufficientDiskSpaceAndDefersErrorOnRequest(bool defer, int expectedErrors, JobState expectedState)
    {
        var presenter = new JobReportStub();
        var result = await RunBackupAsync(presenter, async (report, _) =>
        {
            report.ReportInsufficientDiskSpace(5000);
            await report.RequestShowErrorInsufficientDiskSpaceAsync();
            report.ReportState(JobState.ERROR);
        }, defer);

        Assert.That(result.InsufficientDiskSpace, Is.True);
        Assert.That(result.RequiredDiskSpaceBytes, Is.EqualTo(5000));
        Assert.That(presenter.InsufficientDiskSpaceErrors, Is.EqualTo(expectedErrors));
        Assert.That(presenter.ReportedStates, Is.EqualTo(new[] { expectedState }));

        if (defer)
        {
            await JobSessionRunner.ReportInsufficientDiskSpaceAsync(result, presenter, silent: true);

            Assert.That(presenter.InsufficientDiskSpaceErrors, Is.EqualTo(1));
            Assert.That(presenter.ReportedStates[^1], Is.EqualTo(JobState.ERROR));
        }

        Assert.That(presenter.RequiredBytesWhenShown, Is.EqualTo(5000));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RunSingleBackupAsync_ReturnsSavedWithFileErrorsOnlyWhenJobReportsIt(bool saved)
    {
        var result = await RunBackupAsync(new JobReportStub(), (report, _) =>
        {
            if (saved)
            {
                report.ReportSavedWithFileErrors();
            }

            report.ReportState(JobState.ERROR);
            return Task.CompletedTask;
        });

        Assert.That(result.HasErrors, Is.True);
        Assert.That(result.SavedWithFileErrors, Is.EqualTo(saved));
        Assert.That(result.InsufficientDiskSpace, Is.False);
    }

    [Test]
    public async Task RunSingleBackupAsync_UserCancellationIsNotInsufficientDiskSpace()
    {
        var result = await RunBackupAsync(new JobReportStub(), (report, _) =>
        {
            report.ReportInsufficientDiskSpace(5000);
            throw new OperationCanceledException();
        }, deferDiskSpaceError: true);

        Assert.That(result.Canceled, Is.True);
        Assert.That(result.InsufficientDiskSpace, Is.False);
    }

    private static async Task<JobSessionResult> RunBackupAsync(
        JobReportStub presenter,
        Func<IJobReport, CancellationToken, Task> onStartBackup,
        bool deferDiskSpaceError = false)
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, OnStartBackup = onStartBackup };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var runner = new JobSessionRunner(backupService, jobRuntime, backupResultRecorder: new BackupResultRecorder(new FakeConfigurationManager()));

        return await runner.RunSingleBackupAsync("title", "description", presenter, statusDialog: false, deferDiskSpaceError: deferDiskSpaceError);
    }

    private static async Task<LastBackupResult> RunRecordedBackupAsync(
        FakeConfigurationManager configuration,
        Func<IJobReport, CancellationToken, Task> onStartBackup,
        JobReportStub presenter = null)
    {
        var backupService = new BackupServiceStub { CheckMediaResult = true, OnStartBackup = onStartBackup };
        using var jobRuntime = new JobRuntime(backupService, () => false, _ => false, (_, _) => Task.FromResult(false));
        var recorder = new BackupResultRecorder(configuration, () => new DateTime(2026, 10, 17, 16, 0, 0));
        var runner = new JobSessionRunner(backupService, jobRuntime, backupResultRecorder: recorder);

        await runner.RunSingleBackupAsync("title", "description", presenter ?? new JobReportStub(), statusDialog: false);

        return recorder.Load();
    }

    private static FileExceptionEntry CreateFileError(string fileName, string message)
    {
        return new FileExceptionEntry
        {
            File = new FileTableRow { FileName = fileName, FilePath = "Docs", FileRoot = @"C:\Users\Anna" },
            // ERROR_SHARING_VIOLATION
            Exception = new FileNotProcessedException(new IOException(message, unchecked((int)0x80070020)))
        };
    }

    private sealed class BackupServiceStub : FakeBackupService
    {
        public bool CheckMediaResult { get; set; } = true;
        public bool HasPasswordResult { get; set; } = true;
        public int StartBackupCalls { get; private set; }
        public int StartRestoreCalls { get; private set; }
        public int StartDeleteCalls { get; private set; }
        public int StartDeleteSingleCalls { get; private set; }
        public int StartEditCalls { get; private set; }
        public string LastTitle { get; private set; }
        public string LastDescription { get; private set; }
        public string LastVersion { get; private set; }
        public string LastFile { get; private set; }
        public string LastDestination { get; private set; }
        public string LastFileFilter { get; private set; }
        public string LastPathFilter { get; private set; }
        public IReadOnlyList<int> LastVersionIds { get; private set; }
        public bool LastFullBackup { get; private set; }
        public string LastSources { get; private set; }
        public bool LastSilent { get; private set; }
        public string LastPasswordSet { get; private set; }
        public bool? LastCheckMediaRequiredWriteAccess { get; private set; }
        public FileOverwrite LastOverwrite { get; private set; }
        public System.Collections.Generic.List<FileOverwrite> RestoreOverwrites { get; } = new();
        public System.Collections.Generic.Queue<FileExceptionEntry> DeleteFailures { get; } = new();
        public Func<IJobReport, CancellationToken, Task> OnStartBackup { get; set; }
        public CancellationToken LastInterruptToken { get; private set; }
        public Func<IJobReport, CancellationToken, Task> OnStartDelete { get; set; }

        public override Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true, bool useRecentResult = true)
        {
            LastCheckMediaRequiredWriteAccess = requireWriteAccess;
            return Task.FromResult(CheckMediaResult);
        }

        public override bool HasPassword() => HasPasswordResult;
        public override void SetPassword(string password) => LastPasswordSet = password;

        public override Task StartBackup(string title, string description, IJobReport jobReport, CancellationToken cancellationToken, bool fullBackup = false, string sources = "", bool silent = false, CancellationToken interruptToken = default)
        {
            LastInterruptToken = interruptToken;
            StartBackupCalls++;
            LastTitle = title;
            LastDescription = description;
            LastFullBackup = fullBackup;
            LastSources = sources;
            LastSilent = silent;
            return OnStartBackup?.Invoke(jobReport, cancellationToken) ?? Task.CompletedTask;
        }

        public override Task StartDelete(string version, IJobReport jobReport, CancellationToken cancellationToken, bool silent = false)
        {
            StartDeleteCalls++;
            LastVersion = version;
            LastSilent = silent;
            if (DeleteFailures.Count > 0)
            {
                jobReport.ReportExceptions(new Collection<FileExceptionEntry> { DeleteFailures.Dequeue() }, silent);
            }

            return OnStartDelete?.Invoke(jobReport, cancellationToken) ?? Task.CompletedTask;
        }

        public override Task StartDeleteSingle(string fileFilter, string pathFilter, IJobReport jobReport, CancellationToken cancellationToken, bool silent = false, IReadOnlyList<int> versionIds = null)
        {
            StartDeleteSingleCalls++;
            LastFileFilter = fileFilter;
            LastPathFilter = pathFilter;
            LastVersionIds = versionIds;
            LastSilent = silent;
            return Task.CompletedTask;
        }

        public override Task StartEdit(IJobReport jobReport, CancellationToken cancellationToken, bool silent = false)
        {
            StartEditCalls++;
            LastSilent = silent;
            return Task.CompletedTask;
        }

        public override Task StartRestore(string version, string file, string destination, IJobReport jobReport, CancellationToken cancellationToken, FileOverwrite overwrite = FileOverwrite.Ask, bool silent = false)
        {
            StartRestoreCalls++;
            LastVersion = version;
            LastFile = file;
            LastDestination = destination;
            LastOverwrite = overwrite;
            LastSilent = silent;
            RestoreOverwrites.Add(overwrite);
            return Task.CompletedTask;
        }
    }

    private sealed class JobReportStub : IJobSessionPresenter
    {
        public Action<JobState> OnReportState { get; set; }
        public void ReportAction(ActionType action, bool silent) => requiredBytes = 0;
        public void ReportState(JobState jobState)
        {
            ReportedStates.Add(jobState);
            OnReportState?.Invoke(jobState);
        }
        public void ReportStatus(string title, string text) { }
        public void ReportProgress(int total, int current) => ProgressUpdates.Add($"{total}/{current}");
        public void ReportFileProgress(string file) { }
        public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent)
        {
            foreach (var file in files)
            {
                ReportedExceptions.Add(file);
            }
        }
        public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile) => Task.FromResult(RequestOverwriteResult.None);
        public Task RequestShowErrorInsufficientDiskSpaceAsync()
        {
            InsufficientDiskSpaceErrors++;
            RequiredBytesWhenShown = requiredBytes;
            return Task.CompletedTask;
        }

        public void ReportInsufficientDiskSpace(long requiredBytes) => this.requiredBytes = requiredBytes;

        private long requiredBytes;
        public long RequiredBytesWhenShown { get; private set; }

        public int InsufficientDiskSpaceErrors { get; private set; }

        public int ShowStatusWindowCalls { get; private set; }
        public int ShowErrorTaskRunningCalls { get; private set; }
        public int ShowErrorDeviceNotReadyCalls { get; private set; }
        public int ShowErrorPasswordRequiredCalls { get; private set; }
        public int ShowErrorPasswordWrongCalls { get; private set; }
        public int RequestPasswordCalls { get; private set; }
        public ActionType? LastPasswordAction { get; private set; }
        public JobSessionPasswordRequest NextPasswordRequest { get; set; }
        public System.Collections.Generic.Queue<JobSessionPasswordRequest> PasswordRequests { get; } = new();
        public System.Collections.Generic.Queue<FileOverwrite> BatchOverwriteChoices { get; } = new();
        public System.Collections.Generic.List<JobState> ReportedStates { get; } = new();
        public System.Collections.Generic.List<string> ProgressUpdates { get; } = new();
        public System.Collections.Generic.List<FileExceptionEntry> ReportedExceptions { get; } = new();

        public Task ShowStatusWindowAsync()
        {
            ShowStatusWindowCalls++;
            return Task.CompletedTask;
        }

        public Task CompleteAsync(bool triggerShutdown = false, bool honorCompletionActions = true) => Task.CompletedTask;

        public Task ShowErrorTaskRunningAsync()
        {
            ShowErrorTaskRunningCalls++;
            return Task.CompletedTask;
        }

        public Task ShowErrorDeviceNotReadyAsync()
        {
            ShowErrorDeviceNotReadyCalls++;
            return Task.CompletedTask;
        }

        public Task ShowErrorPasswordRequiredAsync()
        {
            ShowErrorPasswordRequiredCalls++;
            return Task.CompletedTask;
        }

        public Task<JobSessionPasswordRequest> RequestPasswordAsync(ActionType action)
        {
            RequestPasswordCalls++;
            LastPasswordAction = action;
            if (PasswordRequests.Count > 0)
            {
                return Task.FromResult(PasswordRequests.Dequeue());
            }

            return Task.FromResult(NextPasswordRequest);
        }

        public Task ShowErrorPasswordWrongAsync()
        {
            ShowErrorPasswordWrongCalls++;
            return Task.CompletedTask;
        }

        public FileOverwrite ResolveBatchOverwriteChoice(FileOverwrite currentOverwrite)
        {
            if (BatchOverwriteChoices.Count > 0)
            {
                return BatchOverwriteChoices.Dequeue();
            }

            return currentOverwrite;
        }
    }

    private sealed class StoredPasswordAdapterStub : IStoredPasswordAdapter
    {
        public string StoredPassword { get; set; } = string.Empty;
        public int GetPasswordCalls { get; private set; }
        public int StorePasswordCalls { get; private set; }

        public Task<string> GetPasswordAsync()
        {
            GetPasswordCalls++;
            return Task.FromResult(StoredPassword);
        }

        public Task StorePasswordAsync(string password)
        {
            StorePasswordCalls++;
            StoredPassword = password;
            return Task.CompletedTask;
        }
    }
}
