// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Main;
using BSH.Test.Fakes;
using NUnit.Framework;
using Resources = BSH.Main.Properties.Resources;

namespace BSH.Test;

/// <summary>
/// Covers the warnings that the classic app shows when it starts.
/// </summary>
public class LegacyStartWarningTests
{
    // Windows cuts off longer balloon texts.
    private const int MaxBalloonTextLength = 255;

    [Test]
    [Apartment(ApartmentState.STA)]
    [NonParallelizable]
    public void InterruptedBackupDoesNotHoldUpTheStart()
    {
        var configurationProperty = typeof(BackupLogic).GetProperty(nameof(BackupLogic.ConfigurationManager));
        var previousConfiguration = BackupLogic.ConfigurationManager;
        var notificationField = typeof(NotificationController).GetField("_notificationService", BindingFlags.Static | BindingFlags.NonPublic);
        var previousNotification = notificationField.GetValue(null);
        var status = StatusController.Current;
        var previousStatus = status.SystemStatus;
        var previousJobState = status.JobState;
        var configuration = new FakeConfigurationManager
        {
            DbStatus = "0",
            TaskType = TaskType.Manual,
            DeativateAutoBackupsWhenAkku = "0",
            RemindSpace = "-1",
            RemindAfterDays = "",
            LastVersionDate = "01-12-2026 10-00-00"
        };

        notificationField.SetValue(null, null);
        var notification = NotificationController.Current;
        try
        {
            notification.InitializeSystemTrayIcon();
            configurationProperty.SetValue(null, configuration);
            status.SystemStatus = SystemStatus.DEACTIVATED;
            status.JobState = JobState.NOT_STARTED;

            var start = BackupLogic.StartSystemAsync();

            Assert.That(start.Status, Is.EqualTo(TaskStatus.RanToCompletion));
            Assert.That(status.SystemStatus, Is.EqualTo(SystemStatus.ACTIVATED));
            Assert.That(configuration.LastVersionDate, Is.Empty);
        }
        finally
        {
            status.RemoveObserver(notification);
            const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            using (var tray = (NotifyIcon)typeof(NotificationController).GetField("systemTrayIcon", instanceFields).GetValue(notification))
            {
                tray?.ContextMenuStrip?.Dispose();
            }

            notificationField.SetValue(null, previousNotification);
            configurationProperty.SetValue(null, previousConfiguration);
            status.SystemStatus = previousStatus;
            status.JobState = previousJobState;
        }
    }

    [TestCase("de")]
    [TestCase("en")]
    public void BothWarningsFitIntoOneBalloon(string language)
    {
        var previousCulture = Resources.Culture;
        try
        {
            Resources.Culture = CultureInfo.GetCultureInfo(language);

            var warning = BackupLogic.GetStartWarning(interrupted: true, freeSpaceLow: true);

            Assert.That(warning?.Title, Is.EqualTo(Resources.INFO_BACKUP_INTERRUPTED_TITLE));
            Assert.That(warning?.Text, Does.Contain(Resources.INFO_BACKUP_INTERRUPTED_TEXT).And.Contain(Resources.INFO_NO_DISKSPACE_LEFT_TEXT));
            Assert.That(warning?.Text, Has.Length.LessThanOrEqualTo(MaxBalloonTextLength));
        }
        finally
        {
            Resources.Culture = previousCulture;
        }
    }

    [Test]
    public void EachWarningIsShownOnItsOwn()
    {
        Assert.That(BackupLogic.GetStartWarning(interrupted: true, freeSpaceLow: false)?.Text, Is.EqualTo(Resources.INFO_BACKUP_INTERRUPTED_TEXT));
        Assert.That(BackupLogic.GetStartWarning(interrupted: false, freeSpaceLow: true)?.Text, Is.EqualTo(Resources.INFO_NO_DISKSPACE_LEFT_TEXT));
        Assert.That(BackupLogic.GetStartWarning(interrupted: false, freeSpaceLow: false), Is.Null);
    }
}
