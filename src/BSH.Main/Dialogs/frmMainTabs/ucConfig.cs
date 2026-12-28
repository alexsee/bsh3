// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.Controls.UI;
using BSH.Main.Properties;
using Serilog;

namespace Brightbits.BSH.Main;

public partial class ucConfig : IMainTabs
{
    private bool save = true;

    private string selectedFolderCache = "";

    public ucConfig()
    {
        InitializeComponent();
        txtFTPServer.TextChanged += (_, _) => chkFtpAllowUntrustedCertificate.Checked = false;
        txtFTPPort.TextChanged += (_, _) => chkFtpAllowUntrustedCertificate.Checked = false;
    }

    #region  Implementation of IMainTabs 

    public void CloseTab()
    {
        CloseTab(restartBackupSystem: true);
    }

    internal void CloseTab(bool restartBackupSystem)
    {
        // hide tabs
        Visible = false;
        if (!save)
        {
            return;
        }

        StoreSettingsAsync(restartBackupSystem).Wait();
    }

    public void OpenTab()
    {
        // Tab anzeigen
        Visible = true;

        LoadSettings();
    }

    public UserControl UserControlInstance
    {
        get
        {
            return this;
        }
    }

    public string Title
    {
        get
        {
            return Resources.DLG_UC_CONFIG_TITLE;
        }
    }

    private frmMain SuperBase;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public frmMain Super
    {
        set
        {
            SuperBase = value;
        }
    }

    #endregion

    private async Task StoreSettingsAsync(bool restartBackupSystem)
    {
        // A running job must not change its target. Another job can start until the change begins.
        var configurationManager = BackupLogic.ConfigurationManager;
        var targetSaved = false;
        while (!targetSaved)
        {
            WaitForRunningTask();
            try
            {
                await BackupLogic.BackupService.ChangeTargetAsync(ApplyTargetCredentials);
                targetSaved = true;
            }
            catch (TaskRunningException)
            {
                Application.DoEvents();
            }
        }

        // backup mode
        if (rbFAB.Checked)
        {
            configurationManager.TaskType = TaskType.Auto;
        }
        else if (rbTSB.Checked)
        {
            configurationManager.TaskType = TaskType.Schedule;
        }
        else
        {
            configurationManager.TaskType = TaskType.Manual;
        }

        // compression / encryption
        configurationManager.Compression = rdCompress.Checked ? 1 : 0;

        // free space
        configurationManager.RemindSpace = chkRemindSpace.Checked ? ((int)txtRemindSpace.Value).ToString() : "-1";

        // shutdown, if battery powered
        configurationManager.DeativateAutoBackupsWhenAkku = chkDeactivateAutoBackupsWhenAkku.Checked ? "1" : "0";

        // cancel, if media is available
        configurationManager.Medium = chkAbortWhenNotAvailable.Checked ? "1" : "0";

        configurationManager.ShowLocalizedPath = chkShowLocalized.Checked ? "1" : "0";

        configurationManager.DoPastBackups = chkDoPastBackups.Checked ? "1" : "0";

        configurationManager.InfoBackupDone = chkInfoBackupDone.Checked ? "1" : "0";

        configurationManager.ShowWaitOnMediaAutoBackups = chkWaitOnMediaInteractive.Checked ? "1" : "0";

        // compression exclusion
        if (lstExcludeCompress.Items.Count == 0)
        {
            configurationManager.ExcludeCompression = "";
        }
        else
        {
            var excludeCompression = string.Join("|", lstExcludeCompress.Items.Cast<object>().Select(x => lstExcludeCompress.GetItemText(x)));
            configurationManager.ExcludeCompression = excludeCompression;
        }

        // compression factor
        configurationManager.RemindAfterDays = chkRemind.Checked ? ((int)nudRemind.Value).ToString() : "";

        if (restartBackupSystem)
        {
            BackupLogic.StopSystem();
            await BackupLogic.StartSystemAsync();
        }
    }

