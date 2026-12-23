// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Main;
using BSH.Test.Fakes;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

[Apartment(ApartmentState.STA)]
public class LegacyMainWindowTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void ClosingWindowSavesConfigurationEdits(bool exitingApplication)
    {
        var configurationProperty = typeof(BackupLogic).GetProperty(nameof(BackupLogic.ConfigurationManager));
        var previousConfiguration = BackupLogic.ConfigurationManager;
        var backupServiceProperty = typeof(BackupLogic).GetProperty(nameof(BackupLogic.BackupService));
        var previousBackupService = BackupLogic.BackupService;
        var status = StatusController.Current;
        var previousStatus = status.SystemStatus;
        var previousJobState = status.JobState;
        var configuration = new FakeConfigurationManager
        {
            DbStatus = "1",
            MediumType = MediaType.FileTransferServer,
            RemindSpace = "-1"
        };
        configurationProperty.SetValue(null, configuration);

        // Closing waits for the real service, so this also shows that saving does not block the window.
        var dbClientFactory = new DbClientFactory();
        backupServiceProperty.SetValue(null, new BackupService(
            configuration,
            new FakeQueryManager(),
            dbClientFactory,
            new StorageFactory(configuration),
            new VssClientMock(),
            new FileCollectorServiceFactoryMock([], []),
            new VersionQueryRepository(),
            new BackupMutationRepository(dbClientFactory)));
        status.SystemStatus = SystemStatus.ACTIVATED;
        status.JobState = JobState.NOT_STARTED;

        try
        {
            using var window = new frmMain { CurrentTab = frmMain.AvailableTabs.TabNothing };
            window.CurrentTab = frmMain.AvailableTabs.TabConfiguration;
            var ftpHost = (TextBox)window.Controls.Find("txtFTPServer", true).Single();
            ftpHost.Text = "backup.example";

            // Close sends the normal WinForms closing event when the window has a handle.
            _ = window.Handle;
            if (exitingApplication)
            {
                window.CloseForApplicationExit();
            }
            else
            {
                window.Close();
            }

            Assert.That(configuration.FtpHost, Is.EqualTo("backup.example"));
            Assert.That(status.SystemStatus, Is.EqualTo(exitingApplication ? SystemStatus.ACTIVATED : SystemStatus.DEACTIVATED));
        }
        finally
        {
            configurationProperty.SetValue(null, previousConfiguration);
            backupServiceProperty.SetValue(null, previousBackupService);
            status.SystemStatus = previousStatus;
            status.JobState = previousJobState;
        }
    }

    [Test]
    public void LeavingEmptyTabDoesNotClosePreviousTabAgain()
    {
        using var window = new frmMain();
        using var tab = new CountingTab();
        typeof(frmMain).GetField("_iMTCurrentTab", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(window, tab);

        window.CurrentTab = frmMain.AvailableTabs.TabNothing;
        window.CurrentTab = frmMain.AvailableTabs.TabDoConfiguration;

        Assert.That(tab.CloseCount, Is.EqualTo(1));
        Assert.That(tab.IsDisposed, Is.True);
    }

    private sealed class CountingTab : UserControl, IMainTabs
    {
        public int CloseCount { get; private set; }
        public string Title => "Test tab";
        public UserControl UserControlInstance => this;
        frmMain IMainTabs.Super
        {
            set { }
        }

        public void CloseTab() => CloseCount++;

        public void OpenTab()
        {
        }
    }
}
