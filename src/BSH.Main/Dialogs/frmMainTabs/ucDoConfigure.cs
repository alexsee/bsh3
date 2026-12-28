// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Engine.Providers.Ports;
using BSH.Main.Properties;
using Serilog;

namespace Brightbits.BSH.Main;

public partial class ucDoConfigure : IMainTabs
{
    public ucDoConfigure()
    {
        InitializeComponent();
        txtFTPServer.TextChanged += (_, _) => chkFtpAllowUntrustedCertificate.Checked = false;
        txtFTPPort.TextChanged += (_, _) => chkFtpAllowUntrustedCertificate.Checked = false;
        txtFTPServer2.TextChanged += (_, _) => chkFtpAllowUntrustedCertificate2.Checked = false;
        txtFTPPort2.TextChanged += (_, _) => chkFtpAllowUntrustedCertificate2.Checked = false;
    }

    private string tmpFolderStore = "";

    #region  Implementation of IMainTabs 
    public void CloseTab()
    {

        // Tab verstecken
        Visible = false;
    }

    public void OpenTab()
    {

        // Tab anzeigen
        Visible = true;
    }

    public UserControl UserControlInstance => this;

    public string Title => Resources.DLG_UC_DO_CONFIGURE_TITLE;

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

    private int iWizardStep = 1;

    private async void cmdNext_Click(object sender, EventArgs e)
    {
        // wizard: next step
        iWizardStep += 1;
        await ShowWizardStepAsync(iWizardStep);
    }

    private async void cmdBack_Click(object sender, EventArgs e)
    {
        // wizard: previous step
        iWizardStep -= 1;
        await ShowWizardStepAsync(iWizardStep);
    }

    private async Task ShowWizardStepAsync(int iStep)
    {
        iWizardStep = iStep;

        // show wizard step
        switch (iStep)
        {
            case 1:

                if (Convert.ToInt32(tbStep1.Tag) == Convert.ToInt32(false))
                {
                    // add home directory of current user
                    if (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).Length > 2)
                    {
                        lvSourceFolders.Items.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 0);
                    }

                    tbStep1.Tag = Convert.ToInt32(true);
                }

                // show controls
                tbControl.SelectedTab = tbStep1;
                lblTitle.Text = Resources.WELCOMETITLE_STEP_1;
                lblDescription.Text = Resources.WELCOME_STEP_1;
                cmdBack.Enabled = false;
                cmdNext.Enabled = true;
                break;

            case 2:

                // at least one source folder added
                if (lvSourceFolders.Items.Count <= 0)
                {
                    MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_NO_SOURCE_SELECTED_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_NO_SOURCE_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    iWizardStep -= 1;
                    await ShowWizardStepAsync(iWizardStep);
                    return;
                }

                if (Convert.ToInt32(tbStep2.Tag) == Convert.ToInt32(false))
                {
                    // add drives
                    PopulateDrives(lvBackupDrive);
                    tbStep2.Tag = Convert.ToInt32(true);
                }

                // show controls
                tbControl.SelectedTab = tbStep2;
                lblTitle.Text = Resources.WELCOMETITLE_STEP_2;
                lblDescription.Text = Resources.WELCOME_STEP_2;
                cmdBack.Enabled = true;
                cmdNext.Enabled = true;
                break;

            case 3:

