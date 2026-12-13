// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using AutoUpdaterDotNET;
using Brightbits.BSH.Engine.Database;
using BSH.Main.Properties;
using Serilog;

namespace Brightbits.BSH.Main;

public partial class frmMain
{
    private static readonly ILogger _logger = Log.ForContext<frmMain>();

    public frmMain()
    {
        InitializeComponent();
    }

    // Öffentliche Variablen
    public enum AvailableTabs
    {
        TabNothing = -1,
        TabConfiguration = 0,
        TabDoConfiguration = 1,
        TabOverview = 2
    }

    // Interne Variablen
    private IMainTabs _iMTCurrentTab;
    private AvailableTabs _aCurrentTab;
    private bool _closingForApplicationExit;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AvailableTabs CurrentTab
    {
        get
        {
            return _aCurrentTab;
        }

        set
        {
            try
            {
                if (_aCurrentTab == value)
                {
                    return;
                }

                _aCurrentTab = value;

                CloseCurrentTab();

                plMain.Controls.Clear();

                // Neues Tab laden
                switch (_aCurrentTab)
                {
                    case AvailableTabs.TabOverview:

                        _iMTCurrentTab = new ucOverview();
                        _iMTCurrentTab.UserControlInstance.Visible = false;
                        _iMTCurrentTab.Super = this;
                        _iMTCurrentTab.UserControlInstance.Dock = DockStyle.Fill;
                        plMain.Controls.Add((Control)_iMTCurrentTab);

                        // Home-Button anzeigen
                        picHome.Image = Resources.home_icon_48;
                        picHome.Tag = "home";
                        picHome.Cursor = Cursors.Default;
                        break;


                    case AvailableTabs.TabConfiguration:

                        _iMTCurrentTab = new ucConfig();
                        _iMTCurrentTab.UserControlInstance.Visible = false;
                        _iMTCurrentTab.Super = this;
                        _iMTCurrentTab.UserControlInstance.Dock = DockStyle.Fill;
                        plMain.Controls.Add((Control)_iMTCurrentTab);

                        // Zurück-Button anzeigen
                        picHome.Image = Resources.arrow_back_icon_48;
                        picHome.Tag = "config";
                        picHome.Cursor = Cursors.Hand;
                        break;


                    case AvailableTabs.TabDoConfiguration:

                        _iMTCurrentTab = new ucDoConfigure();
                        _iMTCurrentTab.UserControlInstance.Visible = false;
                        _iMTCurrentTab.Super = this;
                        _iMTCurrentTab.UserControlInstance.Dock = DockStyle.Fill;
                        plMain.Controls.Add((Control)_iMTCurrentTab);

                        // Home-Button anzeigen
                        picHome.Image = Resources.home_icon_48;
                        picHome.Tag = "home";
                        picHome.Cursor = Cursors.Default;
                        break;


                    case AvailableTabs.TabNothing:

                        return;
                }

                // Tab anzeigen
                _iMTCurrentTab.OpenTab();
                lblHeadTitle.Text = _iMTCurrentTab.Title;
            }
            catch (Exception ex)
            {
                // ignore error
                _logger.Error(ex, "An exception during the opening of the tab occured.");
            }
        }
    }

    private void CloseCurrentTab(bool restartBackupSystem = true)
    {
        var tab = _iMTCurrentTab;
        _iMTCurrentTab = null;
        if (tab == null)
        {
            return;
        }

        try
        {
            using var control = tab.UserControlInstance;
            if (!restartBackupSystem && tab is ucConfig configuration)
            {
                configuration.CloseTab(restartBackupSystem: false);
            }
            else
            {
                tab.CloseTab();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "An exception occurred while closing the tab.");
        }
    }

    internal void CloseForApplicationExit()
    {
        _closingForApplicationExit = true;
        try
        {
            Close();
        }
        finally
        {
            _closingForApplicationExit = false;
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        var applicationExiting = _closingForApplicationExit ||
            e.CloseReason is CloseReason.ApplicationExitCall or CloseReason.WindowsShutDown;
        CloseCurrentTab(restartBackupSystem: !applicationExiting);
        base.OnFormClosed(e);
    }

    private void frmMain_Load(object sender, EventArgs e)
    {
        // Tabs laden und entsprechendes Tab öffnen
        switch (StatusController.Current.SystemStatus)
        {
            case SystemStatus.ACTIVATED:
                CurrentTab = AvailableTabs.TabOverview;
                break;

            case SystemStatus.DEACTIVATED:
                CurrentTab = AvailableTabs.TabOverview;
                break;

            case SystemStatus.PAUSED_DUE_TO_BATTERY:
                CurrentTab = AvailableTabs.TabOverview;
                break;

            case SystemStatus.NOT_CONFIGURED:
                CurrentTab = AvailableTabs.TabDoConfiguration;
                break;
        }

        Show();

        // Mit Windows starten
        try
        {
            var keyValue = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run").GetValue("BackupServiceHome3Run");
            if (keyValue is object && !string.IsNullOrEmpty(keyValue.ToString()))
            {
                MitWindowsStartenToolStripMenuItem.Checked = true;
            }

            // Betaversionen herunterladen?
            BetaversionenÜberAktualiserungenHerunterladenToolStripMenuItem.Checked = Settings.Default.DownloadBeta;
            AutomatischNachAktualisierungenSuchenToolStripMenuItem.Checked = Settings.Default.AutoSearchUpdates;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "frmMain.frmMain_Load ignored an exception.");
        }
    }