    /// <summary>
    /// Shows a status window until no task is running.
    /// </summary>
    private void WaitForRunningTask()
    {
        if (!StatusController.Current.IsTaskRunning())
        {
            return;
        }

        using var dlgShortStatus = new frmShortStatus();
        Enabled = false;
        dlgShortStatus.lblStatus.Text = Resources.DLG_UC_CONFIG_STATUS_WAIT_FOR_FINISH_TEXT;
        dlgShortStatus.Show(SuperBase);

        while (StatusController.Current.IsTaskRunning())
        {
            Application.DoEvents();
        }

        dlgShortStatus.Hide();
        Enabled = true;
    }

    /// <summary>
    /// Saves the FTP and network fields. The media type and the folder are saved when the user changes them.
    /// The page could still show an old folder here.
    /// </summary>
    private void ApplyTargetCredentials(IConfigurationManager configurationManager)
    {
        if (configurationManager.MediumType == MediaType.FileTransferServer)
        {
            ApplyMediaType(configurationManager, 1);
        }
        else if (MediaTargetApplier.IsUncPath(configurationManager.BackupFolder))
        {
            ApplyFolder(configurationManager, configurationManager.BackupFolder);
        }
    }

    private void ApplyMediaType(IConfigurationManager configurationManager, int mediaIndex)
    {
        if (mediaIndex == 1)
        {
            MediaTargetApplier.ApplyFtpTarget(
                configurationManager,
                txtFTPServer.Text,
                txtFTPPort.Text,
                txtFTPUsername.Text,
                txtFTPPassword.Text,
                FtpStorage.GetFtpPath(txtFTPPath.Text),
                cboFtpEncoding.SelectedItem?.ToString() ?? configurationManager.FtpCoding,
                encryptionMode: chkFtpEncryption.Checked ? "0" : "3",
                allowUntrustedCertificate: chkFtpAllowUntrustedCertificate.Checked);
        }
        else if (string.IsNullOrWhiteSpace(txtBackupPath.Text))
        {
            // After a change from FTP, the user still has to select the folder.
            MediaTargetApplier.ApplyEmptyLocalTarget(configurationManager);
        }
        else
        {
            ApplyFolder(configurationManager, txtBackupPath.Text);
        }
    }

    private void ApplyFolder(IConfigurationManager configurationManager, string folder)
    {
        MediaTargetApplier.ApplyFolderTarget(configurationManager, folder, txtUNCUsername.Text, txtUNCPassword.Text);
    }

