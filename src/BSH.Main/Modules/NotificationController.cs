// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using BSH.Main.Properties;
using Serilog;

namespace Brightbits.BSH.Main;

/// <summary>
/// The NotificationController is responsible for maintaining the global status of all backup
/// jobs in the application. It maintains the taskbar tray icon and its status.
/// </summary>
public class NotificationController : IStatusReport
{
    private static NotificationController _notificationService;

    private NotifyIcon systemTrayIcon;

    private ContextMenuStrip systemTrayIconContextMenu;

    public static NotificationController Current
    {
        get
        {
            _notificationService ??= new NotificationController();

            return _notificationService;
        }
    }

    /// <summary>
    /// Marshals calls onto the UI thread that owns the tray icon. Null until
    /// <see cref="InitializeSystemTrayIcon"/> has run.
    /// </summary>
    public ISynchronizeInvoke UiInvoker => systemTrayIconContextMenu;

    private NotificationController()
    {
        StatusController.Current.AddObserver(this);
    }

    public void InitializeSystemTrayIcon()
    {
        systemTrayIcon = new NotifyIcon
        {
            Text = Program.APP_TITLE,
            Icon = global::BSH.Main.Properties.Resources.AppIco,
            Visible = true
        };
        systemTrayIcon.DoubleClick += eventMainContextClick;

        InitializeSystemTrayIconMenu();
        systemTrayIcon.ContextMenuStrip = systemTrayIconContextMenu;

        // Status callbacks use Invoke and may arrive before the menu is opened.
        _ = systemTrayIconContextMenu.Handle;
    }

    private void InitializeSystemTrayIconMenu()
    {
        systemTrayIconContextMenu = new ContextMenuStrip
        {
            RenderMode = ToolStripRenderMode.System
        };

        ToolStripItem newEntry;
        newEntry = systemTrayIconContextMenu.Items.Add(Resources.CONTEXT_MENU_STATUS_WINDOW);
        newEntry.Name = "mnuConfigure";
        newEntry.Font = new Font(newEntry.Font, FontStyle.Bold);
        newEntry.Click += eventMainContextConfiguration;

        newEntry = systemTrayIconContextMenu.Items.Add(Resources.CONTEXT_MENU_BACKUP_BROWSER_WINDOW);
        newEntry.Name = "mnuBrowser";
        newEntry.Click += eventMainContextBrowser;

        systemTrayIconContextMenu.Items.Add("-");

        newEntry = systemTrayIconContextMenu.Items.Add(Resources.CONTEXT_MENU_BACKUP_START);
        newEntry.Name = "mnuStartBackup";
        newEntry.Click += eventMainContextStartBackup;

        newEntry = systemTrayIconContextMenu.Items.Add(Resources.CONTEXT_MENU_BACKUP_START_OPTIONS);
        newEntry.Name = "mnuStartBackupOptions";
        newEntry.Click += eventMainContextStartBackupOptions;

        systemTrayIconContextMenu.Items.Add("-");

        newEntry = systemTrayIconContextMenu.Items.Add(Resources.CONTEXT_MENU_CLOSE_APP);
        newEntry.Name = "mnuExit";
        newEntry.Click += eventMainContextExit;
    }

    public void Shutdown()
    {
        systemTrayIcon.Visible = false;
    }

    /// <param name="timeout">Specifies the timeout for the tray icon balloon in milliseconds.</param>
    public void ShowIconBalloon(int timeout, string title, string text, ToolTipIcon icon)
    {
        systemTrayIcon.ShowBalloonTip(timeout, title, text, icon);
    }

    private void eventMainContextConfiguration(object sender, EventArgs e)
    {
        PresentationController.Current.ShowMainWindow();
    }

    private void eventMainContextBrowser(object sender, EventArgs e)
    {
        PresentationController.Current.ShowBackupBrowserWindow();
    }

    private async void eventMainContextStartBackup(object sender, EventArgs e)
    {
        await BackupLogic.BackupController.CreateBackupAsync(Resources.BACKUP_TITLE_MANUAL, "", true);
    }

    private async void eventMainContextStartBackupOptions(object sender, EventArgs e)
    {
        await PresentationController.ShowCreateBackupWindow();
    }

    private void eventMainContextClick(object sender, EventArgs e)
    {
        try
        {
            if (StatusController.Current.SystemStatus == SystemStatus.ACTIVATED && StatusController.Current.JobState != JobState.RUNNING && StatusController.Current.JobState != JobState.ERROR)
            {
                PresentationController.Current.ShowBackupBrowserWindow();
            }
            else
            {
                PresentationController.Current.ShowMainWindow();
            }
        }
        catch
        {
            PresentationController.Current.ShowBackupBrowserWindow();
        }
    }

