// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels;
using BSH.MainApp.ViewModels.Windows;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class SetupViewModelTests
{
    [Test]
    public void NewFtpConfiguration_DefaultsToUtf8NoBomEncoding()
    {
        var viewModel = new SetupViewModel(
            new FakeConfigurationManager(),
            setupService: null!,
            orchestrationService: null!,
            jobService: null!,
            navigationService: null!,
            presentationService: null!);

        Assert.That(viewModel.FtpEncoding, Is.EqualTo("UTF-8"));
        Assert.That(viewModel.ImportFtpEncoding, Is.EqualTo("UTF-8"));
    }

    [Test]
    public void ChangingFtpEndpointsClearsTheCorrespondingCertificateException()
    {
        var setup = new SetupViewModel(new FakeConfigurationManager(), null!, null!, null!, null!, null!);
        var switchStorage = new SwitchStorageViewModel(null!);

        setup.FtpAllowUntrustedCertificate = true;
        setup.ImportFtpAllowUntrustedCertificate = true;
        setup.FtpHost = "backup.example";
        Assert.That(setup.FtpAllowUntrustedCertificate, Is.False);
        Assert.That(setup.ImportFtpAllowUntrustedCertificate, Is.True);

        setup.ImportFtpHost = "import.example";
        Assert.That(setup.ImportFtpAllowUntrustedCertificate, Is.False);

        setup.FtpAllowUntrustedCertificate = true;
        setup.ImportFtpAllowUntrustedCertificate = true;
        setup.FtpPort = "1990";
        setup.ImportFtpPort = "1991";
        Assert.That(setup.FtpAllowUntrustedCertificate, Is.False);
        Assert.That(setup.ImportFtpAllowUntrustedCertificate, Is.False);

        switchStorage.FtpAllowUntrustedCertificate = true;
        switchStorage.FtpHost = "switch.example";
        Assert.That(switchStorage.FtpAllowUntrustedCertificate, Is.False);
        switchStorage.FtpAllowUntrustedCertificate = true;
        switchStorage.FtpPort = "1990";
        Assert.That(switchStorage.FtpAllowUntrustedCertificate, Is.False);
    }

    [Test]
    public async Task SwitchShowsProgressAndLocksTheEntriesUntilItIsFinished()
    {
        var service = new FailingOnceSwitchStorageService(new OldMediumNotUpdatedException(new IOException("Simulated full medium")));
        var viewModel = new SwitchStorageViewModel(service);
        var steps = new List<(string? Text, bool CanEdit)>();
        void AddStep() => steps.Add((viewModel.ProgressText, viewModel.CanEdit));
        service.OnCheck = AddStep;
        service.OnSwitch = AddStep;
        viewModel.ConfirmWithoutOldMediumAsync = () =>
        {
            AddStep();
            return Task.FromResult(true);
        };
        viewModel.SelectedMedium = viewModel.MediumOptions[0];
        viewModel.SelectedDrive = new SetupDriveItem { DisplayName = "Test", RootPath = Path.GetTempPath(), DriveType = DriveType.Fixed };

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        var switching = "SwitchStorage_Progress_Switching".GetLocalizedOrKey();
        Assert.That(steps, Is.EqualTo(new (string?, bool)[]
        {
            ("SwitchStorage_Progress_Checking".GetLocalizedOrKey(), false),
            (switching, false),
            (null, false),
            (switching, false),
        }));
        Assert.That(viewModel.HasProgress, Is.False);
        Assert.That(viewModel.CanEdit, Is.True);
    }

    [Test]
    public async Task MediumWithBackupsStopsTheSwitchAndUnlocksTheEntries()
    {
        var service = new FailingOnceSwitchStorageService(new IOException("Must not be reached")) { ContainsBackups = true };
        var viewModel = new SwitchStorageViewModel(service);
        viewModel.SelectedMedium = viewModel.MediumOptions[0];
        viewModel.SelectedDrive = new SetupDriveItem { DisplayName = "Test", RootPath = Path.GetTempPath(), DriveType = DriveType.Fixed };

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo("SwitchStorage_MediumNotEmpty".GetLocalizedOrKey()));
        Assert.That(service.OldMediumUpdates, Is.Empty);
        Assert.That(viewModel.HasProgress, Is.False);
        Assert.That(viewModel.CanEdit, Is.True);
    }

    [TestCase(MediaTargetKind.Ftp, "SwitchStorage_FtpHostUserRequired")]
    [TestCase(MediaTargetKind.Unc, "Setup_Validation_EnterNetworkPath")]
    public async Task MissingEntriesStopTheSwitchAndUnlockTheWindow(MediaTargetKind kind, string messageKey)
    {
        var service = new FailingOnceSwitchStorageService(new IOException("Must not be reached"));
        var viewModel = new SwitchStorageViewModel(service);
        viewModel.SelectedMedium = viewModel.MediumOptions.Single(option => option.Kind == kind);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo(messageKey.GetLocalizedOrKey()));
        Assert.That(viewModel.HasProgress, Is.False);
        Assert.That(viewModel.CanEdit, Is.True);
        Assert.That(viewModel.CancelCommand.CanExecute(null), Is.True);
    }

    [TestCase(false, "SwitchStorage_Failed")]
    [TestCase(true, "SwitchStorage_JobRunning")]
    public async Task FailedMediumSwitchKeepsTheWindowOpenAndCanBeRetried(bool jobRunning, string messageKey)
    {
        var service = new FailingOnceSwitchStorageService(
            jobRunning ? new TaskRunningException() : new IOException("Simulated upload failure"));
        var viewModel = new SwitchStorageViewModel(service);
        viewModel.SelectedMedium = viewModel.MediumOptions[0];
        viewModel.SelectedDrive = new SetupDriveItem { DisplayName = "Test", RootPath = Path.GetTempPath(), DriveType = DriveType.Fixed };

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo(string.Format(messageKey.GetLocalizedOrKey(), "Simulated upload failure")));
        Assert.That(viewModel.TaskCompletionSource.Task.IsCompleted, Is.False);

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.Null);
        Assert.That(await viewModel.TaskCompletionSource.Task, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SwitchContinuesWithoutTheOldMediumOnlyAfterConfirmation(bool confirmed)
    {
        var service = new FailingOnceSwitchStorageService(new OldMediumNotUpdatedException(new IOException("Simulated full medium")));
        var viewModel = new SwitchStorageViewModel(service);
        var questions = 0;
        viewModel.ConfirmWithoutOldMediumAsync = () =>
        {
            questions++;
            Assert.That(viewModel.CancelCommand.CanExecute(null), Is.False, "The window must stay open during the switch.");
            return Task.FromResult(confirmed);
        };
        viewModel.SelectedMedium = viewModel.MediumOptions[0];
        viewModel.SelectedDrive = new SetupDriveItem { DisplayName = "Test", RootPath = Path.GetTempPath(), DriveType = DriveType.Fixed };

        await viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.That(questions, Is.EqualTo(1));
        Assert.That(service.OldMediumUpdates, Is.EqualTo(confirmed ? new[] { true, false } : [true]));
        Assert.That(viewModel.TaskCompletionSource.Task.IsCompleted, Is.EqualTo(confirmed));
        Assert.That(viewModel.ValidationErrorMessage, Is.Null);
        Assert.That(viewModel.CancelCommand.CanExecute(null), Is.True);
    }

    [Test]
    public async Task SuccessfulFtpTestIsNotShownAsAnError()
    {
        await using var server = new VersionMarkerFtpServer("7");
        var viewModel = new SwitchStorageViewModel(null!);
        viewModel.SelectedMedium = viewModel.MediumOptions[1];

        await viewModel.TestFtpConnectionCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo("SwitchStorage_FtpHostUserRequired".GetLocalizedOrKey()));
        Assert.That(viewModel.HasConnectionSuccess, Is.False);

        viewModel.FtpHost = "127.0.0.1";
        viewModel.FtpPort = server.Port.ToString();
        viewModel.FtpUser = "user";
        viewModel.FtpPassword = "password";
        viewModel.FtpFolder = "/backups";
        viewModel.FtpEnforceUnencrypted = true;
        await viewModel.TestFtpConnectionCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.Null);
        Assert.That(viewModel.ConnectionSuccessMessage, Is.EqualTo("SwitchStorage_FtpConnectionSuccessful".GetLocalizedOrKey()));
        Assert.That(viewModel.HasConnectionSuccess, Is.True);

        viewModel.SelectedMedium = viewModel.MediumOptions[0];

        Assert.That(viewModel.HasConnectionSuccess, Is.False);
    }

    [Test]
    public async Task FailedNetworkTestIsShownAsAnError()
    {
        var viewModel = new SwitchStorageViewModel(null!) { UncPath = @"C:\Backups", ConnectionSuccessMessage = "Earlier success" };

        await viewModel.TestUncConnectionCommand.ExecuteAsync(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo("Setup_Validation_EnterNetworkPath".GetLocalizedOrKey()));
        Assert.That(viewModel.HasConnectionSuccess, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ConnectionTestDoesNotBlockTheWindowAndCanBeLeft(bool closeWindow)
    {
        // Accepts the connection, but never answers.
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var viewModel = new SwitchStorageViewModel(null!)
        {
            FtpHost = "127.0.0.1",
            FtpPort = ((IPEndPoint)server.LocalEndpoint).Port.ToString(),
            FtpUser = "user",
            FtpEnforceUnencrypted = true
        };

        var test = viewModel.TestFtpConnectionCommand.ExecuteAsync(null);

        Assert.That(test.IsCompleted, Is.False);
        Assert.That(viewModel.ProgressText, Is.EqualTo("SwitchStorage_Progress_Testing".GetLocalizedOrKey()));
        Assert.That(viewModel.CanEdit, Is.False);
        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.False);
        Assert.That(viewModel.CancelCommand.CanExecute(null), Is.True);

        if (closeWindow)
        {
            viewModel.CancelCommand.Execute(null);
        }

        server.Stop();
        await test;

        Assert.That(viewModel.HasConnectionSuccess, Is.False);
        Assert.That(viewModel.ValidationErrorMessage, closeWindow ? Is.Null : Is.Not.Null);
        Assert.That(viewModel.CanEdit, Is.EqualTo(!closeWindow));
        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.EqualTo(!closeWindow));
    }

    private sealed class FailingOnceSwitchStorageService(Exception failure) : ISwitchStorageService
    {
        public List<bool> OldMediumUpdates { get; } = [];
        public bool ContainsBackups { get; init; }
        public Action? OnCheck { get; set; }
        public Action? OnSwitch { get; set; }

        public bool LocalTargetContainsBackupData(string driveRoot)
        {
            OnCheck?.Invoke();
            return ContainsBackups;
        }

        public Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget) => throw new NotSupportedException();
        public Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget) => throw new NotSupportedException();
        public Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget) => throw new NotSupportedException();
        public Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial, bool updateOldMedium)
        {
            OnSwitch?.Invoke();
            OldMediumUpdates.Add(updateOldMedium);
            return OldMediumUpdates.Count == 1 ? Task.FromException(failure) : Task.CompletedTask;
        }

        public Task SwitchToUncAsync(SwitchStorageUncTarget unc, bool updateOldMedium) => throw new NotSupportedException();
        public Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp, bool updateOldMedium) => throw new NotSupportedException();
    }
}
