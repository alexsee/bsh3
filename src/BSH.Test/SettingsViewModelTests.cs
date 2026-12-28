// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using Microsoft.UI.Xaml.Controls;
using NUnit.Framework;
using Windows.UI.Popups;

namespace BSH.Test;

[TestFixture]
public class SettingsViewModelTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void FtpCertificateExceptionIsPersistedAndClearedOnEndpointEdit(bool editHost)
    {
        var configuration = CreateFtpConfiguration();
        var viewModel = CreateHarness(configuration).ViewModel;
        viewModel.OnNavigatedTo(null);
        viewModel.FtpRemoteAllowUntrustedCertificate = true;
        Assert.That(configuration.FtpAllowUntrustedCertificate, Is.True);

        viewModel = CreateHarness(configuration).ViewModel;
        viewModel.OnNavigatedTo(null);
        Assert.That(viewModel.FtpRemoteAllowUntrustedCertificate, Is.True);

        if (editHost)
        {
            viewModel.FtpRemoteHost = "other.example";
        }
        else
        {
            viewModel.FtpRemotePort = 2121;
        }

        Assert.That(viewModel.FtpRemoteAllowUntrustedCertificate, Is.False);
        Assert.That(configuration.FtpAllowUntrustedCertificate, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task FtpConnectionTestReportsResultAndHonorsEncryptionMode(bool allowPlainFtp)
    {
        await using var server = new VersionMarkerFtpServer("7");
        var configuration = CreateFtpConfiguration();
        configuration.FtpHost = "127.0.0.1";
        configuration.FtpPort = server.Port.ToString();
        configuration.FtpFolder = "/";
        configuration.FtpEncryptionMode = allowPlainFtp ? "0" : "3";
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.CheckFtpRemote();

        Assert.That(server.LoggedIn, Is.EqualTo(allowPlainFtp));
        Assert.That(harness.PresentationService.MessageBoxCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task FtpConnectionTestDoesNotBlockThePage()
    {
        // Accepts the connection, but never answers.
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var configuration = CreateFtpConfiguration();
        configuration.FtpHost = "127.0.0.1";
        configuration.FtpPort = ((IPEndPoint)server.LocalEndpoint).Port.ToString();
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        var test = harness.ViewModel.CheckFtpRemote();

        Assert.That(test.IsCompleted, Is.False);
        Assert.That(harness.ViewModel.IsTestingFtpRemote, Is.True);

        server.Stop();
        await test;

        Assert.That(harness.ViewModel.IsTestingFtpRemote, Is.False);
        Assert.That(harness.PresentationService.MessageBoxCalls, Is.EqualTo(1));
    }

    [Test]
    public void FtpFields_PersistAndReloadAcrossNavigation()
    {
        var configuration = CreateFtpConfiguration();
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        harness.ViewModel.FtpRemoteHost = "ftp.page.example";
        harness.ViewModel.FtpRemotePort = 2121;
        harness.ViewModel.FtpRemoteUser = "page-user";
        harness.ViewModel.FtpRemotePassword = "page-secret";
        harness.ViewModel.FtpRemotePath = @"backups\home";
        harness.ViewModel.OnNavigatedFrom();

        Assert.Multiple(() =>
        {
            Assert.That(configuration.FtpHost, Is.EqualTo("ftp.page.example"));
            Assert.That(configuration.FtpPort, Is.EqualTo("2121"));
            Assert.That(configuration.FtpUser, Is.EqualTo("page-user"));
            Assert.That(configuration.FtpPass, Is.EqualTo("page-secret"));
            Assert.That(configuration.FtpFolder, Is.EqualTo(FtpStorage.GetFtpPath(@"backups\home")));
        });

        var reloaded = CreateHarness(configuration).ViewModel;
        reloaded.OnNavigatedTo(null);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.FtpRemoteHost, Is.EqualTo("ftp.page.example"));
            Assert.That(reloaded.FtpRemotePort, Is.EqualTo(2121));
            Assert.That(reloaded.FtpRemoteUser, Is.EqualTo("page-user"));
            Assert.That(reloaded.FtpRemotePassword, Is.EqualTo("page-secret"));
            Assert.That(reloaded.FtpRemotePath, Is.EqualTo(FtpStorage.GetFtpPath(@"backups\home")));
        });
    }

    [Test]
    public void FtpTestConnection_UsesDisplayedFields_NotStaleStoredCredentials()
    {
        var configuration = CreateFtpConfiguration();
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        harness.ViewModel.FtpRemoteHost = "ftp.page.example";
        harness.ViewModel.FtpRemotePort = 2121;
        harness.ViewModel.FtpRemoteUser = "page-user";
        harness.ViewModel.FtpRemotePassword = "page-secret";
        harness.ViewModel.FtpRemotePath = "/page-path";
        harness.ViewModel.FtpRemoteEncoding = "ISO-8859-1";

        configuration.FtpHost = "ftp.stale.example";
        configuration.FtpPort = "21";
        configuration.FtpUser = "stale-user";
        configuration.FtpPass = "stale-secret";
        configuration.FtpFolder = "/stale-path";
        configuration.FtpCoding = "UTF8";

        var probe = harness.ViewModel.GetDisplayedFtpConnectionValues();

        Assert.Multiple(() =>
        {
            Assert.That(probe.Host, Is.EqualTo("ftp.page.example"));
            Assert.That(probe.Port, Is.EqualTo(2121));
            Assert.That(probe.User, Is.EqualTo("page-user"));
            Assert.That(probe.Password, Is.EqualTo("page-secret"));
            Assert.That(probe.Path, Is.EqualTo("/page-path"));
            Assert.That(probe.Encoding, Is.EqualTo("ISO-8859-1"));
            Assert.That(configuration.FtpHost, Is.EqualTo("ftp.stale.example"));
        });
    }

    [Test]
    public void Options_WhenEncryptAndCompressionAreBothSet_ShowsEncryption()
    {
        var configuration = new FakeConfigurationManager
        {
            Encrypt = 1,
            Compression = 1
        };
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        Assert.That(harness.ViewModel.ModeType, Is.EqualTo(ModeType.Encryption));
        Assert.That(harness.ViewModel.CanSelectNonEncryptionMode, Is.False);
    }

    [Test]
    public async Task RegularOrCompress_WhileEncrypted_DoesNotClearEncryptWithoutDecryptJob()
    {
        var configuration = new FakeConfigurationManager { Encrypt = 1, Compression = 0 };
        var harness = CreateHarness(configuration);
        harness.JobService.RequestPasswordResult = false;
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeModeTypeAsync(ModeType.RegularCopy);
        await harness.ViewModel.ChangeModeTypeAsync(ModeType.Compression);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.Encrypt, Is.EqualTo(1));
            Assert.That(configuration.Compression, Is.EqualTo(0));
            Assert.That(harness.ViewModel.ModeType, Is.EqualTo(ModeType.Encryption));
            Assert.That(harness.JobService.ModifyBackupCalls, Is.EqualTo(0));
        });
    }

    [TestCase(MediaType.LocalDevice)]
    [TestCase(MediaType.FileTransferServer)]
    public async Task TurningEncryptionOff_DecryptsBackupsAndDeletesNothing(MediaType mediumType)
    {
        var configuration = new FakeConfigurationManager
        {
            MediumType = mediumType,
            Encrypt = 1,
            EncryptPassMD5 = "existing-hash"
        };
        var harness = CreateHarness(configuration);
        harness.QueryManager.Versions = [new VersionDetails { Id = "1" }];
        harness.JobService.ClearEncryptionOnModify = true;
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.DisableEncryptionCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(harness.JobService.CheckMediaCalls, Is.EqualTo(new[] { ActionType.Modify }));
            Assert.That(harness.JobService.RequestPasswordCalls, Is.EqualTo(new[] { ActionType.Modify }));
            Assert.That(harness.JobService.ModifyBackupCalls, Is.EqualTo(1));
            Assert.That(harness.JobService.DeleteBackupsCalls, Is.Empty);
            Assert.That(configuration.Encrypt, Is.EqualTo(0));
            Assert.That(harness.ViewModel.ModeType, Is.EqualTo(ModeType.RegularCopy));
        });
    }

    [TestCase(false, true, 0)]
    [TestCase(true, false, 0)]
    [TestCase(true, true, 1, TestName = "TurningEncryptionOff_OnFtp_WhenDecryptionDoesNotComplete_KeepsEncryption")]
    public async Task TurningEncryptionOff_OnFtp_WhenItCannotFinish_KeepsEncryption(
        bool mediaAvailable,
        bool passwordProvided,
        int modifyCalls)
    {
        var configuration = new FakeConfigurationManager
        {
            MediumType = MediaType.FileTransferServer,
            Encrypt = 1,
            EncryptPassMD5 = "existing-hash"
        };
        var harness = CreateHarness(configuration);
        harness.QueryManager.Versions = [new VersionDetails { Id = "1" }];
        harness.JobService.CheckMediaResult = mediaAvailable;
        harness.JobService.RequestPasswordResult = passwordProvided;
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.DisableEncryptionCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(harness.JobService.ModifyBackupCalls, Is.EqualTo(modifyCalls));
            Assert.That(harness.JobService.DeleteBackupsCalls, Is.Empty);
            Assert.That(configuration.Encrypt, Is.EqualTo(1));
            Assert.That(configuration.EncryptPassMD5, Is.EqualTo("existing-hash"));
            Assert.That(harness.ViewModel.ModeType, Is.EqualTo(ModeType.Encryption));
        });
    }

    [Test]
    public void ChangingUnencryptedFtp_PersistsAndDeletesNothing()
    {
        var configuration = CreateFtpConfiguration();
        var harness = CreateHarness(configuration);
        harness.QueryManager.Versions = [new VersionDetails { Id = "10" }];
        harness.ViewModel.OnNavigatedTo(null);

        harness.ViewModel.FtpRemoteEnforceUnencrypted = true;
        var enforced = configuration.FtpEncryptionMode;
        harness.ViewModel.FtpRemoteEnforceUnencrypted = false;

        Assert.Multiple(() =>
        {
            Assert.That(enforced, Is.EqualTo("0"));
            Assert.That(configuration.FtpEncryptionMode, Is.EqualTo("3"));
            Assert.That(harness.JobService.DeleteBackupsCalls, Is.Empty);
        });
    }

    [Test]
    public async Task TurningEncryptionOn_ClearsCompression_AndShowsEncryption()
    {
        var configuration = new FakeConfigurationManager { Compression = 1, Encrypt = 0 };
        var harness = CreateHarness(configuration);
        harness.PresentationService.Password = "secret";
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeModeTypeAsync(ModeType.Encryption);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.Encrypt, Is.EqualTo(1));
            Assert.That(configuration.Compression, Is.EqualTo(0));
            Assert.That(configuration.EncryptPassMD5, Is.EqualTo(Hash.GetMD5Hash("secret")));
            Assert.That(harness.ViewModel.ModeType, Is.EqualTo(ModeType.Encryption));
        });
    }

    [Test]
    public async Task SwitchingLocalToFtp_AppliesFtpTargetAndClearsLocalPath()
    {
        var configuration = new FakeConfigurationManager
        {
            MediumType = MediaType.LocalDevice,
            BackupFolder = @"D:\Backups",
            MediaVolumeSerial = "ABCDEF12",
            FtpHost = "",
            FtpPort = "",
            FtpUser = "",
            FtpPass = "",
            FtpFolder = ""
        };
        var harness = CreateHarness(configuration);
        harness.QueryManager.Versions =
        [
            new VersionDetails { Id = "1" },
            new VersionDetails { Id = "2" }
        ];
        harness.ViewModel.OnNavigatedTo(null);

        harness.ViewModel.FtpRemoteHost = "ftp.example.com";
        harness.ViewModel.FtpRemotePort = 21;
        harness.ViewModel.FtpRemoteUser = "ftp-user";
        harness.ViewModel.FtpRemotePassword = "ftp-pass";
        harness.ViewModel.FtpRemotePath = "/backups";

        await harness.ViewModel.ChangeSelectedMediaTypeAsync(MediaType.FileTransferServer);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.MediumType, Is.EqualTo(MediaType.FileTransferServer));
            Assert.That(configuration.BackupFolder, Is.EqualTo(""));
            Assert.That(configuration.MediaVolumeSerial, Is.EqualTo(""));
            Assert.That(configuration.FtpHost, Is.EqualTo("ftp.example.com"));
            Assert.That(configuration.FtpUser, Is.EqualTo("ftp-user"));
            Assert.That(harness.JobService.DeleteBackupsCalls, Has.Count.EqualTo(1));
            Assert.That(harness.JobService.DeleteBackupsCalls[0], Is.EqualTo(new[] { "1", "2" }));
        });
    }

    [Test]
    public async Task SwitchingFtpToLocal_AppliesLocalTargetAndClearsFtpFields()
    {
        var configuration = new FakeConfigurationManager
        {
            MediumType = MediaType.FileTransferServer,
            BackupFolder = "",
            FtpHost = "ftp.old",
            FtpPort = "21",
            FtpUser = "ftp-user",
            FtpPass = "ftp-pass",
            FtpFolder = "/old",
            FtpCoding = "UTF8",
            FtpEncryptionMode = "3"
        };
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);
        harness.ViewModel.LocalDevicePath = @"D:\Backups";

        await harness.ViewModel.ChangeSelectedMediaTypeAsync(MediaType.LocalDevice);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.MediumType, Is.EqualTo(MediaType.LocalDevice));
            Assert.That(configuration.BackupFolder, Is.EqualTo(@"D:\Backups"));
            Assert.That(configuration.FtpHost, Is.EqualTo(""));
            Assert.That(configuration.FtpUser, Is.EqualTo(""));
            Assert.That(configuration.FtpPass, Is.EqualTo(""));
            Assert.That(configuration.FtpFolder, Is.EqualTo(""));
            Assert.That(configuration.FtpCoding, Is.EqualTo(""));
            Assert.That(configuration.FtpEncryptionMode, Is.EqualTo(""));
        });
    }

    [TestCase(JobSessionStartFailure.TaskRunning, false, false, "JobRunning")]
    [TestCase(JobSessionStartFailure.DeviceNotReady, false, false, "MediumNotReady")]
    [TestCase(JobSessionStartFailure.None, true, false, "Canceled")]
    [TestCase(JobSessionStartFailure.None, false, true, "Failed")]
    public async Task ChangingMediaType_WhenDeletionDoesNotComplete_KeepsTheOldTarget(
        JobSessionStartFailure failure,
        bool canceled,
        bool hasErrors,
        string reason)
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.QueryManager.Versions = [new VersionDetails { Id = "1" }, new VersionDetails { Id = "2" }];
        harness.JobService.DeleteBackupsResult = new JobSessionResult
        {
            Started = failure == JobSessionStartFailure.None,
            Failure = failure,
            Canceled = canceled,
            HasErrors = hasErrors
        };
        // The first backup is already deleted when the deletion stops.
        harness.JobService.OnDeleteBackups = () => harness.QueryManager.Versions.RemoveAt(0);
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeSelectedMediaTypeAsync(MediaType.FileTransferServer);

        AssertMediaTypeUnchanged(harness, configuration, reason);
        Assert.That(harness.QueryManager.Versions, Has.Count.EqualTo(1));
    }

    [TestCase(true, "JobRunning")]
    [TestCase(false, "Failed")]
    public async Task ChangingMediaType_WhenAJobInterferes_KeepsTheOldTarget(bool jobRunning, string reason)
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.SwitchStorageService.JobRunning = jobRunning;
        harness.SwitchStorageService.BackupsRemain = !jobRunning;
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeSelectedMediaTypeAsync(MediaType.FileTransferServer);

        AssertMediaTypeUnchanged(harness, configuration, reason);
    }

    [Test]
    public async Task ChangingMediaType_WithoutBackups_NeedsNoDeletion()
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.JobService.DeleteBackupsResult = new JobSessionResult { Failure = JobSessionStartFailure.DeviceNotReady };
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeSelectedMediaTypeAsync(MediaType.FileTransferServer);

        Assert.That(harness.JobService.DeleteBackupsCalls, Is.Empty);
        Assert.That(configuration.MediumType, Is.EqualTo(MediaType.FileTransferServer));
        Assert.That(harness.ViewModel.SelectedMediaType, Is.EqualTo(MediaType.FileTransferServer));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ChangingTheLocalFolder_SavesAndShowsIt(bool move)
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        await ChangeFolderAsync(harness, move);

        Assert.That(configuration.BackupFolder, Is.EqualTo(@"E:\New"));
        Assert.That(harness.ViewModel.LocalDevicePath, Is.EqualTo(@"E:\New"));
        Assert.That(harness.PresentationService.MessageBoxCalls, Is.Zero);
    }

    [TestCase(BackupFolderChange.MoveBackups, 1, @"E:\New")]
    [TestCase(BackupFolderChange.UseFolder, 0, @"E:\New")]
    [TestCase(BackupFolderChange.None, 0, @"D:\Backups")]
    public async Task SelectingANewFolder_AppliesTheAnswerForTheExistingBackups(BackupFolderChange answer, int expectedMoves, string expectedFolder)
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.PresentationService.FolderChange = answer;
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeBackupFolderAsync(@"E:\New");

        Assert.That(harness.PresentationService.FolderQuestions, Is.EqualTo(new[] { (@"D:\Backups", @"E:\New") }));
        Assert.That(harness.SwitchStorageService.MoveCalls, Is.EqualTo(expectedMoves));
        Assert.That(configuration.BackupFolder, Is.EqualTo(expectedFolder));
    }

    [Test]
    public async Task SelectingTheFirstFolder_DoesNotAskAboutExistingBackups()
    {
        var configuration = CreateLocalConfiguration();
        configuration.BackupFolder = "";
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        await harness.ViewModel.ChangeBackupFolderAsync(@"E:\New");

        Assert.That(harness.PresentationService.FolderQuestions, Is.Empty);
        Assert.That(harness.SwitchStorageService.MoveCalls, Is.Zero);
        Assert.That(configuration.BackupFolder, Is.EqualTo(@"E:\New"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ChangingTheLocalFolder_WhileAJobIsRunning_ChangesNothingAndTellsTheUser(bool move)
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.SwitchStorageService.JobRunning = true;
        harness.ViewModel.OnNavigatedTo(null);

        await ChangeFolderAsync(harness, move);

        AssertFolderUnchanged(harness, configuration, "Settings_Target_JobRunning");
    }

    [Test]
    public async Task MovingTheBackups_WhenTheFolderIsNotEmpty_ChangesNothingAndTellsTheUser()
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.SwitchStorageService.MoveFailure = new TargetFolderNotEmptyException();
        harness.ViewModel.OnNavigatedTo(null);

        await ChangeFolderAsync(harness, move: true);

        AssertFolderUnchanged(harness, configuration, "Settings_Target_FolderNotEmpty");
    }

    [Test]
    public void EditingFtpFields_WhileAJobIsRunning_ResetsThePageAndTellsTheUserOnce()
    {
        var configuration = CreateFtpConfiguration();
        configuration.FtpAllowUntrustedCertificate = true;
        var harness = CreateHarness(configuration);
        harness.SwitchStorageService.JobRunning = true;
        harness.ViewModel.OnNavigatedTo(null);
        Assert.That(harness.PresentationService.MessageBoxCalls, Is.Zero, "Opening the page must not save anything.");

        var closeMessage = new TaskCompletionSource<ContentDialogResult>();
        harness.PresentationService.OpenMessage = closeMessage.Task;
        harness.ViewModel.FtpRemoteHost = "ftp.other.example";
        harness.ViewModel.FtpRemoteUser = "other-user";
        closeMessage.SetResult(ContentDialogResult.Primary);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.FtpHost, Is.EqualTo("ftp.stored.example"));
            Assert.That(configuration.FtpUser, Is.EqualTo("stored-user"));
            Assert.That(configuration.FtpAllowUntrustedCertificate, Is.True);
            Assert.That(harness.ViewModel.FtpRemoteHost, Is.EqualTo("ftp.stored.example"));
            Assert.That(harness.ViewModel.FtpRemoteUser, Is.EqualTo("stored-user"));
            Assert.That(harness.ViewModel.FtpRemoteAllowUntrustedCertificate, Is.True);
            Assert.That(harness.PresentationService.MessageBoxCalls, Is.EqualTo(1));
            Assert.That(harness.PresentationService.LastMessage, Is.EqualTo("Settings_Target_JobRunning".GetLocalizedOrKey()));
        });
    }

    [TestCase(MediaType.LocalDevice)]
    [TestCase(MediaType.FileTransferServer)]
    public void OnNavigatedFrom_WhenTargetChangedElsewhere_KeepsTheNewTarget(MediaType newType)
    {
        var configuration = newType == MediaType.LocalDevice ? CreateFtpConfiguration() : CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        if (newType == MediaType.LocalDevice)
        {
            MediaTargetApplier.ApplyLocalTarget(configuration, @"E:\New", "NEWVOL");
            harness.ViewModel.FtpRemoteHost = "ftp.edited.example";
        }
        else
        {
            MediaTargetApplier.ApplyFtpTarget(configuration, "ftp.new.example", "21", "new-user", "new-secret", "/new", "UTF-8", "3");
        }

        harness.ViewModel.OnNavigatedFrom();

        Assert.That(configuration.MediumType, Is.EqualTo(newType));
        Assert.That(configuration.BackupFolder, Is.EqualTo(newType == MediaType.LocalDevice ? @"E:\New" : ""));
        Assert.That(configuration.MediaVolumeSerial, Is.EqualTo(newType == MediaType.LocalDevice ? "NEWVOL" : ""));
        Assert.That(configuration.FtpHost, Is.EqualTo(newType == MediaType.LocalDevice ? "" : "ftp.new.example"));
    }

    [Test]
    public void OnNavigatedFrom_WhenLocalTargetChangedElsewhere_KeepsTheNewTarget()
    {
        var configuration = CreateLocalConfiguration();
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);
        MediaTargetApplier.ApplyLocalTarget(configuration, @"E:\New", "NEWVOL");

        harness.ViewModel.OnNavigatedFrom();

        Assert.That(configuration.BackupFolder, Is.EqualTo(@"E:\New"));
        Assert.That(configuration.MediaVolumeSerial, Is.EqualTo("NEWVOL"));
    }

    [Test]
    public void OnNavigatedFrom_WhenFtpTarget_ClearsLeftoverLocalPath()
    {
        var configuration = CreateFtpConfiguration();
        configuration.BackupFolder = @"D:\Leftover";
        configuration.MediaVolumeSerial = "ABCDEF12";
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);
        harness.ViewModel.OnNavigatedFrom();

        Assert.Multiple(() =>
        {
            Assert.That(configuration.MediumType, Is.EqualTo(MediaType.FileTransferServer));
            Assert.That(configuration.BackupFolder, Is.EqualTo(""));
            Assert.That(configuration.MediaVolumeSerial, Is.EqualTo(""));
            Assert.That(configuration.FtpHost, Is.EqualTo("ftp.stored.example"));
        });
    }

    [Test]
    public void MigratedWinFormsOffSentinel_LeavesLowDiskReminderDisabled()
    {
        var configuration = new FakeConfigurationManager { RemindSpace = "-1" };
        var harness = CreateHarness(configuration);

        harness.ViewModel.OnNavigatedTo(null);

        Assert.That(harness.ViewModel.EnableNotificationWhenDiskspaceLow, Is.False);
        Assert.That(harness.ViewModel.NotificationWhenDiskspaceLow, Is.GreaterThanOrEqualTo(0));
        Assert.That(configuration.RemindSpace, Is.EqualTo("-1"));
    }

    [Test]
    public void TurningOffLowDiskReminder_StoresWinFormsOffSentinel()
    {
        var configuration = new FakeConfigurationManager { RemindSpace = "10" };
        var harness = CreateHarness(configuration);

        harness.ViewModel.OnNavigatedTo(null);
        Assert.That(harness.ViewModel.EnableNotificationWhenDiskspaceLow, Is.True);

        harness.ViewModel.EnableNotificationWhenDiskspaceLow = false;

        Assert.That(configuration.RemindSpace, Is.EqualTo("-1"));
    }

    [TestCase("Q:\\Photos\0", "Settings_Sources_InvalidPath")]
    [TestCase("Q:\\", "Settings_Sources_DriveRootRisky")]
    [TestCase("Q:\\Elsewhere\\documents", "Settings_Sources_SameName")]
    public void AddingAnUnsuitableSourceFolderShowsWhyAndKeepsTheSources(string folder, string messageKey)
    {
        var configuration = new FakeConfigurationManager { SourceFolder = @"C:\Documents" };
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);

        Assert.That(harness.ViewModel.TryAddSourceFolderPath(folder), Is.False);

        Assert.That(harness.ViewModel.SourceValidationErrorMessage, Is.EqualTo(messageKey.GetLocalizedOrKey()));
        Assert.That(configuration.SourceFolder, Is.EqualTo(@"C:\Documents"));
    }

    [Test]
    public void AddingASourceFolderSavesItAndClearsTheMessage()
    {
        var configuration = new FakeConfigurationManager { SourceFolder = @"C:\Documents" };
        var harness = CreateHarness(configuration);
        harness.ViewModel.OnNavigatedTo(null);
        harness.ViewModel.TryAddSourceFolderPath(@"Q:\");

        Assert.That(harness.ViewModel.TryAddSourceFolderPath(@"Q:\Photos\"), Is.True);

        Assert.That(harness.ViewModel.SourceValidationErrorMessage, Is.Null);
        Assert.That(configuration.SourceFolder, Is.EqualTo(@"C:\Documents|Q:\Photos"));
    }

    [Test]
    public void OpeningSettings_KeepsOutdatedBackupReminder()
    {
        var configuration = new FakeConfigurationManager { RemindAfterDays = "7" };
        var harness = CreateHarness(configuration);

        harness.ViewModel.OnNavigatedTo(null);

        Assert.That(configuration.RemindAfterDays, Is.EqualTo("7"));
        Assert.That(harness.ViewModel.EnableNotificationWhenBackupOutdated, Is.True);
        Assert.That(harness.ViewModel.NotificationWhenBackupOutdated, Is.EqualTo(7));
    }

    [TestCase(TaskType.Auto, TaskType.Manual)]
    [TestCase(TaskType.Schedule, TaskType.Manual)]
    [TestCase(TaskType.Manual, TaskType.Auto)]
    [TestCase(TaskType.Manual, TaskType.Schedule)]
    [TestCase(TaskType.Auto, TaskType.Schedule)]
    public void ChangingTaskTypePersistsAndRefreshesAutomation(TaskType from, TaskType to)
    {
        var configuration = new FakeConfigurationManager { TaskType = from };
        var harness = CreateHarness(configuration);

        harness.ViewModel.TaskType = from;
        harness.ViewModel.TaskType = to;

        Assert.That(configuration.TaskType, Is.EqualTo(to));
        Assert.That(harness.OrchestrationService.RefreshCalls, Is.EqualTo(1));
    }

    [Test]
    public void LoadingTaskTypeDoesNotRefreshAutomation()
    {
        var configuration = new FakeConfigurationManager { TaskType = TaskType.Auto };
        var harness = CreateHarness(configuration);

        harness.ViewModel.TaskType = TaskType.Auto;

        Assert.That(configuration.TaskType, Is.EqualTo(TaskType.Auto));
        Assert.That(harness.OrchestrationService.RefreshCalls, Is.EqualTo(0));
    }

    private static Task ChangeFolderAsync(SettingsHarness harness, bool move)
    {
        return move
            ? harness.ViewModel.MoveExistingLocalBackupDataAsync(@"E:\New")
            : harness.ViewModel.UseLocalPathAsync(@"E:\New");
    }

    private static void AssertFolderUnchanged(SettingsHarness harness, FakeConfigurationManager configuration, string messageKey)
    {
        Assert.Multiple(() =>
        {
            Assert.That(configuration.BackupFolder, Is.EqualTo(@"D:\Backups"));
            Assert.That(configuration.MediaVolumeSerial, Is.EqualTo("ABCDEF12"));
            Assert.That(harness.ViewModel.LocalDevicePath, Is.EqualTo(@"D:\Backups"));
            Assert.That(harness.ViewModel.IsBackupTargetChangeEnabled, Is.True);
            Assert.That(harness.PresentationService.MessageBoxCalls, Is.EqualTo(1));
            Assert.That(harness.PresentationService.LastMessage, Is.EqualTo(messageKey.GetLocalizedOrKey()));
        });
    }

    private static void AssertMediaTypeUnchanged(SettingsHarness harness, FakeConfigurationManager configuration, string reason)
    {
        // Leaving the page must not save the rejected change later.
        harness.ViewModel.OnNavigatedFrom();

        Assert.Multiple(() =>
        {
            Assert.That(configuration.MediumType, Is.EqualTo(MediaType.LocalDevice));
            Assert.That(configuration.BackupFolder, Is.EqualTo(@"D:\Backups"));
            Assert.That(configuration.MediaVolumeSerial, Is.EqualTo("ABCDEF12"));
            Assert.That(harness.ViewModel.SelectedMediaType, Is.EqualTo(MediaType.LocalDevice));
            Assert.That(harness.PresentationService.MessageBoxCalls, Is.EqualTo(2));
            Assert.That(harness.PresentationService.LastMessage, Is.EqualTo(string.Format(
                "MsgBox_MediaType_NotChanged_Text".GetLocalizedOrKey(),
                ("MsgBox_MediaType_NotChanged_" + reason).GetLocalizedOrKey())));
        });
    }

    private static FakeConfigurationManager CreateLocalConfiguration() => new()
    {
        MediumType = MediaType.LocalDevice,
        BackupFolder = @"D:\Backups",
        MediaVolumeSerial = "ABCDEF12"
    };

    private static FakeConfigurationManager CreateFtpConfiguration() => new()
    {
        MediumType = MediaType.FileTransferServer,
        FtpHost = "ftp.stored.example",
        FtpPort = "21",
        FtpUser = "stored-user",
        FtpPass = "stored-secret",
        FtpFolder = "/stored",
        FtpCoding = "UTF8",
        FtpEncryptionMode = "3"
    };

    private static SettingsHarness CreateHarness(FakeConfigurationManager configuration)
    {
        var presentation = new SettingsPresentationService();
        var jobService = new SettingsJobService(configuration);
        var queryManager = new SettingsQueryManager();
        var orchestrationService = new SettingsOrchestrationService();
        var switchStorageService = new SettingsSwitchStorageService(configuration);
        var viewModel = new SettingsViewModel(
            configuration,
            presentation,
            jobService,
            queryManager,
            switchStorageService,
            orchestrationService,
            new SettingsStartupLaunchAdapter(),
            new SettingsUpdateService());

        return new SettingsHarness(viewModel, presentation, jobService, queryManager, orchestrationService, switchStorageService);
    }

    private sealed record SettingsHarness(
        SettingsViewModel ViewModel,
        SettingsPresentationService PresentationService,
        SettingsJobService JobService,
        SettingsQueryManager QueryManager,
        SettingsOrchestrationService OrchestrationService,
        SettingsSwitchStorageService SwitchStorageService);

    private sealed class SettingsPresentationService : FakePresentationService
    {
        public ContentDialogResult MessageBoxResult { get; set; } = ContentDialogResult.Primary;
        public Task<ContentDialogResult>? OpenMessage { get; set; }
        public int MessageBoxCalls { get; private set; }
        public string? LastMessage { get; private set; }
        public string? Password { get; set; }
        public BackupFolderChange FolderChange { get; set; }
        public List<(string Current, string New)> FolderQuestions { get; } = [];

        public override Task<BackupFolderChange> ShowChangeBackupFolderWindowAsync(string currentFolder, string newFolder)
        {
            FolderQuestions.Add((currentFolder, newFolder));
            return Task.FromResult(FolderChange);
        }

        public override Task<string?> RequestNewPasswordAsync() => Task.FromResult(Password);

        public override Task<ContentDialogResult> ShowMessageBoxAsync(string title, string content, IList<IUICommand>? commands, uint defaultCommandIndex = 0, uint cancelCommandIndex = 1, MessageSeverity severity = MessageSeverity.Information)
        {
            MessageBoxCalls++;
            LastMessage = content;
            return OpenMessage ?? Task.FromResult(MessageBoxResult);
        }
    }

    private sealed class SettingsJobService : FakeJobService
    {
        private readonly FakeConfigurationManager configuration;

        public SettingsJobService(FakeConfigurationManager configuration)
        {
            this.configuration = configuration;
        }

        public List<ActionType> CheckMediaCalls { get; } = [];
        public List<List<string>> DeleteBackupsCalls { get; } = [];
        public List<ActionType> RequestPasswordCalls { get; } = [];
        public int ModifyBackupCalls { get; private set; }
        public bool CheckMediaResult { get; set; } = true;
        public JobSessionResult DeleteBackupsResult { get; set; } = new() { Started = true };
        public Action? OnDeleteBackups { get; set; }
        public bool RequestPasswordResult { get; set; } = true;
        public bool ClearEncryptionOnModify { get; set; }

        public override Task<bool> CheckMediaAsync(ActionType action, bool silent = false)
        {
            CheckMediaCalls.Add(action);
            return Task.FromResult(CheckMediaResult);
        }

        public override Task<JobSessionResult> DeleteBackupsAsync(List<string> versions, bool statusDialog = true)
        {
            DeleteBackupsCalls.Add(versions);
            OnDeleteBackups?.Invoke();
            return Task.FromResult(DeleteBackupsResult);
        }

        public override Task<bool> RequestPassword(ActionType action)
        {
            RequestPasswordCalls.Add(action);
            return Task.FromResult(RequestPasswordResult);
        }

        public override Task ModifyBackupAsync(bool statusDialog = true)
        {
            ModifyBackupCalls++;
            if (ClearEncryptionOnModify)
            {
                configuration.Encrypt = 0;
                configuration.EncryptPassMD5 = "";
            }

            return Task.CompletedTask;
        }
    }

    private sealed class SettingsQueryManager : FakeQueryManager
    {
        public List<VersionDetails> Versions { get; set; } = [];

        public override Task<string> GetBackVersionWhereFileAsync(string startVersion, string searchString) => Task.FromResult("");
        public override Task<string> GetBackVersionWhereFilesInFolderAsync(string startVersion, string path) => Task.FromResult("");
        public override string GetFileNameFromDrive(FileTableRow file) => "";
        public override Task<(string, bool)> GetFileNameFromDriveAsync(int versionId, string fileName, string filePath, string password) => Task.FromResult(("", false));
        public override Task<FileDetails> GetFileDetailsAsync(string version, string fileName, string filePath) => Task.FromResult(new FileDetails());
        public override Task<string> GetFullRestoreFolderAsync(string folder, string version) => Task.FromResult("");
        public override Task<string> GetNextVersionWhereFileAsync(string startVersion, string searchString) => Task.FromResult("");
        public override Task<string> GetNextVersionWhereFilesInFolderAsync(string startVersion, string path) => Task.FromResult("");
        public override Task<int> GetNumberOfVersionsAsync() => Task.FromResult(Versions.Count);
        public override List<VersionDetails> GetVersions(bool desc = true) => Versions;
    }

    private sealed class SettingsSwitchStorageService(FakeConfigurationManager configuration) : ISwitchStorageService
    {
        public bool JobRunning { get; set; }
        public bool BackupsRemain { get; set; }
        public Exception? MoveFailure { get; set; }

        public bool LocalTargetContainsBackupData(string driveRoot) => false;
        public Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial, bool updateOldMedium) => Task.CompletedTask;
        public Task SwitchToUncAsync(SwitchStorageUncTarget unc, bool updateOldMedium) => Task.CompletedTask;
        public Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp, bool updateOldMedium) => Task.CompletedTask;

        public Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget)
        {
            if (JobRunning)
            {
                throw new TaskRunningException();
            }

            if (!BackupsRemain)
            {
                applyTarget(configuration);
            }

            return Task.FromResult(!BackupsRemain);
        }

        public Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget)
        {
            if (JobRunning)
            {
                return Task.FromException(new TaskRunningException());
            }

            applyTarget(configuration);
            return Task.CompletedTask;
        }

        public int MoveCalls { get; private set; }

        public Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget)
        {
            MoveCalls++;
            return MoveFailure != null ? Task.FromException(MoveFailure) : ChangeTargetAsync(applyTarget);
        }
    }

    private sealed class SettingsOrchestrationService : IOrchestrationService
    {
        public int RefreshCalls { get; private set; }

        public Task InitializeAsync() => Task.CompletedTask;
        public Task StartAsync(bool turnOn = false) => Task.CompletedTask;
        public Task StopAsync(bool turnOff = false) => Task.CompletedTask;

        public Task RefreshAutomationAsync()
        {
            RefreshCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class SettingsStartupLaunchAdapter : IStartupLaunchAdapter
    {
        public bool IsEnabled() => false;
        public bool TrySetEnabled(bool enabled) => true;
    }

    private sealed class SettingsUpdateService : IUpdateService
    {
        public Task InitializeAsync(Action onApplicationExitRequested) => Task.CompletedTask;
        public Task CheckAsync(bool notifyWhenUpToDate) => Task.CompletedTask;
        public Task MaybeCheckOnStartupAsync() => Task.CompletedTask;
        public Task<bool> GetAutoSearchEnabledAsync() => Task.FromResult(true);
        public Task SetAutoSearchEnabledAsync(bool enabled) => Task.CompletedTask;
        public Task<string> ResetUniqueUserIdAsync() => Task.FromResult("");
    }
}