                // at least one option selected
                if (tcSource.SelectedIndex == 0)
                {
                    if (lvBackupDrive.SelectedItems.Count <= 0)
                    {
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_NO_TARGET_SELECTED_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_NO_TARGET_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }

                    // directory is not empty?
                    var BackupFolder = new DirectoryInfo(
                        MediaTargetApplier.BuildLocalBackupFolder(
                            Convert.ToString(lvBackupDrive.SelectedItems[0].Tag) ?? ""));

                    if (BackupFolder.Exists)
                    {
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_TARGET_NOT_EMPTY_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_TARGET_NOT_EMPTY_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }

                    BackupFolder.Create();
                }
                else if (tcSource.SelectedIndex == 1)
                {
                    // check ftp credentials
                    try
                    {
                        txtFTPPath.Text = FtpStorage.GetFtpPath(txtFTPPath.Text);

                        if (!CheckNewFtpTarget())
                        {
                            // directory not found
                            MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_DIRECTORY_NOT_FOUND_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_DIRECTORY_NOT_FOUND_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
                            iWizardStep -= 1;
                            await ShowWizardStepAsync(iWizardStep);
                            return;
                        }

                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_INFO_FTP_SUCCESS_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_INFO_FTP_SUCCESS_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        // ftp credentials exception
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT + ex.Message.ToString(), Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }
                }
                else
                {
                    txtUNCPath.Text = txtUNCPath.Text.Replace('/', '\\');
                    var uncProbe = UncTargetProbe.Probe(
                        txtUNCPath.Text,
                        txtUNCUsername.Text,
                        txtUNCPassword.Text,
                        requireEmptyTarget: false);
                    if (uncProbe.Status != UncProbeStatus.Ok)
                    {
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NETWORK_UNSUCCESSFUL_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NETWORK_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }

                    txtUNCPath.Text = uncProbe.NormalizedPath;
                }

                // show controls
                tbControl.SelectedTab = tbStep3;
                lblTitle.Text = Resources.WELCOMETITLE_STEP_3;
                lblDescription.Text = Resources.WELCOME_STEP_3;
                cmdBack.Enabled = true;
                cmdNext.Enabled = true;
                break;

            case 4:

                // automatic or manual mode
                if (!rdFullAutomated.Checked && !rdManualMode.Checked)
                {
                    MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_OPTION_SELECTED_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_OPTION_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    iWizardStep -= 1;
                    await ShowWizardStepAsync(iWizardStep);
                    return;
                }

                // show controls
                tbControl.SelectedTab = tbProgress;
                lblTitle.Text = Resources.WELCOMETITLE_STEP_4;
                lblDescription.Text = Resources.WELCOME_STEP_4;
                cmdBack.Enabled = false;
                cmdNext.Enabled = false;
                Application.DoEvents();

                // set basic configuration
                {
                    var configurationManager = BackupLogic.ConfigurationManager;
                    configurationManager.TaskType = rdFullAutomated.Checked ? TaskType.Auto : TaskType.Manual;

                    if (tcSource.SelectedIndex == 0)
                    {
                        // directory
                        var localFolder = MediaTargetApplier.BuildLocalBackupFolder(
                            Convert.ToString(lvBackupDrive.SelectedItems[0].Tag) ?? "");
                        MediaTargetApplier.ApplyLocalTarget(
                            configurationManager,
                            localFolder,
                            MediaTargetApplier.ResolveVolumeSerial(localFolder));
                    }
                    else if (tcSource.SelectedIndex == 1)
                    {
                        // ftp server
                        MediaTargetApplier.ApplyFtpTarget(
                            configurationManager,
                            txtFTPServer.Text,
                            txtFTPPort.Text,
                            txtFTPUsername.Text,
                            txtFTPPassword.Text,
                            txtFTPPath.Text,
                            Convert.ToString(cboFtpEncoding.SelectedItem),
                            encryptionMode: chkFtpEncryption.Checked ? "0" : "3",
                            allowUntrustedCertificate: chkFtpAllowUntrustedCertificate.Checked);
                    }
                    else
                    {
                        // UNC directory
                        MediaTargetApplier.ApplyUncTarget(
                            configurationManager,
                            txtUNCPath.Text,
                            txtUNCUsername.Text,
                            txtUNCPassword.Text);
                    }

                    var sourceFolders = string.Join("|", lvSourceFolders.Items.Cast<ListViewItem>().Select(x => x.Text));
                    configurationManager.SourceFolder = sourceFolders;
                    configurationManager.Medium = "1";
                    configurationManager.IsConfigured = "1";
                }

