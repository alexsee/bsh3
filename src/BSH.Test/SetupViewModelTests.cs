// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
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

        viewModel.TestFtpConnectionCommand.Execute(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo("SwitchStorage_FtpHostUserRequired".GetLocalizedOrKey()));
        Assert.That(viewModel.HasConnectionSuccess, Is.False);

        viewModel.FtpHost = "127.0.0.1";
        viewModel.FtpPort = server.Port.ToString();
        viewModel.FtpUser = "user";
        viewModel.FtpPassword = "password";
        viewModel.FtpFolder = "/backups";
        viewModel.FtpEnforceUnencrypted = true;
        viewModel.TestFtpConnectionCommand.Execute(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.Null);
        Assert.That(viewModel.ConnectionSuccessMessage, Is.EqualTo("SwitchStorage_FtpConnectionSuccessful".GetLocalizedOrKey()));
        Assert.That(viewModel.HasConnectionSuccess, Is.True);

        viewModel.SelectedMedium = viewModel.MediumOptions[0];

        Assert.That(viewModel.HasConnectionSuccess, Is.False);
    }

    [Test]
    public void FailedNetworkTestIsShownAsAnError()
    {
        var viewModel = new SwitchStorageViewModel(null!) { UncPath = @"C:\Backups", ConnectionSuccessMessage = "Earlier success" };

        viewModel.TestUncConnectionCommand.Execute(null);

        Assert.That(viewModel.ValidationErrorMessage, Is.EqualTo("Setup_Validation_EnterNetworkPath".GetLocalizedOrKey()));
        Assert.That(viewModel.HasConnectionSuccess, Is.False);
    }

    private sealed class FailingOnceSwitchStorageService(Exception failure) : ISwitchStorageService
    {
        public List<bool> OldMediumUpdates { get; } = [];

        public bool LocalTargetContainsBackupData(string driveRoot) => false;
        public Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget) => throw new NotSupportedException();
        public Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget) => throw new NotSupportedException();
        public Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget) => throw new NotSupportedException();
        public Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial, bool updateOldMedium)
        {
            OldMediumUpdates.Add(updateOldMedium);
            return OldMediumUpdates.Count == 1 ? Task.FromException(failure) : Task.CompletedTask;
        }

        public Task SwitchToUncAsync(SwitchStorageUncTarget unc, bool updateOldMedium) => throw new NotSupportedException();
        public Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp, bool updateOldMedium) => throw new NotSupportedException();
    }
}
