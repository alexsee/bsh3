// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Exceptions;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels;
using BSH.MainApp.ViewModels.Windows;
using BSH.Test.Fakes;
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

    private sealed class FailingOnceSwitchStorageService(Exception failure) : ISwitchStorageService
    {
        private int calls;

        public bool LocalTargetContainsBackupData(string driveRoot) => false;
        public void SyncDatabaseToCurrentMedium(string databaseFile) => throw new NotSupportedException();
        public Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial) =>
            ++calls == 1 ? Task.FromException(failure) : Task.CompletedTask;
        public Task SwitchToUncAsync(SwitchStorageUncTarget unc) => throw new NotSupportedException();
        public Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp) => throw new NotSupportedException();
    }
}