                if (rdManualMode.Checked)
                {
                    SuperBase.CurrentTab = frmMain.AvailableTabs.TabConfiguration;
                }
                else
                {
                    // show main window
                    SuperBase.CurrentTab = frmMain.AvailableTabs.TabOverview;

                    // start backup
                    await BackupLogic.StartSystemAsync(true);

                    // create first backup (fire-and-forget; balloon notifies the user)
                    _ = BackupLogic.BackupController.CreateBackupAsync(Resources.BACKUP_TITLE_FIRST, "", false);
                    NotificationController.Current.ShowIconBalloon(5000, Resources.INFO_BACKUP_FIRST_RUN_TITLE, Resources.INFO_BACKUP_FIRST_RUN_TEXT, ToolTipIcon.Info);
                }

                break;

            case 5:

                // show import steps
                tbControl.SelectedTab = tbStep5;
                lblTitle.Text = Resources.WELCOMETITLE_STEP_5;
                lblDescription.Text = Resources.WELCOME_STEP_5;
                cmdBack.Enabled = false;
                cmdNext.Enabled = true;

                if (Convert.ToInt32(tbStep5.Tag) == Convert.ToInt32(false))
                {
                    // add drives
                    PopulateDrives(lvBackupMedia);
                    tbStep5.Tag = Convert.ToInt32(true);
                }

                break;

            case 6:

                lvBackups.Items.Clear();

                // determine import
                if (tcStep5.SelectedIndex == 0)
                {
                    if (lvBackupMedia.SelectedItems.Count <= 0)
                    {
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_DEVICE_SELECTED_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_DEVICE_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }

                    // local or network directory
                    if (Directory.Exists(lvBackupMedia.SelectedItems[0].Tag.ToString() + "Backups"))
                    {
                        // look for sub directories (computer)
                        foreach (var computerDirectory in Directory.GetDirectories(lvBackupMedia.SelectedItems[0].Tag.ToString() + "Backups"))
                        {
                            // look for sub directories (user)
                            foreach (var userDirectory in Directory.GetDirectories(computerDirectory))
                            {
                                // database file found?
                                if (BackupDatabaseFile.FindInFolder(userDirectory) == null)
                                {
                                    continue;
                                }

                                // add directory to list
                                var computerName = computerDirectory.Substring(computerDirectory.LastIndexOf('\\') + 1);
                                try
                                {
                                    lvBackups.Groups.Add(new ListViewGroup(computerName, Resources.DLG_UC_DO_CONFIGURE_COMPUTER + computerName));
                                }
                                catch (Exception ex)
                                {
                                    Log.Warning(ex, "ucDoConfigure.ShowWizardStepAsync ignored an exception.");
                                }

                                // add to list
                                var newSicherung = lvBackups.Items.Add(userDirectory.Replace(computerDirectory + '\\', ""), 4);
                                newSicherung.Tag = userDirectory;
                                newSicherung.Group = lvBackups.Groups[computerName];
                            }
                        }
                    }

                    // show controls
                    lblTitle.Text = Resources.WELCOMETITLE_STEP_6;
                    lblDescription.Text = Resources.WELCOME_STEP_6;
                    tbControl.SelectedTab = tbStep6;
                    cmdBack.Enabled = true;
                    cmdNext.Enabled = true;
                }
                else if (tcStep5.SelectedIndex == 2)
                {
                    tbControl.SelectedTab = tbStep5;
                    cmdBack.Enabled = true;
                    cmdNext.Enabled = true;

                    // local or network directory
                    if (BackupDatabaseFile.FindInFolder(txtPath.Text) != null)
                    {
                        await ShowWizardStepAsync(7);
                    }
                    else
                    {
                        // show controls
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }
                }
                else
                {
                    tbControl.SelectedTab = tbStep5;
                    cmdBack.Enabled = true;
                    cmdNext.Enabled = true;

                    // check ftp server credentials
                    try
                    {
                        txtFTPPath2.Text = FtpStorage.GetFtpPath(txtFTPPath2.Text);

                        using (var storage = new FtpStorage(
                            txtFTPServer2.Text,
                            Convert.ToInt32(txtFTPPort2.Text),
                            txtFTPUser2.Text,
                            txtFTPPass2.Text,
                            txtFTPPath2.Text,
                            Convert.ToString(cboFtpEncoding2.SelectedItem),
                            !chkFtpEncryption2.Checked,
                            0,
                            chkFtpAllowUntrustedCertificate2.Checked))
                        {
                            storage.Open();
                            if (storage.FindDatabaseFile() == null)
                            {
                                MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
                                iWizardStep -= 1;
                                await ShowWizardStepAsync(iWizardStep);
                                return;
                            }
                        }

                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_INFO_FTP_SUCCESS_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_INFO_FTP_SUCCESS_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        // ftp credentials wrong
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT + ex.Message.ToString(), Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }

                    // goto next step
                    await ShowWizardStepAsync(7);
                }

