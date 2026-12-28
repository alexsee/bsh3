// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Contracts.ViewModels;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI.Popups;

namespace BSH.MainApp.ViewModels;

public enum ModeType
{
    Unset = -1,
    RegularCopy = 0,
    Compression = 1,
    Encryption = 2,
}

public partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private static readonly Serilog.ILogger Logger = Serilog.Log.ForContext<SettingsViewModel>();

    private readonly IConfigurationManager configurationManager;
    private readonly IPresentationService presentationController;
    private readonly IJobService jobService;
    private readonly IQueryManager queryManager;
    private readonly ISwitchStorageService switchStorageService;
    private readonly IOrchestrationService orchestrationService;
    private readonly IStartupLaunchAdapter startupLaunchAdapter;
    private readonly IUpdateService updateService;
    private readonly ScheduleSettingsService? scheduleSettingsService;
    private bool suppressEnhancedSettingsPersistence;
    private bool suppressTargetSettingsPersistence;
    private bool targetChangeRefused;
    private const string RemindSpaceOffSentinel = "-1";

    #region Sources Settings

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSourceFolderCommand))]
    public partial string? SelectedSource { get; set; } = null;

    public ObservableCollection<string> Sources { get; } = new();

    private string? sourceValidationErrorMessage;
    public string? SourceValidationErrorMessage
    {
        get => sourceValidationErrorMessage;
        set => SetProperty(ref sourceValidationErrorMessage, value);
    }

    private void InitSourcesSettings()
    {
        this.Sources.Clear();
        Array.ForEach(
            this.configurationManager.SourceFolder.Split("|", StringSplitOptions.RemoveEmptyEntries),
            this.Sources.Add);
    }

    [RelayCommand]
    private async Task AddSourceFolder()
    {
        var folderPicker = new FolderPicker(App.MainWindow.AppWindow.Id)
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary
        };

        var folder = await folderPicker.PickSingleFolderAsync();
        if (folder != null)
        {
            TryAddSourceFolderPath(folder.Path);
        }
    }

    public bool TryAddSourceFolderPath(string folderPath)
    {
        SourceValidationErrorMessage = null;

        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        if (!PathRules.TryNormalizeFolderPath(folderPath, out var fullPath))
        {
            SourceValidationErrorMessage = "Settings_Sources_InvalidPath".GetLocalizedOrKey();
            return false;
        }

        if (PathRules.IsDriveRoot(fullPath))
        {
            SourceValidationErrorMessage = "Settings_Sources_DriveRootRisky".GetLocalizedOrKey();
            return false;
        }

        var folderName = Path.GetFileName(fullPath);
        if (this.Sources.Any(source =>
            string.Equals(Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), folderName, StringComparison.OrdinalIgnoreCase)))
        {
            SourceValidationErrorMessage = "Settings_Sources_SameName".GetLocalizedOrKey();
            return false;
        }

        var conflictMessage = SourceFolderRules.GetStoredNameConflictMessage(this.Sources, fullPath, this.configurationManager);
        if (conflictMessage != null)
        {
            SourceValidationErrorMessage = conflictMessage;
            return false;
        }

        this.Sources.Add(fullPath);
        this.configurationManager.SourceFolder = string.Join("|", this.Sources);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSourceFolder))]
    private void DeleteSourceFolder()
    {
        if (string.IsNullOrEmpty(this.SelectedSource))
        {
            return;
        }

        this.Sources.Remove(this.SelectedSource);
        this.configurationManager.SourceFolder = string.Join("|", this.Sources);
    }

    private bool CanDeleteSourceFolder() => !string.IsNullOrEmpty(SelectedSource);

    [RelayCommand]
    private async Task ShowExcludeFileFolderWindow()
    {
        await this.presentationController.ShowExcludeFileFolderWindowAsync();
    }

    #endregion

    #region Target Settings

    public IList<MediaType> MediaTypes
    {
        get => new List<MediaType>() { MediaType.LocalDevice, MediaType.FileTransferServer };
    }

    [ObservableProperty]
    public partial MediaType SelectedMediaType { get; set; }

    [ObservableProperty]
    public partial Visibility LocalDeviceVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility FtpRemoteVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial string LocalDevicePath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LocalUNCUser { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LocalUNCPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpRemoteHost { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int FtpRemotePort { get; set; }

    [ObservableProperty]
    public partial string FtpRemoteUser { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpRemotePassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpRemotePath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpRemoteEncoding { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool FtpRemoteEnforceUnencrypted { get; set; }

    [ObservableProperty]
    public partial bool FtpRemoteAllowUntrustedCertificate { get; set; }

    [ObservableProperty]
    public partial bool IsMovingBackupTarget { get; set; }

    [ObservableProperty]
    public partial bool IsBackupTargetChangeEnabled { get; set; } = true;

    [ObservableProperty]
    public partial Visibility BackupTargetMoveProgressVisibility { get; set; } = Visibility.Collapsed;

    private void InitTargetSettings()
    {
        suppressTargetSettingsPersistence = true;
        try
        {
            // selected media type
            this.SelectedMediaType = this.configurationManager.MediumType;
            UpdateTargetVisibility();

            // local device
            this.LocalDevicePath = this.configurationManager.BackupFolder;
            this.LocalUNCUser = this.configurationManager.UNCUsername;
            this.LocalUNCPassword = DecryptConfigurationPassword(this.configurationManager.UNCPassword);

            // ftp remote
            this.FtpRemoteHost = this.configurationManager.FtpHost;
            this.FtpRemotePort = string.IsNullOrEmpty(this.configurationManager.FtpPort) ? 21 : int.Parse(this.configurationManager.FtpPort);
            this.FtpRemoteUser = this.configurationManager.FtpUser;
            this.FtpRemotePassword = this.configurationManager.FtpPass;
            this.FtpRemotePath = this.configurationManager.FtpFolder;
            this.FtpRemoteEncoding = this.configurationManager.FtpCoding;

            this.FtpRemoteAllowUntrustedCertificate = this.configurationManager.FtpAllowUntrustedCertificate;
            this.FtpRemoteEnforceUnencrypted = this.configurationManager.FtpEncryptionMode != "3";
        }
        finally
        {
            suppressTargetSettingsPersistence = false;
        }
    }

    private void UpdateTargetVisibility()
    {
        if (SelectedMediaType == MediaType.LocalDevice)
        {
            this.FtpRemoteVisibility = Visibility.Collapsed;
            this.LocalDeviceVisibility = Visibility.Visible;
        }
        else
        {
            this.FtpRemoteVisibility = Visibility.Visible;
            this.LocalDeviceVisibility = Visibility.Collapsed;
        }
    }

    public (string Host, int Port, string User, string Password, string Path, string Encoding) GetDisplayedFtpConnectionValues()
    {
        return (FtpRemoteHost, FtpRemotePort, FtpRemoteUser, FtpRemotePassword, FtpRemotePath, FtpRemoteEncoding);
    }

    public static string GetMediaTypeDisplayName(MediaType mediaType)
    {
        if (mediaType == MediaType.LocalDevice)
        {
            return "MediaType_LocalDevice".GetLocalizedOrKey();
        }
        else
        {
            return "MediaType_FileTransferServer".GetLocalizedOrKey();
        }
    }

    [ObservableProperty]
    public partial bool IsTestingFtpRemote { get; set; }

    [RelayCommand(CanExecute = nameof(CanExecuteCheckFtpRemote))]
    public async Task CheckFtpRemote()
    {
        // The entries can be changed during the test.
        var probe = GetDisplayedFtpConnectionValues();
        var encryption = !FtpRemoteEnforceUnencrypted;
        var allowUntrustedCertificate = FtpRemoteAllowUntrustedCertificate;
        bool connected;
        IsTestingFtpRemote = true;
        try
        {
            // A slow or missing server would freeze the window.
            connected = await Task.Run(() => FtpStorage.CheckConnection(probe.Host, probe.Port, probe.User, probe.Password, probe.Path,
                probe.Encoding, encryption, allowUntrustedCertificate));
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "FTP connection test failed.");
            connected = false;
        }
        finally
        {
            IsTestingFtpRemote = false;
        }

        if (connected)
        {
            await presentationController.ShowMessageBoxAsync("MsgBox_Ftp_Successful_Title".GetLocalizedOrKey(), "MsgBox_Ftp_Successful_Text".GetLocalizedOrKey(), [new UICommand("MsgBox_OK".GetLocalizedOrKey())], severity: MessageSeverity.Success);
        }
        else
        {
            await presentationController.ShowMessageBoxAsync("MsgBox_Ftp_Unuccessful_Title".GetLocalizedOrKey(), "MsgBox_Ftp_Unuccessful_Text".GetLocalizedOrKey(), [new UICommand("MsgBox_OK".GetLocalizedOrKey())], severity: MessageSeverity.Error);
        }
    }

    private bool CanExecuteCheckFtpRemote()
    {
        return !string.IsNullOrEmpty(this.FtpRemoteHost) && !string.IsNullOrEmpty(this.FtpRemoteUser) && !string.IsNullOrEmpty(this.FtpRemotePassword);
    }

    [RelayCommand]
    public async Task ChangeLocalPath()
    {
        var folderPicker = new FolderPicker(App.MainWindow.AppWindow.Id)
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary
        };

        var folder = await folderPicker.PickSingleFolderAsync();
        if (folder == null)
        {
            return;
        }

        await ChangeBackupFolderAsync(folder.Path);
    }

    /// <summary>
    /// Asks whether to move the existing backups to the new folder, and applies the answer.
    /// </summary>
    public async Task ChangeBackupFolderAsync(string newFolderPath)
    {
        // Without a current folder there are no backups to move.
        var change = string.IsNullOrWhiteSpace(LocalDevicePath)
            ? BackupFolderChange.UseFolder
            : await this.presentationController.ShowChangeBackupFolderWindowAsync(LocalDevicePath, newFolderPath);

        if (change == BackupFolderChange.UseFolder)
        {
            await UseLocalPathAsync(newFolderPath);
        }
        else if (change == BackupFolderChange.MoveBackups)
        {
            await MoveExistingLocalBackupDataAsync(newFolderPath);
        }
    }

    public async Task ChangeSelectedMediaTypeAsync(MediaType newValue)
    {
        var oldValue = SelectedMediaType;
        if (oldValue == MediaType.Unset || oldValue == newValue)
        {
            return;
        }

        var result = await this.presentationController.ShowMessageBoxAsync(
            "MsgBox_MediaType_Change_Title".GetLocalizedOrKey(),
            "MsgBox_MediaType_Change_Text".GetLocalizedOrKey(),
            [
                new UICommand("MsgBox_Yes".GetLocalizedOrKey()),
                new UICommand("MsgBox_No".GetLocalizedOrKey())
            ],
            severity: MessageSeverity.Warning
        );

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        var failureKey = await DeleteBackupsAndApplyMediaTypeAsync(newValue);
        if (failureKey != null)
        {
            await this.presentationController.ShowMessageBoxAsync(
                "MsgBox_MediaType_NotChanged_Title".GetLocalizedOrKey(),
                string.Format("MsgBox_MediaType_NotChanged_Text".GetLocalizedOrKey(), failureKey.GetLocalizedOrKey()),
                [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
                severity: MessageSeverity.Warning);
            return;
        }

        SelectedMediaType = newValue;
        UpdateTargetVisibility();
    }

    /// <summary>
    /// Changes the stored target only after all backups are deleted. New backups would otherwise refer to
    /// files that exist only on the old medium. Returns the text key of the reason if nothing was changed.
    /// </summary>
    private async Task<string?> DeleteBackupsAndApplyMediaTypeAsync(MediaType mediaType)
    {
        var versions = this.queryManager.GetVersions().Select(x => x.Id).ToList();
        if (versions.Count > 0)
        {
            var deletion = await this.jobService.DeleteBackupsAsync(versions);
            if (!deletion.Succeeded)
            {
                return deletion switch
                {
                    { Failure: JobSessionStartFailure.TaskRunning } => "MsgBox_MediaType_NotChanged_JobRunning",
                    { Failure: JobSessionStartFailure.DeviceNotReady } => "MsgBox_MediaType_NotChanged_MediumNotReady",
                    { Canceled: true } => "MsgBox_MediaType_NotChanged_Canceled",
                    _ => "MsgBox_MediaType_NotChanged_Failed"
                };
            }
        }

        try
        {
            var changed = await this.switchStorageService.TryChangeTargetWithoutBackupsAsync(_ => ApplyTargetFromPage(mediaType));
            return changed ? null : "MsgBox_MediaType_NotChanged_Failed";
        }
        catch (TaskRunningException)
        {
            return "MsgBox_MediaType_NotChanged_JobRunning";
        }
    }

    partial void OnLocalUNCUserChanged(string oldValue, string newValue)
    {
        if (oldValue == null) return;
        if (oldValue == newValue) return;

        SaveTargetChange(configuration => configuration.UNCUsername = newValue);
    }

    partial void OnLocalUNCPasswordChanged(string oldValue, string newValue)
    {
        if (oldValue == null) return;
        if (oldValue == newValue) return;

        SaveTargetChange(configuration => configuration.UNCPassword = string.IsNullOrEmpty(newValue)
            ? string.Empty
            : Crypto.EncryptString(newValue, System.Security.Cryptography.DataProtectionScope.LocalMachine));
    }

    partial void OnFtpRemoteHostChanged(string oldValue, string newValue)
    {
        if (oldValue == null || oldValue == newValue) return;
        if (!suppressTargetSettingsPersistence) FtpRemoteAllowUntrustedCertificate = false;
        PersistFtpTargetIfSelected();
        CheckFtpRemoteCommand.NotifyCanExecuteChanged();
    }

    partial void OnFtpRemotePortChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue) return;
        if (!suppressTargetSettingsPersistence) FtpRemoteAllowUntrustedCertificate = false;
        PersistFtpTargetIfSelected();
    }

    partial void OnFtpRemoteAllowUntrustedCertificateChanged(bool value) => PersistFtpTargetIfSelected();

    partial void OnFtpRemoteUserChanged(string oldValue, string newValue)
    {
        if (oldValue == null || oldValue == newValue) return;
        PersistFtpTargetIfSelected();
        CheckFtpRemoteCommand.NotifyCanExecuteChanged();
    }

    partial void OnFtpRemotePasswordChanged(string oldValue, string newValue)
    {
        if (oldValue == null || oldValue == newValue) return;
        PersistFtpTargetIfSelected();
        CheckFtpRemoteCommand.NotifyCanExecuteChanged();
    }

    partial void OnFtpRemotePathChanged(string oldValue, string newValue)
    {
        if (oldValue == null || oldValue == newValue) return;
        PersistFtpTargetIfSelected();
    }

    partial void OnFtpRemoteEncodingChanged(string oldValue, string newValue)
    {
        if (oldValue == null || oldValue == newValue) return;
        PersistFtpTargetIfSelected();
    }

    // Only the connection changes. The stored backups stay readable over either connection.
    partial void OnFtpRemoteEnforceUnencryptedChanged(bool value) => PersistFtpTargetIfSelected();

    private void PersistFtpTargetIfSelected()
    {
        // The stored type differs if the target was changed outside this page.
        if (SelectedMediaType != MediaType.FileTransferServer
            || this.configurationManager.MediumType != MediaType.FileTransferServer)
        {
            return;
        }

        SaveTargetChange(_ => ApplyFtpTargetFromPage());
    }

    private void SaveTargetChange(Action<IConfigurationManager> applyChange)
    {
        // After a refused change, the page is reset to the stored target. Do not save its fields until then.
        if (suppressTargetSettingsPersistence || targetChangeRefused)
        {
            return;
        }

        // The method handles its own failures, because property setters cannot wait for it.
        _ = SaveTargetChangeAsync(applyChange);
    }

    private async Task SaveTargetChangeAsync(Action<IConfigurationManager> applyChange)
    {
        try
        {
            await this.switchStorageService.ChangeTargetAsync(applyChange);
        }
        catch (TaskRunningException)
        {
            targetChangeRefused = true;
            try
            {
                await ShowTargetNotChangedAsync("Settings_Target_JobRunning".GetLocalizedOrKey());
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Could not tell the user that the backup target was not changed.");
            }
            finally
            {
                InitTargetSettings();
                targetChangeRefused = false;
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "The backup target could not be saved.");
        }
    }

    private Task ShowTargetNotChangedAsync(string reason)
    {
        return this.presentationController.ShowMessageBoxAsync(
            "Settings_Target_NotChanged_Title".GetLocalizedOrKey(),
            reason,
            [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
            severity: MessageSeverity.Warning);
    }

    private void ApplyTargetFromPage(MediaType mediaType)
    {
        if (mediaType == MediaType.FileTransferServer)
        {
            ApplyFtpTargetFromPage();
            return;
        }

        ApplyLocalTargetFromPage();
    }

    private void ApplyFtpTargetFromPage()
    {
        MediaTargetApplier.ApplyFtpTarget(
            this.configurationManager,
            FtpRemoteHost,
            FtpRemotePort <= 0 ? "21" : FtpRemotePort.ToString(),
            FtpRemoteUser,
            FtpRemotePassword,
            NormalizeFtpFolder(FtpRemotePath),
            FtpRemoteEncoding,
            encryptionMode: FtpRemoteEnforceUnencrypted ? "0" : "3",
            allowUntrustedCertificate: FtpRemoteAllowUntrustedCertificate);
    }

    private void ApplyLocalTargetFromPage()
    {
        if (string.IsNullOrWhiteSpace(LocalDevicePath))
        {
            MediaTargetApplier.ApplyEmptyLocalTarget(this.configurationManager);
            return;
        }

        MediaTargetApplier.ApplyFolderTarget(this.configurationManager, LocalDevicePath, LocalUNCUser, LocalUNCPassword);
    }

    private static string NormalizeFtpFolder(string? path)
    {
        return string.IsNullOrEmpty(path) ? "" : FtpStorage.GetFtpPath(path);
    }

    /// <summary>
    /// Uses a folder that already contains the backups, or an empty one.
    /// </summary>
    public Task UseLocalPathAsync(string folderPath)
    {
        return ChangeLocalFolderAsync(folderPath, this.switchStorageService.ChangeTargetAsync);
    }

    public Task MoveExistingLocalBackupDataAsync(string newFolderPath)
    {
        return ChangeLocalFolderAsync(
            newFolderPath,
            applyTarget => this.switchStorageService.MoveBackupFolderAsync(newFolderPath, applyTarget));
    }

    private async Task ChangeLocalFolderAsync(string folderPath, Func<Action<IConfigurationManager>, Task> changeAsync)
    {
        string failure;
        try
        {
            IsMovingBackupTarget = true;
            IsBackupTargetChangeEnabled = false;
            BackupTargetMoveProgressVisibility = Visibility.Visible;

            await changeAsync(configuration =>
                MediaTargetApplier.ApplyFolderTarget(configuration, folderPath, LocalUNCUser, LocalUNCPassword));
            InitTargetSettings();
            return;
        }
        catch (TaskRunningException)
        {
            failure = "Settings_Target_JobRunning".GetLocalizedOrKey();
        }
        catch (TargetIsDriveRootException)
        {
            failure = "Settings_Target_DriveRootNotSupported".GetLocalizedOrKey();
        }
        catch (TargetFolderNotEmptyException)
        {
            failure = "Settings_Target_FolderNotEmpty".GetLocalizedOrKey();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "The backup folder could not be changed.");
            failure = ex.Message;
        }
        finally
        {
            IsMovingBackupTarget = false;
            IsBackupTargetChangeEnabled = true;
            BackupTargetMoveProgressVisibility = Visibility.Collapsed;
        }

        await ShowTargetNotChangedAsync(failure);
    }

    [RelayCommand]
    public async Task SwitchStorageAsync()
    {
        if (!await this.presentationController.ShowSwitchStorageWindowAsync())
        {
            return;
        }

        InitTargetSettings();
    }

    #endregion

    #region Options Settings

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DisableEncryptionCommand))]
    [NotifyPropertyChangedFor(nameof(CanSelectNonEncryptionMode))]
    public partial ModeType ModeType { get; set; } = ModeType.Unset;

    [ObservableProperty]
    public partial bool WaitForDevice { get; set; }

    public bool CanSelectNonEncryptionMode => ModeType != ModeType.Encryption;

    private void InitOptionsSettings()
    {
        if (this.configurationManager.Encrypt == 1)
        {
            this.ModeType = ModeType.Encryption;
        }
        else if (this.configurationManager.Compression == 1)
        {
            this.ModeType = ModeType.Compression;
        }
        else
        {
            this.ModeType = ModeType.RegularCopy;
        }

        this.WaitForDevice = this.configurationManager.ShowWaitOnMediaAutoBackups == "1";
    }

    [RelayCommand]
    private async Task ShowCompressionExclusionsWindow()
    {
        await this.presentationController.ShowCompressionExclusionsWindowAsync();
    }

    partial void OnWaitForDeviceChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;

        this.configurationManager.ShowWaitOnMediaAutoBackups = newValue ? "1" : "0";
    }

    [RelayCommand]
    public async Task ChangeModeTypeAsync(ModeType newValue)
    {
        var oldValue = ModeType;
        if (oldValue == ModeType.Unset || oldValue == newValue)
        {
            return;
        }

        if (oldValue == ModeType.Encryption && newValue != ModeType.Encryption)
        {
            await DisableEncryption();
            if (this.configurationManager.Encrypt == 1)
            {
                return;
            }
        }

        if (newValue == ModeType.Compression)
        {
            ModeType = newValue;
            this.configurationManager.Compression = 1;
            this.configurationManager.Encrypt = 0;
        }
        else if (newValue == ModeType.Encryption)
        {
            // setup encryption
            var password = await presentationController.RequestNewPasswordAsync();
            if (password == null)
            {
                return;
            }

            ModeType = newValue;
            this.configurationManager.EncryptPassMD5 = Hash.GetMD5Hash(password);
            this.configurationManager.Compression = 0;
            this.configurationManager.Encrypt = 1;
        }
        else
        {
            ModeType = newValue;
            this.configurationManager.Compression = 0;
            this.configurationManager.Encrypt = 0;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDisableEncryption))]
    private async Task DisableEncryption()
    {
        if (!await this.jobService.CheckMediaAsync(ActionType.Modify))
        {
            return;
        }

        if (!await this.jobService.RequestPassword(ActionType.Modify))
        {
            return;
        }

        // disable encryption (need to decrypt everything)
        var task = this.jobService.ModifyBackupAsync();
        await task.ConfigureAwait(true);

        InitOptionsSettings();
    }

    private bool CanDisableEncryption() => ModeType == ModeType.Encryption;

    #endregion

    #region Mode Settings

    [ObservableProperty]
    public partial TaskType TaskType { get; set; } = TaskType.Unset;

    [ObservableProperty]
    public partial bool StopBackupWhenBatteryMode { get; set; }

    [ObservableProperty]
    public partial string? ScheduleSummary { get; set; }

    private void InitModeSettings()
    {
        this.TaskType = this.configurationManager.TaskType;
        this.StopBackupWhenBatteryMode = this.configurationManager.DeativateAutoBackupsWhenAkku == "1";
        _ = LoadScheduleSummaryAsync();
    }

    private async Task LoadScheduleSummaryAsync()
    {
        if (scheduleSettingsService == null)
        {
            return;
        }

        try
        {
            ScheduleSummary = ScheduleEditorDisplayText.Summarize(await scheduleSettingsService.LoadAsync());
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not load the schedule summary.");
        }
    }

    partial void OnStopBackupWhenBatteryModeChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;

        var value = newValue ? "1" : "0";
        if (configurationManager.DeativateAutoBackupsWhenAkku == value)
        {
            return;
        }

        configurationManager.DeativateAutoBackupsWhenAkku = value;
        _ = orchestrationService.RefreshAutomationAsync();
    }

    partial void OnTaskTypeChanged(TaskType oldValue, TaskType newValue)
    {
        if (oldValue == TaskType.Unset) return;
        if (oldValue == newValue) return;

        this.configurationManager.TaskType = newValue;
        _ = orchestrationService.RefreshAutomationAsync();
    }

    [RelayCommand]
    private async Task ShowScheduleEditorWindow()
    {
        await this.presentationController.ShowScheduleEditorWindowAsync();
        await LoadScheduleSummaryAsync();
    }

    #endregion

    #region Enhanced Settings

    [ObservableProperty]
    public partial bool EnableNotificationWhenDiskspaceLow { get; set; }

    [ObservableProperty]
    public partial int NotificationWhenDiskspaceLow { get; set; }

    [ObservableProperty]
    public partial bool EnableDirectoryLocalization { get; set; }

    [ObservableProperty]
    public partial bool EnableNotificationWhenBackupFinished { get; set; }

    [ObservableProperty]
    public partial bool EnableNotificationWhenBackupDeviceNotReady { get; set; }

    [ObservableProperty]
    public partial bool EnableNotificationWhenBackupOutdated { get; set; }

    [ObservableProperty]
    public partial int NotificationWhenBackupOutdated { get; set; }

    [ObservableProperty]
    public partial bool LaunchAtWindowsStartup { get; set; }

    [ObservableProperty]
    public partial bool AutomaticallyCheckForUpdates { get; set; } = true;

    void InitEnhancedSettings()
    {
        suppressEnhancedSettingsPersistence = true;
        try
        {
            var remindSpace = this.configurationManager.RemindSpace;
            var reminderEnabled = int.TryParse(remindSpace, out var diskSpace) && diskSpace >= 0;
            this.NotificationWhenDiskspaceLow = reminderEnabled ? diskSpace : 0;
            this.EnableNotificationWhenDiskspaceLow = reminderEnabled;

            this.EnableDirectoryLocalization = this.configurationManager.ShowLocalizedPath == "1";
            this.EnableNotificationWhenBackupFinished = this.configurationManager.InfoBackupDone == "1";
            this.EnableNotificationWhenBackupDeviceNotReady = this.configurationManager.Medium == "1";

            this.EnableNotificationWhenBackupOutdated = !string.IsNullOrEmpty(this.configurationManager.RemindAfterDays);
            this.NotificationWhenBackupOutdated = int.TryParse(this.configurationManager.RemindAfterDays, out var days) ? days : 0;

            LaunchAtWindowsStartup = startupLaunchAdapter.IsEnabled();
        }
        finally
        {
            suppressEnhancedSettingsPersistence = false;
        }

        _ = LoadUpdateSettingsAsync();
    }

    private async Task LoadUpdateSettingsAsync()
    {
        var autoSearch = await updateService.GetAutoSearchEnabledAsync();

        suppressEnhancedSettingsPersistence = true;
        try
        {
            AutomaticallyCheckForUpdates = autoSearch;
        }
        finally
        {
            suppressEnhancedSettingsPersistence = false;
        }
    }

    partial void OnEnableNotificationWhenDiskspaceLowChanged(bool oldValue, bool newValue)
    {
        if (suppressEnhancedSettingsPersistence || oldValue == newValue) return;

        if (newValue)
        {
            this.configurationManager.RemindSpace = this.NotificationWhenDiskspaceLow.ToString();
        }
        else
        {
            this.configurationManager.RemindSpace = RemindSpaceOffSentinel;
        }
    }

    partial void OnNotificationWhenDiskspaceLowChanged(int oldValue, int newValue)
    {
        if (suppressEnhancedSettingsPersistence || oldValue == newValue) return;
        if (newValue == 0) return;
        this.configurationManager.RemindSpace = newValue.ToString();
    }

    partial void OnEnableDirectoryLocalizationChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        this.configurationManager.ShowLocalizedPath = newValue ? "1" : "0";
    }

    partial void OnEnableNotificationWhenBackupFinishedChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        this.configurationManager.InfoBackupDone = newValue ? "1" : "0";
    }

    partial void OnEnableNotificationWhenBackupDeviceNotReadyChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        this.configurationManager.Medium = newValue ? "1" : "0";
    }

    partial void OnEnableNotificationWhenBackupOutdatedChanged(bool oldValue, bool newValue)
    {
        if (suppressEnhancedSettingsPersistence || oldValue == newValue) return;
        if (newValue)
        {
            this.configurationManager.RemindAfterDays = this.NotificationWhenBackupOutdated.ToString();
        }
        else
        {
            this.configurationManager.RemindAfterDays = string.Empty;
        }
    }

    partial void OnNotificationWhenBackupOutdatedChanged(int oldValue, int newValue)
    {
        if (suppressEnhancedSettingsPersistence || oldValue == newValue) return;
        if (newValue == 0) return;
        this.configurationManager.RemindAfterDays = newValue.ToString();
    }

    partial void OnLaunchAtWindowsStartupChanged(bool oldValue, bool newValue)
    {
        if (suppressEnhancedSettingsPersistence || oldValue == newValue)
        {
            return;
        }

        if (startupLaunchAdapter.TrySetEnabled(newValue))
        {
            return;
        }

        suppressEnhancedSettingsPersistence = true;
        try
        {
            LaunchAtWindowsStartup = oldValue;
        }
        finally
        {
            suppressEnhancedSettingsPersistence = false;
        }

        _ = presentationController.ShowMessageBoxAsync(
            "Settings_Enhanced_AccessDenied_Title".GetLocalizedOrKey(),
            "Settings_Enhanced_AccessDenied_Text".GetLocalizedOrKey(),
            [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
            severity: MessageSeverity.Error);
    }

    partial void OnAutomaticallyCheckForUpdatesChanged(bool oldValue, bool newValue)
    {
        if (suppressEnhancedSettingsPersistence || oldValue == newValue)
        {
            return;
        }

        _ = updateService.SetAutoSearchEnabledAsync(newValue);
    }

    #endregion

    public SettingsViewModel(
        IConfigurationManager configurationManager,
        IPresentationService presentationService,
        IJobService jobService,
        IQueryManager queryManager,
        ISwitchStorageService switchStorageService,
        IOrchestrationService orchestrationService,
        IStartupLaunchAdapter startupLaunchAdapter,
        IUpdateService updateService,
        ScheduleSettingsService? scheduleSettingsService = null)
    {
        this.scheduleSettingsService = scheduleSettingsService;
        this.configurationManager = configurationManager;
        this.presentationController = presentationService;
        this.jobService = jobService;
        this.queryManager = queryManager;
        this.switchStorageService = switchStorageService;
        this.orchestrationService = orchestrationService;
        this.startupLaunchAdapter = startupLaunchAdapter;
        this.updateService = updateService;
    }

    private static string DecryptConfigurationPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return string.Empty;
        }

        try
        {
            return Crypto.DecryptString(password, System.Security.Cryptography.DataProtectionScope.LocalMachine);
        }
        catch
        {
            return string.Empty;
        }
    }

    public void OnNavigatedFrom()
    {
        // Changes on the page are already saved. The page can show an old target, so do not save it again.
        MediaTargetApplier.ClearUnusedTargetSettings(this.configurationManager);
    }

    public void OnNavigatedTo(object parameter)
    {
        this.InitSourcesSettings();
        this.InitTargetSettings();
        this.InitModeSettings();
        this.InitOptionsSettings();
        this.InitEnhancedSettings();
    }
}
