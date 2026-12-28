// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BSH.Main.Dialogs.SubDialogs;

namespace Brightbits.BSH.Main;

/// <summary>
/// The PresentationController is responsible for handling all window and user interface
/// activities (e.g., show and hide windows).
/// </summary>
public class PresentationController
{
    private static PresentationController _presentationController;

    public static PresentationController Current
    {
        get
        {
            if (_presentationController == null)
            {
                _presentationController = new PresentationController();
            }

            return _presentationController;
        }
    }

    private frmStatusBackup statusWindow;

    public void ShowStatusWindow()
    {
        if (statusWindow != null)
        {
            if (!statusWindow.IsDisposed)
            {
                return;
            }

            statusWindow.Dispose();
        }

        statusWindow = new frmStatusBackup();
        statusWindow.Show();
        StatusController.Current.AddObserver(statusWindow);
    }

    public void CloseStatusWindow()
    {
        if (statusWindow == null)
        {
            return;
        }

        StatusController.Current.RemoveObserver(statusWindow);
        statusWindow.Close();
        statusWindow.Dispose();
        statusWindow = null;
    }

    private frmMain mainWindow;

    public void ShowMainWindow()
    {
        if (mainWindow != null)
        {
            if (!mainWindow.IsDisposed)
            {
                return;
            }

            mainWindow.Dispose();
        }

        mainWindow = new frmMain();
        mainWindow.Show();
    }

    public void CloseMainWindow()
    {
        mainWindow?.CloseForApplicationExit();
        mainWindow = null;
    }

    private frmBrowser browserWindow;

    public void ShowBackupBrowserWindow()
    {
        if (browserWindow != null)
        {
            if (!browserWindow.IsDisposed)
            {
                return;
            }

            browserWindow.Dispose();
        }

        browserWindow = new frmBrowser();
        browserWindow.Show();
    }

    public void CloseBackupBrowserWindow()
    {
        if (browserWindow == null)
        {
            return;
        }

        browserWindow.Close();
        browserWindow.Dispose();
        browserWindow = null;
    }


    public static void ShowAboutWindow(IWin32Window owner)
    {
        using var aboutWindow = new frmAbout();
        aboutWindow.ShowDialog(owner);
    }

    public (string password, bool persist) RequestPassword()
    {
        using (var passwordWindow = new frmPassword())
        {
            if (passwordWindow.ShowDialog() == DialogResult.OK)
            {
                return (passwordWindow.txtPassword.Text, passwordWindow.chkSavePwd.Checked);
            }
        }

        return (null, false);
    }

    /// <summary>
    /// Asks for a password that encrypts the backups from now on. Returns null if the user cancels.
    /// </summary>
    public static string RequestNewPassword()
    {
        using var passwordWindow = new frmPassword(isNewPassword: true);
        return passwordWindow.ShowDialog() == DialogResult.OK ? passwordWindow.txtPassword.Text : null;
    }

    public static void ShowErrorInsufficientDiskSpace()
    {
        using var errorWindow = new frmErrorInsufficientDiskSpace();
        errorWindow.ShowDialog();
    }

    public static async Task ShowCreateBackupWindow()
    {
        using var dlgCreateBackup = new frmCreateBackup();
        if (dlgCreateBackup.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        // retrieve sources
        var sources = string.Join("|", dlgCreateBackup.clstSources.CheckedItems.Cast<string>());
        if (string.IsNullOrEmpty(sources))
        {
            return;
        }

        // start backup
        await BackupLogic.BackupController.CreateBackupAsync(dlgCreateBackup.txtTitle.Text, dlgCreateBackup.txtDescription.Text, true, dlgCreateBackup.cbFullBackup.Checked, dlgCreateBackup.chkShutdownPC.Checked, sourceFolders: sources);
    }
}