                break;

            case 7:

                tbControl.SelectedTab = tbProgress;
                cmdBack.Enabled = false;
                cmdNext.Enabled = false;
                lblTitle.Text = Resources.DLG_UC_DO_CONFIGURE_STATUS_IMPORT_WAIT_TEXT;
                lblStatus.Text = Resources.DLG_UC_DO_CONFIGURE_STATUS_IMPORT_TEXT;
                Application.DoEvents();

                string databaseFile = null;

                // local or network directory
                if (tcStep5.SelectedIndex == 0)
                {
                    // no backup selected?
                    if (lvBackups.SelectedItems.Count <= 0)
                    {
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_NO_BACKUP_SELECTED_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_NO_BACKUP_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }

                    databaseFile = BackupDatabaseFile.FindInFolder(lvBackups.SelectedItems[0].Tag.ToString());
                    if (databaseFile == null)
                    {
                        // database does not exist anymore
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }
                }
                else if (tcStep5.SelectedIndex == 1)
                {
                    // ftp server
                    try
                    {
                        // download backup database
                        using IStorageProvider storage = new FtpStorage(
                            txtFTPServer2.Text,
                            int.Parse(txtFTPPort2.Text),
                            txtFTPUser2.Text,
                            txtFTPPass2.Text,
                            txtFTPPath2.Text,
                            Convert.ToString(cboFtpEncoding2.SelectedItem),
                            !chkFtpEncryption2.Checked,
                            0,
                            chkFtpAllowUntrustedCertificate2.Checked);
                        storage.Open();
                        BackupDatabaseImport.DownloadFromStorage(storage, BackupLogic.DatabaseFile);
                    }
                    catch (Exception ex)
                    {
                        // credentials wrong
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT + ex.Message.ToString(), Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        iWizardStep -= 2;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }
                }
                else
                {
                    databaseFile = BackupDatabaseFile.FindInFolder(txtPath.Text);
                    if (databaseFile == null)
                    {
                        // database does not exist
                        MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_NO_BACKUP_FOUND_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                        iWizardStep -= 1;
                        await ShowWizardStepAsync(iWizardStep);
                        return;
                    }
                }

                var imported = false;
                try
                {
                    // copy database from backup device
                    if (databaseFile != null)
                    {
                        DeleteCurrentDatabaseFile();
                        File.Copy(databaseFile, BackupLogic.DatabaseFile, true);
                    }

                    // start backup logic
                    await BackupLogic.StartupAsync();

                    // adjust configuration
                    if (tcStep5.SelectedIndex == 0)
                    {
                        // refresh directory
                        MediaTargetApplier.ApplyImportedFolder(BackupLogic.ConfigurationManager, lvBackups.SelectedItems[0].Tag.ToString());

                        await BackupDatabaseImport.ConvertFileTypesForLocalImportAsync(BackupLogic.DbClientFactory);
                    }
                    else if (tcStep5.SelectedIndex == 1)
                    {
                        // refresh ftp credentials
                        MediaTargetApplier.ApplyFtpTarget(
                            BackupLogic.ConfigurationManager, txtFTPServer2.Text, txtFTPPort2.Text, txtFTPUser2.Text,
                            txtFTPPass2.Text, txtFTPPath2.Text, Convert.ToString(cboFtpEncoding2.SelectedItem),
                            chkFtpEncryption2.Checked ? "0" : "3", chkFtpAllowUntrustedCertificate2.Checked);

                        await BackupDatabaseImport.ConvertFileTypesForFtpImportAsync(BackupLogic.DbClientFactory);
                    }
                    else
                    {
                        // refresh directory
                        MediaTargetApplier.ApplyImportedFolder(BackupLogic.ConfigurationManager, txtPath.Text);
                    }

                    imported = true;
                }
                finally
                {
                    // After a failure, the user can go back and select another backup.
                    cmdBack.Enabled = !imported;
                    cmdNext.Enabled = imported;
                }