    private void picHome_Click(object sender, EventArgs e)
    {
        if (picHome.Tag.ToString() == "config")
        {
            // Hauptseite anzeigen
            CurrentTab = AvailableTabs.TabOverview;
        }
    }

    private void picHelp_Click(object sender, EventArgs e)
    {
        BetaversionenÜberAktualiserungenHerunterladenToolStripMenuItem.Visible = (ModifierKeys & Keys.Control) == Keys.Control;
        cmsHelp.Show(picHelp, new Point((int)Math.Round(-cmsHelp.Width / 2d + picHelp.Width / 2d), picHelp.Height));
    }

    private void MitWindowsStartenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        try
        {
            if (MitWindowsStartenToolStripMenuItem.Checked)
            {
                // Ausschalten
                Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true).DeleteValue("BackupServiceHome3Run");
                MitWindowsStartenToolStripMenuItem.Checked = false;
            }
            else
            {
                // Aktivieren
                Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true).SetValue("BackupServiceHome3Run", "\"" + Application.ExecutablePath + "\" -delayedstart");
                MitWindowsStartenToolStripMenuItem.Checked = true;
            }
        }
        catch
        {
            MessageBox.Show(Resources.DLG_MAIN_MSG_ACCESS_DENIED_TEXT, Resources.DLG_MAIN_MSG_ACCESS_DENIED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
    }

    private void AufAktualisierungenPrüfenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Settings.Default.DownloadBeta)
        {
            AutoUpdater.Start("https://updates.brightbits.de/backup_service_home/v3/auto_updater_beta.xml");
        }
        else
        {
            AutoUpdater.Start("https://updates.brightbits.de/backup_service_home/v3/auto_updater.xml");
        }
    }

    private async void ZurücksetzenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (MessageBox.Show(Resources.DLG_MAIN_MSG_RESET_TEXT, Resources.DLG_MAIN_MSG_RESET_TITLE, MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
        {
            // Gesamte Konfiguration zurücksetzen
            CurrentTab = AvailableTabs.TabNothing;
            BackupLogic.StopSystem();
            DbClientFactory.ClosePool();

            System.IO.File.Delete(BackupLogic.DatabaseFile);

            await BackupLogic.StartupAsync();
            CurrentTab = AvailableTabs.TabDoConfiguration;
        }
    }

    private void ÜberBackupServiceHome3ToolStripMenuItem_Click(object sender, EventArgs e)
    {
        PresentationController.ShowAboutWindow(this);
    }

    private void BackupServiceHome3BeendenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        AppLifecycle.Exit();
    }

    private void HilfeUndSupportToolStripMenuItem_Click(object sender, EventArgs e)
    {
        try
        {
            var url = "https://www.brightbits.de/?pk_campaign=software_link&pk_kwd=menu_help&pk_source=bsh-3";
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "frmMain.HilfeUndSupportToolStripMenuItem_Click ignored an exception.");
        }
    }

    private void BetaversionenÜberAktualiserungenHerunterladenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Settings.Default.DownloadBeta = BetaversionenÜberAktualiserungenHerunterladenToolStripMenuItem.Checked;
        Settings.Default.Save();
    }

    private void GespeichertesKennwortLöschenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Settings.Default.BackupPwd = "";
        Settings.Default.Save();
    }

    private void AutomatischNachAktualisierungenSuchenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        AutomatischNachAktualisierungenSuchenToolStripMenuItem.Checked = !AutomatischNachAktualisierungenSuchenToolStripMenuItem.Checked;
        Settings.Default.AutoSearchUpdates = AutomatischNachAktualisierungenSuchenToolStripMenuItem.Checked;
        Settings.Default.Save();
    }

    private void lblExtras_Click(object sender, EventArgs e)
    {
        picHelp_Click(sender, e);
    }

    private void EreignisprotokollAnzeigenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        try
        {
            var d = DateTime.Now.ToString("yyyyMMdd");
            var logFile = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\\Alexosoft\\Backup Service Home 3\\log" + d + ".txt";
            Process.Start(new ProcessStartInfo(logFile) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "frmMain.EreignisprotokollAnzeigenToolStripMenuItem_Click ignored an exception.");
        }
    }

    private void btnResetUserId_Click(object sender, EventArgs e)
    {
        Settings.Default.UniqueUserId = Guid.NewGuid().ToString();
        Settings.Default.Save();
    }
}