    private void eventMainContextExit(object sender, EventArgs e)
    {
        AppLifecycle.Exit();
    }

    public void ReportAction(ActionType action, bool silent)
    {
        // not used
    }

    public void ReportState(JobState jobState)
    {
        try
        {
            systemTrayIconContextMenu.Invoke(new Action(() => ReportState_Safe(jobState)));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "NotificationController.ReportState ignored an exception.");
        }
    }

    private void ReportState_Safe(JobState jobState)
    {
        switch (jobState)
        {
            case JobState.RUNNING:
                systemTrayIcon.Icon = global::BSH.Main.Properties.Resources.status_refresh;

                SetDefault(systemTrayIconContextMenu.Items["mnuBrowser"], false);
                SetDefault(systemTrayIconContextMenu.Items["mnuConfigure"], true);

                systemTrayIconContextMenu.Items["mnuStartBackup"].Enabled = false;
                systemTrayIconContextMenu.Items["mnuStartBackupOptions"].Enabled = false;

                break;

            case JobState.ERROR:
                systemTrayIcon.Icon = global::BSH.Main.Properties.Resources.status_red;

                SetDefault(systemTrayIconContextMenu.Items["mnuBrowser"], false);
                SetDefault(systemTrayIconContextMenu.Items["mnuConfigure"], true);

                systemTrayIconContextMenu.Items["mnuStartBackup"].Enabled = true;
                systemTrayIconContextMenu.Items["mnuStartBackupOptions"].Enabled = true;

                break;

            case JobState.FINISHED:
            case JobState.CANCELED:
                ReportSystemStatus_Safe(StatusController.Current.SystemStatus);
                break;
        }
    }

    private static void SetDefault(ToolStripItem item, bool value)
    {
        if (value)
        {
            item.Font = new Font(item.Font, FontStyle.Bold);
        }
        else
        {
            item.Font = new Font(item.Font, FontStyle.Regular);
        }
    }

    public void ReportStatus(string title, string text)
    {
        // not used
    }

    public void ReportProgress(int total, int current)
    {
        // not used
    }

    public void ReportFileProgress(string file)
    {
        // not used
    }

    public void ReportSystemStatus(SystemStatus systemStatus)
    {
        // SynchronizationContext.Current is null on thread-pool threads (scheduler/power
        // callbacks), so marshal via the tray control like ReportState does.
        try
        {
            systemTrayIconContextMenu.Invoke(new Action(() => ReportSystemStatus_Safe(systemStatus)));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "NotificationController.ReportSystemStatus ignored an exception.");
        }
    }

    public void ReportSystemStatus_Safe(SystemStatus systemStatus)
    {
        switch (systemStatus)
        {
            case SystemStatus.ACTIVATED:
            case SystemStatus.PAUSED_DUE_TO_BATTERY:
                systemTrayIcon.Icon = systemStatus == SystemStatus.ACTIVATED ? Resources.AppIco : Resources.status_red;
                SetDefault(systemTrayIconContextMenu.Items["mnuConfigure"], false);
                SetDefault(systemTrayIconContextMenu.Items["mnuBrowser"], true);
                systemTrayIconContextMenu.Items["mnuStartBackup"].Enabled = true;
                systemTrayIconContextMenu.Items["mnuStartBackupOptions"].Enabled = true;

                break;

            case SystemStatus.NOT_CONFIGURED:
                ShowIconBalloon(5000, Resources.INFO_BSH_NOT_CONFIGURED_TITLE, Resources.INFO_BSH_NOT_CONFIGURED_TEXT, ToolTipIcon.Info);

                systemTrayIcon.Icon = Resources.status_red;

                SetDefault(systemTrayIconContextMenu.Items["mnuBrowser"], false);
                SetDefault(systemTrayIconContextMenu.Items["mnuConfigure"], true);

                systemTrayIconContextMenu.Items["mnuStartBackup"].Enabled = false;
                systemTrayIconContextMenu.Items["mnuStartBackupOptions"].Enabled = false;

                break;

            case SystemStatus.DEACTIVATED:
                systemTrayIcon.Icon = Resources.status_red;

                SetDefault(systemTrayIconContextMenu.Items["mnuBrowser"], false);
                SetDefault(systemTrayIconContextMenu.Items["mnuConfigure"], true);

                systemTrayIconContextMenu.Items["mnuStartBackup"].Enabled = true;
                systemTrayIconContextMenu.Items["mnuStartBackupOptions"].Enabled = true;

                break;
        }
    }
}