                // show controls
                tbControl.SelectedTab = tbStep7;
                lblTitle.Text = Resources.WELCOMETITLE_STEP_7;
                lblDescription.Text = Resources.WELCOME_STEP_7;
                lvSourceDirs.Items.Clear();

                foreach (var entry in BackupLogic.ConfigurationManager.SourceFolder.Split('|'))
                {
                    var newSource = new ListViewItem
                    {
                        Text = entry
                    };
                    newSource.SubItems.Add(entry);
                    lvSourceDirs.Items.Add(newSource);
                }

                break;

            case 8:

                var remaps = lvSourceDirs.Items.Cast<ListViewItem>()
                    .Select(item => (OriginalPath: item.SubItems[1].Text, NewPath: item.Text))
                    .ToArray();
                await BackupDatabaseImport.RemapSourcesAsync(
                    BackupLogic.DbClientFactory, BackupLogic.ConfigurationManager, BackupLogic.QueryManager.GetVersions(), remaps);

                BackupLogic.ConfigurationManager.TaskType = TaskType.Manual;

                // show overview window
                SuperBase.CurrentTab = frmMain.AvailableTabs.TabOverview;

                // start backup system
                await BackupLogic.StartSystemAsync(true);
                break;
        }
    }

    private static void DeleteCurrentDatabaseFile()
    {
        DbClientFactory.ClosePool();

        // delete old database file
        File.Delete(BackupLogic.DatabaseFile);
        try
        {
            File.Delete(BackupLogic.DatabaseFile + "-wal");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "ucDoConfigure.DeleteCurrentDatabaseFile ignored an exception.");
        }
        try
        {
            File.Delete(BackupLogic.DatabaseFile + "-shm");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "ucDoConfigure.DeleteCurrentDatabaseFile ignored an exception.");
        }
    }

    private void cmdAdd_Click(object sender, EventArgs e)
    {
        using var dlgFolderBrowser = new FolderBrowserDialog();
        dlgFolderBrowser.SelectedPath = tmpFolderStore;

        if (dlgFolderBrowser.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        tmpFolderStore = dlgFolderBrowser.SelectedPath;

        // search for same directory name
        foreach (ListViewItem entry in lvSourceFolders.Items)
        {
            if (string.Compare(new DirectoryInfo(entry.Text).Name, new DirectoryInfo(dlgFolderBrowser.SelectedPath).Name, true) == 0)
            {
                MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_SAME_SOURCE_SELECTED_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_SAME_SOURCE_SELECTED_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return;
            }
        }

        if (SourceFolderConflictDialog.ShowIfConflicting(lvSourceFolders.Items.Cast<ListViewItem>().Select(x => x.Text), dlgFolderBrowser.SelectedPath))
        {
            return;
        }

        lvSourceFolders.Items.Add(dlgFolderBrowser.SelectedPath, 0);
    }

    private void cmdDelete_Click(object sender, EventArgs e)
    {
        if (lvSourceFolders.SelectedItems.Count <= 0)
        {
            return;
        }

        lvSourceFolders.Items.Remove(lvSourceFolders.SelectedItems[0]);
    }

    private void lvSourceFolders_SelectedIndexChanged(object sender, EventArgs e)
    {
        cmdDelete.Enabled = lvSourceFolders.SelectedItems.Count > 0;
    }

    private bool CheckNewFtpTarget()
    {
        return FtpStorage.CheckConnection(
            txtFTPServer.Text, Convert.ToInt32(txtFTPPort.Text), txtFTPUsername.Text, txtFTPPassword.Text,
            txtFTPPath.Text, Convert.ToString(cboFtpEncoding.SelectedItem),
            encryption: !chkFtpEncryption.Checked,
            allowUntrustedCertificate: chkFtpAllowUntrustedCertificate.Checked);
    }

    private void cmdFTPCheck_Click(object sender, EventArgs e)
    {
        // check ftp credentials
        try
        {
            if (!CheckNewFtpTarget())
            {
                MessageBox.Show(Resources.DLG_UC_CONFIG_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT, Resources.DLG_UC_CONFIG_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_INFO_FTP_SUCCESS_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_INFO_FTP_SUCCESS_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            // credentials wrong
            MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TEXT + ex.Message.ToString(), Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_FTP_UNSUCCESSFUL_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void cmdImport_Click(object sender, EventArgs e)
    {
        await ShowWizardStepAsync(5);
        iWizardStep = 5;
        cmdImport.Visible = false;
        cmdNext.Visible = true;
        cmdBack.Visible = true;
    }

    private void cmdBrowse_Click(object sender, EventArgs e)
    {
        using var dlgFolderBrowser = new FolderBrowserDialog();
        if (dlgFolderBrowser.ShowDialog() == DialogResult.OK)
        {
            txtPath.Text = dlgFolderBrowser.SelectedPath;
        }
    }

    private void cmdRefresh_Click(object sender, EventArgs e)
    {
        PopulateDrives(lvBackupDrive);
    }

    private void cmdRefresh2_Click(object sender, EventArgs e)
    {
        PopulateDrives(lvBackupMedia);
    }

    private static void PopulateDrives(ListView view)
    {
        // retrieve drives
        var drives = DriveInfo.GetDrives();
        view.Items.Clear();

        foreach (var entry in drives.Where(x => x.IsReady))
        {
            var iImageKey = 1;
            var gGroup = view.Groups[0];
            if (entry.DriveType == DriveType.Fixed)
            {
                iImageKey = 1;
                gGroup = view.Groups[0];
            }

            if (entry.DriveType == DriveType.Removable)
            {
                iImageKey = 2;
                gGroup = view.Groups[1];
            }

            if (entry.DriveType == DriveType.Network)
            {
                iImageKey = 3;
                gGroup = view.Groups[2];
            }

            var newEntry = view.Items.Add(entry.Name + " (" + entry.VolumeLabel + ")", iImageKey);
            newEntry.Group = gGroup;
            newEntry.Tag = entry.RootDirectory.FullName;
        }
    }

    private void cmdChange_Click(object sender, EventArgs e)
    {
        if (lvSourceDirs.SelectedItems.Count <= 0)
        {
            return;
        }

        // change source directory
        using var dlgFolderBrowser = new FolderBrowserDialog();
        if (dlgFolderBrowser.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        // check for same name
        if ((new DirectoryInfo(dlgFolderBrowser.SelectedPath).Name ?? "") == (new DirectoryInfo(lvSourceDirs.SelectedItems[0].SubItems[1].Text).Name ?? ""))
        {
            lvSourceDirs.SelectedItems[0].Text = dlgFolderBrowser.SelectedPath;
        }
        else if (dlgFolderBrowser.SelectedPath.Length == 3 && lvSourceDirs.SelectedItems[0].SubItems[1].Text.Length == 3)
        {
            lvSourceDirs.SelectedItems[0].Text = dlgFolderBrowser.SelectedPath;
        }
        else
        {
            MessageBox.Show(Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_CANNOT_CHANGE_DIRECTORY_TEXT, Resources.DLG_UC_DO_CONFIGURE_MSG_ERROR_CANNOT_CHANGE_DIRECTORY_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
    }

    private async void cmdConfigure_Click(object sender, EventArgs e)
    {
        await ShowWizardStepAsync(1);
        iWizardStep = 1;
        cmdNext.Visible = true;
        cmdBack.Visible = true;
    }
}
