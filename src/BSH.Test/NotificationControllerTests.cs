// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Main;
using NUnit.Framework;
using Resources = BSH.Main.Properties.Resources;

namespace BSH.Test;

/// <summary>
/// Covers WinForms tray status updates.
/// </summary>
public class NotificationControllerTests
{
    [Test]
    public void ReportSystemStatusWithoutTrayIconDoesNotThrow()
    {
        Assert.DoesNotThrow(() => NotificationController.Current.ReportSystemStatus(SystemStatus.ACTIVATED));
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void BatteryPauseUpdatesTrayAndKeepsManualBackupAvailable()
    {
        var controller = (NotificationController)Activator.CreateInstance(typeof(NotificationController), nonPublic: true);
        var status = StatusController.Current;
        var previousStatus = status.SystemStatus;
        try
        {
            controller.InitializeSystemTrayIcon();
            const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            using var tray = (NotifyIcon)typeof(NotificationController).GetField("systemTrayIcon", instanceFields).GetValue(controller);
            using var menu = tray.ContextMenuStrip;

            status.SetSystemStatus(SystemStatus.ACTIVATED);
            status.SetSystemStatus(SystemStatus.PAUSED_DUE_TO_BATTERY);

            Assert.That(GetIconBytes(tray.Icon), Is.EqualTo(GetIconBytes(Resources.status_red)));
            Assert.That(menu.Items["mnuBrowser"].Font.Bold, Is.True);
            Assert.That(menu.Items["mnuConfigure"].Font.Bold, Is.False);
            Assert.That(menu.Items["mnuStartBackup"].Enabled, Is.True);
            Assert.That(menu.Items["mnuStartBackupOptions"].Enabled, Is.True);

            status.SetSystemStatus(SystemStatus.ACTIVATED);

            Assert.That(GetIconBytes(tray.Icon), Is.EqualTo(GetIconBytes(Resources.AppIco)));
        }
        finally
        {
            status.RemoveObserver(controller);
            status.SystemStatus = previousStatus;
        }
    }

    private static byte[] GetIconBytes(Icon icon)
    {
        using var stream = new MemoryStream();
        icon.Save(stream);
        return stream.ToArray();
    }
}