    private void LoadSettings()
    {
        lvSource.Items.Clear();

        // load sources
        if (!string.IsNullOrEmpty(BackupLogic.ConfigurationManager.SourceFolder))
        {
            var sources = BackupLogic.ConfigurationManager.SourceFolder.Split('|');
            foreach (var entry in sources)
            {
                lvSource.Items.Add(entry, 0);
            }
        }

        // load backup storage
        ShowMediaType(BackupLogic.ConfigurationManager.MediumType == MediaType.FileTransferServer ? 1 : 0);

        var configurationManager = BackupLogic.ConfigurationManager;
        txtFTPServer.Text = configurationManager.FtpHost;
        txtFTPPort.Text = string.IsNullOrEmpty(configurationManager.FtpPort) ? "21" : configurationManager.FtpPort;
        txtFTPUsername.Text = configurationManager.FtpUser;
        txtFTPPassword.Text = configurationManager.FtpPass;
        txtFTPPath.Text = configurationManager.FtpFolder;
        cboFtpEncoding.SelectedItem = configurationManager.FtpCoding;
        chkFtpAllowUntrustedCertificate.Checked = configurationManager.FtpAllowUntrustedCertificate;
        txtBackupPath.Text = configurationManager.BackupFolder;

        if (configurationManager.FtpEncryptionMode == "3")
        {
            chkFtpEncryption.Checked = false;
        }
        else
        {
            chkFtpEncryption.Checked = true;
        }

        // UNC authentication
        if (MediaTargetApplier.IsUncPath(txtBackupPath.Text))
        {
            txtUNCUsername.Text = configurationManager.UNCUsername;
            txtUNCPassword.Text = Crypto.DecryptString(configurationManager.UNCPassword, System.Security.Cryptography.DataProtectionScope.LocalMachine);
        }

        // backup mode
        if (configurationManager.TaskType == TaskType.Auto)
        {
            rbFAB.Checked = true;
        }
        else if (configurationManager.TaskType == TaskType.Schedule)
        {
            rbTSB.Checked = true;
        }
        else
        {
            rbMB.Checked = true;
        }

        // encryption
        if (configurationManager.Encrypt == 1)
        {
            plCompressEncrypt.Enabled = false;
            rdEncrypt.Checked = true;
            cmdDeactivateEncrypt.Enabled = true;
            cmdEncrypt.Enabled = false;
        }
        else
        {
            cmdDeactivateEncrypt.Enabled = false;
            plCompressEncrypt.Enabled = true;
            if (configurationManager.Compression == 1)
            {
                rdCompress.Checked = true;
            }
            else
            {
                rdNoCompress.Checked = true;
            }
        }

        if (configurationManager.RemindSpace != "-1")
        {
            chkRemindSpace.Checked = true;
            txtRemindSpace.Value = decimal.Parse(configurationManager.RemindSpace);
        }

        chkDeactivateAutoBackupsWhenAkku.Checked = configurationManager.DeativateAutoBackupsWhenAkku == "1";

        chkAbortWhenNotAvailable.Checked = configurationManager.Medium == "1";

        chkShowLocalized.Checked = configurationManager.ShowLocalizedPath == "1";

        chkDoPastBackups.Checked = configurationManager.DoPastBackups == "1";

        chkInfoBackupDone.Checked = configurationManager.InfoBackupDone == "1";

        chkWaitOnMediaInteractive.Checked = configurationManager.ShowWaitOnMediaAutoBackups == "1";

        // compression exclusion
        if (!string.IsNullOrEmpty(configurationManager.ExcludeCompression))
        {
            var excludeCompression = configurationManager.ExcludeCompression.Split('|');
            lstExcludeCompress.Items.Clear();
            foreach (var entry in excludeCompression)
            {
                lstExcludeCompress.Items.Add(entry);
            }
        }

        if (!string.IsNullOrEmpty(configurationManager.RemindAfterDays))
        {
            chkRemind.Checked = true;
            nudRemind.Value = decimal.Parse(configurationManager.RemindAfterDays);
        }
        else
        {
            chkRemind.Checked = false;
        }
    }

    private async void cmdChange_Click(object sender, EventArgs e)
    {
        // select folder from computer
        using var dlgFolderBrowser = new FolderBrowserDialog();
        dlgFolderBrowser.ShowNewFolderButton = true;

        if (dlgFolderBrowser.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        // show change path window
        var formChangePath = new frmChangePath();
        var result = formChangePath.ShowDialog();

        var folder = dlgFolderBrowser.SelectedPath;
        string failure;
        try
        {
            if (result == DialogResult.OK)
            {
                // move
                await RunWithStatusAsync(
                    Resources.DLG_UC_CONFIG_STATUS_MOVE_BACKUP_TEXT,
                    () => BackupLogic.BackupService.MoveBackupFolderAsync(folder, configuration => ApplyFolder(configuration, folder)));
            }
            else if (result == DialogResult.Ignore)
            {
                // use
                await BackupLogic.BackupService.ChangeTargetAsync(configuration => ApplyFolder(configuration, folder));
            }
            else
            {
                return;
            }

            txtBackupPath.Text = folder;
            return;
        }
        catch (TaskRunningException)
        {
            failure = Resources.DLG_UC_CONFIG_MSG_ERROR_TARGET_RUNNING;
        }
        catch (TargetIsDriveRootException)
        {
            failure = Resources.DLG_UC_CONFIG_MSG_ERROR_TARGET_DRIVE_ROOT;
        }
        catch (TargetFolderNotEmptyException)
        {
            failure = Resources.DLG_UC_CONFIG_MSG_ERROR_TARGET_NOT_EMPTY;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The backup folder could not be changed.");
            failure = ex.Message;
        }

        MessageBox.Show(failure, Resources.DLG_UC_CONFIG_MSG_ERROR_TARGET_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void cmdAddSource_Click(object sender, EventArgs e)
    {
        using var dlgFolderBrowser = new FolderBrowserDialog();
        dlgFolderBrowser.SelectedPath = selectedFolderCache;

        if (dlgFolderBrowser.ShowDialog() == DialogResult.OK)
        {
            selectedFolderCache = dlgFolderBrowser.SelectedPath;
            AddSourceFolder(selectedFolderCache);
        }
    }

    private void AddSourceFolder(string folderPath)
    {
        // check same folder name
        foreach (ListViewItem entry in lvSource.Items)
        {
            if (string.Compare(new DirectoryInfo(entry.Text).Name, new DirectoryInfo(folderPath).Name, true) == 0)
            {
                MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_ERROR_SAME_DIRECTORY_NAME_TEXT, Resources.DLG_UC_CONFIG_MSG_ERROR_SAME_DIRECTORY_NAME_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return;
            }
        }

        if (SourceFolderConflictDialog.ShowIfConflicting(lvSource.Items.Cast<ListViewItem>().Select(x => x.Text), folderPath))
        {
            return;
        }

        if (folderPath.Length <= 3)
        {
            MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_INFO_DRIVE_SELECTED_TEXT, Resources.DLG_UC_CONFIG_MSG_INFO_DRIVE_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        lvSource.Items.Add(folderPath, 0);

        // wait for task if running
        if (StatusController.Current.IsTaskRunning())
        {
            using var dlgShortStatus = new frmShortStatus();
            Enabled = false;
            dlgShortStatus.lblStatus.Text = Resources.DLG_UC_CONFIG_STATUS_WAIT_FOR_FINISH_TEXT;
            dlgShortStatus.Show();

            while (StatusController.Current.IsTaskRunning())
            {
                Application.DoEvents();
            }

            dlgShortStatus.Hide();
            Enabled = true;
        }

        // store source folder
        if (lvSource.Items.Count == 0)
        {
            BackupLogic.ConfigurationManager.SourceFolder = "";
        }
        else
        {
            BackupLogic.ConfigurationManager.SourceFolder = string.Join("|", lvSource.Items.Cast<ListViewItem>().Select(x => x.Text));
        }
    }

    private void cmdDeleteSource_Click(object sender, EventArgs e)
    {
        // delete entry
        if (lvSource.SelectedItems.Count <= 0)
        {
            return;
        }

        lvSource.SelectedItems[0].Remove();

        // store source folders
        if (lvSource.Items.Count == 0)
        {
            BackupLogic.ConfigurationManager.SourceFolder = "";
        }
        else
        {
            BackupLogic.ConfigurationManager.SourceFolder = string.Join("|", lvSource.Items.Cast<ListViewItem>().Select(x => x.Text));
        }

        cmdDeleteSource_Click(sender, e);
    }

    private void cmdFTPCheck_Click(object sender, EventArgs e)
    {
        try
        {
            // check FTP
            var profile = FtpStorage.CheckConnection(txtFTPServer.Text, Convert.ToInt32(txtFTPPort.Text), txtFTPUsername.Text, txtFTPPassword.Text, txtFTPPath.Text, Convert.ToString(cboFtpEncoding.SelectedItem), !chkFtpEncryption.Checked, chkFtpAllowUntrustedCertificate.Checked);

            if (profile)
            {
                MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_INFO_FTP_SUCCESSFUL_TEXT, Resources.DLG_UC_CONFIG_MSG_INFO_FTP_SUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT, Resources.DLG_UC_CONFIG_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT + "\r\n\r\n" + ex.Message.ToString(), Resources.DLG_UC_CONFIG_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void cmdEncrypt_Click(object sender, EventArgs e)
    {
        // setup encryption
        var password = PresentationController.RequestNewPassword();
        if (password == null)
        {
            return;
        }

        BackupLogic.ConfigurationManager.EncryptPassMD5 = Hash.GetMD5Hash(password);
        BackupLogic.ConfigurationManager.Compression = 0;
        BackupLogic.ConfigurationManager.Encrypt = 1;
        cmdEncrypt.Enabled = false;

        OpenTab();
    }

    private void cmdFilter_Click(object sender, EventArgs e)
    {
        using var dlgFilter = new frmFilter();
        dlgFilter.ShowDialog(this);
    }

    private void rdEncrypt_CheckedChanged(object sender, EventArgs e)
    {
        cmdEncrypt.Enabled = rdEncrypt.Checked;
    }

    private async void cmdDeactivateEncrypt_Click(object sender, EventArgs e)
    {
        if (!await BackupLogic.BackupController.CheckMediaAsync(ActionType.Modify))
        {
            return;
        }

        if (!BackupLogic.BackupController.RequestPassword(ActionType.Modify))
        {
            return;
        }

        // disable encryption (need to decrypt everything)
        using (var statusWindow = new frmShortStatus())
        {
            IJobReport statusWindowReport = statusWindow;
            statusWindow.lblStatus.Text = Resources.DLG_UC_CONFIG_STATUS_DECRYPT_BACKUP_TEXT;
            statusWindow.Show(this);

            Enabled = false;

            try
            {
                await BackupLogic.BackupService.StartEdit(statusWindowReport, new CancellationTokenSource().Token, true).ConfigureAwait(true);
            }
            finally
            {
                statusWindow.Close();
                Enabled = true;
            }
        }

        OpenTab();
    }

    private void rbTSB_CheckedChanged(object sender, EventArgs e)
    {
        cmdEditSchedule.Enabled = rbTSB.Checked;
        chkDoPastBackups.Enabled = rbTSB.Checked;
    }

    private void cmdEditSchedule_Click(object sender, EventArgs e)
    {
        using var dlgEditScheduler = new frmEditScheduler();
        dlgEditScheduler.ShowDialog(this);
    }

    private void chkRemindSpace_CheckedChanged(object sender, EventArgs e)
    {
        txtRemindSpace.Enabled = chkRemindSpace.Checked;
    }

    private void rdCompress_CheckedChanged(object sender, EventArgs e)
    {
        cmdExcludeCompress.Enabled = rdCompress.Checked;
    }

    private async void cboMedia_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(cboMedia.Tag.ToString()))
        {
            return;
        }

        // Closing the tab saves the selected media type. Keep the old one until all backups are deleted.
        var newIndex = cboMedia.SelectedIndex;
        ShowMediaType(newIndex == 1 ? 0 : 1);

        var question = newIndex == 1
            ? Resources.DLG_UC_CONFIG_MSG_WARN_EXISTING_BACKUP_DELETION_FTP_TEXT
            : Resources.DLG_UC_CONFIG_MSG_WARN_EXISTING_BACKUP_DELETION_TEXT;
        if (MessageBox.Show(question, Resources.DLG_UC_CONFIG_MSG_WARN_EXISTING_BACKUP_DELETION_TITLE, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        var failure = await RunWithStatusAsync(
            Resources.DLG_UC_CONFIG_STATUS_DELETE_BACKUP_TEXT,
            () => DeleteBackupsAndApplyMediaTypeAsync(newIndex));

        if (failure != null)
        {
            MessageBox.Show(string.Format(Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_TEXT, failure), Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        ShowMediaType(newIndex);
    }

    /// <summary>
    /// Blocks the main window and shows the status text until the action has finished.
    /// </summary>
    private Task RunWithStatusAsync(string statusText, Func<Task> action) =>
        RunWithStatusAsync(statusText, async () =>
        {
            await action();
            return true;
        });

    /// <summary>
    /// Blocks the main window and shows the status text until the action has returned its result.
    /// </summary>
    private async Task<T> RunWithStatusAsync<T>(string statusText, Func<Task<T>> action)
    {
        using var dlgStatus = new frmShortStatus();
        dlgStatus.lblStatus.Text = statusText;
        dlgStatus.Show(SuperBase);
        SuperBase.Enabled = false;

        try
        {
            return await action();
        }
        finally
        {
            SuperBase.Enabled = true;
            dlgStatus.Close();
        }
    }

    /// <summary>
    /// Selects the media type without asking the user to delete the backups.
    /// </summary>
    private void ShowMediaType(int mediaIndex)
    {
        cboMedia.Tag = "";
        cboMedia.SelectedIndex = mediaIndex;
        cboMedia.Tag = "1";

        plDevice.Visible = mediaIndex == 0;
        plFTP.Visible = mediaIndex == 1;
    }

    /// <summary>
    /// Changes the stored target only after all backups are deleted. New backups would otherwise refer to
    /// files that exist only on the old medium. Returns the reason if nothing was changed.
    /// </summary>
    private async Task<string> DeleteBackupsAndApplyMediaTypeAsync(int mediaIndex)
    {
        var versions = BackupLogic.QueryManager.GetVersions().Select(x => x.Id).ToList();
        if (versions.Count > 0)
        {
            var deletion = await BackupLogic.BackupController.DeleteBackupsAsync(versions, false);
            if (!deletion.Succeeded)
            {
                return deletion switch
                {
                    { Failure: JobSessionStartFailure.TaskRunning } => Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_RUNNING,
                    { Failure: JobSessionStartFailure.DeviceNotReady } => Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_NOT_READY,
                    { Canceled: true } => Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_CANCELED,
                    _ => Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_FAILED
                };
            }
        }

        try
        {
            var changed = await BackupLogic.BackupService.TryChangeTargetWithoutBackupsAsync(
                configuration => ApplyMediaType(configuration, mediaIndex));
            return changed ? null : Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_FAILED;
        }
        catch (TaskRunningException)
        {
            return Resources.DLG_UC_CONFIG_MSG_ERROR_MEDIA_TYPE_RUNNING;
        }
    }

    private void cmdOK_Click(object sender, EventArgs e)
    {
        SuperBase.CurrentTab = frmMain.AvailableTabs.TabOverview;
    }

    private async void Button1_Click(object sender, EventArgs e)
    {
        using var dlgChangeMedia = new frmChangeMedia();
        if (dlgChangeMedia.ShowDialog() != DialogResult.OK || dlgChangeMedia.Result is not { } media)
        {
            return;
        }

        try
        {
            if (!await SwitchMediumAsync(media))
            {
                return;
            }
        }
        catch (TaskRunningException)
        {
            MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_ERROR_SWITCH_MEDIUM_RUNNING_TEXT, Resources.DLG_UC_CONFIG_MSG_ERROR_SWITCH_MEDIUM_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        catch (MediumNotEmptyException)
        {
            MessageBox.Show(Resources.DLG_CHANGE_MEDIA_TARGET_CONTAINS_DATA_TEXT, Resources.DLG_CHANGE_MEDIA_TARGET_CONTAINS_DATA_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The backup medium could not be switched.");
            MessageBox.Show(string.Format(Resources.DLG_UC_CONFIG_MSG_ERROR_SWITCH_MEDIUM_TEXT, ex.Message), Resources.DLG_UC_CONFIG_MSG_ERROR_SWITCH_MEDIUM_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        save = false;
        SuperBase.CurrentTab = frmMain.AvailableTabs.TabOverview;
    }

    /// <summary>
    /// Returns false if the user does not want to continue without updating the old medium.
    /// </summary>
    private async Task<bool> SwitchMediumAsync(ChangeMediaSelection media)
    {
        Task SwitchAsync(bool updateOldMedium) => RunWithStatusAsync(
            Resources.DLG_UC_CONFIG_STATUS_INIT_BACKUP_TEXT,
            () => BackupLogic.BackupService.SwitchMediumAsync(configuration => ApplyTarget(configuration, media), updateOldMedium));

        try
        {
            await SwitchAsync(updateOldMedium: true);
        }
        catch (OldMediumNotUpdatedException)
        {
            if (MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_WARN_OLD_MEDIUM_TEXT, Resources.DLG_UC_CONFIG_MSG_WARN_OLD_MEDIUM_TITLE, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return false;
            }

            await SwitchAsync(updateOldMedium: false);
        }

        return true;
    }

    private static void ApplyTarget(IConfigurationManager configuration, ChangeMediaSelection media)
    {
        switch (media)
        {
            case ChangeMediaLocalSelection local:
                MediaTargetApplier.ApplyLocalTarget(
                    configuration,
                    local.BackupFolder,
                    MediaTargetApplier.ResolveVolumeSerial(local.BackupFolder));
                break;

            case ChangeMediaUncSelection unc:
                MediaTargetApplier.ApplyUncTarget(
                    configuration,
                    unc.Path,
                    unc.Username,
                    unc.Password);
                break;

            case ChangeMediaFtpSelection ftp:
                MediaTargetApplier.ApplyFtpTarget(
                    configuration,
                    ftp.Host,
                    ftp.Port,
                    ftp.Username,
                    ftp.Password,
                    ftp.Path,
                    ftp.Encoding,
                    encryptionMode: ftp.EnforceUnencrypted ? "0" : "3",
                    allowUntrustedCertificate: ftp.AllowUntrustedCertificate);
                break;
        }
    }

    private void lstExcludeCompress_SelectedIndexChanged(object sender, EventArgs e)
    {
        cmdDeleteExcludeCompress.Enabled = lstExcludeCompress.SelectedIndex != -1;
    }

    private void cmdAddExcludeCompress_Click(object sender, EventArgs e)
    {
        var extension = InputBox.ShowInputBox(this, Resources.DLG_UC_CONFIG_MSG_INPUT_FILE_EXTENSION_EXCLUDE_TEXT, Resources.DLG_UC_CONFIG_MSG_INPUT_FILE_EXTENSION_EXCLUDE_TITLE, "");
        if (string.IsNullOrEmpty(extension))
        {
            return;
        }

        if (extension.StartsWith('*'))
        {
            extension = extension[1..];
        }

        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        // check if entry is already present
        foreach (var entry2 in lstExcludeCompress.Items)
        {
            if ((lstExcludeCompress.GetItemText(entry2) ?? "") == extension)
            {
                return;
            }
        }

        lstExcludeCompress.Items.Add(extension.ToLower());
    }

    private void cmdExcludeCompress_Click(object sender, EventArgs e)
    {
        plExcludeCompress.Visible = true;
        plExcludeCompress.BringToFront();
        tcOptions.Enabled = false;
        cmdOK.Enabled = false;
    }

    private void cmdCloseExcludeCompress_Click(object sender, EventArgs e)
    {
        plExcludeCompress.Visible = false;
        plExcludeCompress.SendToBack();
        tcOptions.Enabled = true;
        cmdOK.Enabled = true;
    }

    private void cmdDeleteExcludeCompress_Click(object sender, EventArgs e)
    {
        if (lstExcludeCompress.SelectedItems.Count <= 0)
        {
            return;
        }

        lstExcludeCompress.Items.Remove(lstExcludeCompress.SelectedItem);
    }

    private void chkRemind_CheckedChanged(object sender, EventArgs e)
    {
        nudRemind.Enabled = chkRemind.Checked;
    }

    private void txtBackupPath_TextChanged(object sender, EventArgs e)
    {
        plUNCAuthentication.Visible = MediaTargetApplier.IsUncPath(txtBackupPath.Text);
    }

    private void lvSource_DragDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var path = ((string[])e.Data.GetData(DataFormats.FileDrop))[0];
            AddSourceFolder(path);
        }
    }

    private void lvSource_DragEnter(object sender, DragEventArgs e)
    {
        var effects = DragDropEffects.None;
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var path = ((string[])e.Data.GetData(DataFormats.FileDrop))[0];
            if (Directory.Exists(path))
            {
                effects = DragDropEffects.Copy;
            }
        }

        e.Effect = effects;
    }

    private void lvSource_SelectedIndexChanged(object sender, EventArgs e)
    {
        cmdDeleteSource.Enabled = lvSource.SelectedItems.Count > 0;
    }
}
