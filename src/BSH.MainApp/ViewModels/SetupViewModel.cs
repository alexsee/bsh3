// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI.Popups;

namespace BSH.MainApp.ViewModels;

public partial class SetupViewModel : ObservableObject
{
    private readonly IConfigurationManager configurationManager;
    private readonly ISetupService setupService;
    private readonly IOrchestrationService orchestrationService;
    private readonly IJobService jobService;
    private readonly INavigationService navigationService;
    private readonly IPresentationService presentationService;
    private readonly IStatusService? statusService;
    private readonly IDbClientFactory? dbClientFactory;

    public SetupViewModel(
        IConfigurationManager configurationManager,
        ISetupService setupService,
        IOrchestrationService orchestrationService,
        IJobService jobService,
        INavigationService navigationService,
        IPresentationService presentationService,
        IStatusService? statusService = null,
        IDbClientFactory? dbClientFactory = null)
    {
        this.configurationManager = configurationManager;
        this.setupService = setupService;
        this.orchestrationService = orchestrationService;
        this.jobService = jobService;
        this.navigationService = navigationService;
        this.presentationService = presentationService;
        this.statusService = statusService;
        this.dbClientFactory = dbClientFactory;

        FtpPort = "21";
        FtpEncoding = "UTF-8";
        ImportFtpPort = "21";
        ImportFtpEncoding = "UTF-8";
        SelectedTaskType = TaskType.Auto;
        SelectedTargetKind = MediaTargetKind.LocalDrive;
        SelectedImportSourceKind = SetupImportSourceKind.LocalMedia;
        CurrentStep = SetupWizardStep.Welcome;
    }

    private string DatabaseFile => dbClientFactory?.DatabaseFile ?? App.DatabaseFile;

    public ObservableCollection<string> Sources { get; } = new();

    public ObservableCollection<SetupDriveItem> AvailableDrives { get; } = new();

    public ObservableCollection<DiscoveredBackup> DiscoveredBackups { get; } = new();

    public ObservableCollection<SourceRemap> SourceRemaps { get; } = new();

    [ObservableProperty]
    public partial SetupWizardStep CurrentStep { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "Setup_Welcome_Title".GetLocalizedOrKey();

    [ObservableProperty]
    public partial string Description { get; set; } = "Setup_Welcome_Description".GetLocalizedOrKey();

    [ObservableProperty]
    public partial string? ValidationErrorMessage { get; set; }

    [ObservableProperty]
    public partial string? SelectedSource { get; set; }

    [ObservableProperty]
    public partial MediaTargetKind SelectedTargetKind { get; set; }

    [ObservableProperty]
    public partial SetupDriveItem? SelectedDrive { get; set; }

    [ObservableProperty]
    public partial string? SelectedDriveRoot { get; set; }

    [ObservableProperty]
    public partial string UncPath { get; set; } = "";

    [ObservableProperty]
    public partial string UncUsername { get; set; } = "";

    [ObservableProperty]
    public partial string UncPassword { get; set; } = "";

    [ObservableProperty]
    public partial string FtpHost { get; set; } = "";

    [ObservableProperty]
    public partial string FtpPort { get; set; } = "21";

    [ObservableProperty]
    public partial string FtpUser { get; set; } = "";

    [ObservableProperty]
    public partial string FtpPassword { get; set; } = "";

    [ObservableProperty]
    public partial string FtpFolder { get; set; } = "";

    [ObservableProperty]
    public partial string FtpEncoding { get; set; } = "UTF-8";

    [ObservableProperty]
    public partial bool FtpEnforceUnencrypted { get; set; }

    [ObservableProperty]
    public partial bool FtpAllowUntrustedCertificate { get; set; }

    partial void OnFtpHostChanged(string value) => FtpAllowUntrustedCertificate = false;

    partial void OnFtpPortChanged(string value) => FtpAllowUntrustedCertificate = false;

    [ObservableProperty]
    public partial TaskType SelectedTaskType { get; set; } = TaskType.Auto;

    [ObservableProperty]
    public partial SetupImportSourceKind SelectedImportSourceKind { get; set; }

    [ObservableProperty]
    public partial SetupDriveItem? SelectedImportDrive { get; set; }

    [ObservableProperty]
    public partial DiscoveredBackup? SelectedDiscoveredBackup { get; set; }

    [ObservableProperty]
    public partial string ExplicitImportPath { get; set; } = "";

    [ObservableProperty]
    public partial string ImportFtpHost { get; set; } = "";

    [ObservableProperty]
    public partial string ImportFtpPort { get; set; } = "21";

    [ObservableProperty]
    public partial string ImportFtpUser { get; set; } = "";

    [ObservableProperty]
    public partial string ImportFtpPassword { get; set; } = "";

    [ObservableProperty]
    public partial string ImportFtpFolder { get; set; } = "";

    [ObservableProperty]
    public partial string ImportFtpEncoding { get; set; } = "UTF-8";

    [ObservableProperty]
    public partial bool ImportFtpEnforceUnencrypted { get; set; }

    [ObservableProperty]
    public partial bool ImportFtpAllowUntrustedCertificate { get; set; }

    partial void OnImportFtpHostChanged(string value) => ImportFtpAllowUntrustedCertificate = false;

    partial void OnImportFtpPortChanged(string value) => ImportFtpAllowUntrustedCertificate = false;

    [ObservableProperty]
    public partial SourceRemap? SelectedSourceRemap { get; set; }

    [ObservableProperty]
    public partial Visibility WelcomeVisibility { get; set; } = Visibility.Visible;

    [ObservableProperty]
    public partial Visibility WizardChromeVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility SourcesVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility TargetVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility ModeVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility ImportMediaVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility ImportSelectVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility ImportRemapVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility ProgressVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility BackButtonVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility NextButtonVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility LocalTargetVisibility { get; set; } = Visibility.Visible;

    [ObservableProperty]
    public partial Visibility UncTargetVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility FtpTargetVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility LocalImportVisibility { get; set; } = Visibility.Visible;

    [ObservableProperty]
    public partial Visibility FtpImportVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility ExplicitImportVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsTestingConnection { get; set; }

    public bool CanEdit => !IsTestingConnection;

    partial void OnCurrentStepChanged(SetupWizardStep value)
    {
        UpdateStepPresentation();
    }

    partial void OnSelectedDriveChanged(SetupDriveItem? value)
    {
        SelectedDriveRoot = value?.RootPath;
    }

    partial void OnSelectedTargetKindChanged(MediaTargetKind value)
    {
        UpdateTargetVisibility();
    }

    partial void OnSelectedImportSourceKindChanged(SetupImportSourceKind value)
    {
        UpdateImportSourceVisibility();
    }

    public void BeginNewSetup()
    {
        ValidationErrorMessage = null;
        Sources.Clear();
        var defaultSource = setupService.GetDefaultSourceFolder();
        if (!string.IsNullOrEmpty(defaultSource))
        {
            Sources.Add(defaultSource);
        }

        RefreshDrives();
        CurrentStep = SetupWizardStep.Sources;
    }

    public void BeginImport()
    {
        ValidationErrorMessage = null;
        RefreshDrives();
        DiscoveredBackups.Clear();
        SourceRemaps.Clear();
        CurrentStep = SetupWizardStep.ImportMedia;
    }

    public bool TryAddSourceFolder(string folderPath)
    {
        ValidationErrorMessage = null;
        if (!setupService.TryAddSourceFolder(Sources, folderPath, out var error))
        {
            ValidationErrorMessage = error;
            return false;
        }

        return true;
    }

    public void LoadSourceRemaps(IEnumerable<string> sourceFolders)
    {
        SourceRemaps.Clear();
        foreach (var folder in sourceFolders.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            SourceRemaps.Add(new SourceRemap(folder, folder));
        }
    }

    public bool TryUpdateSourceRemap(int index, string newPath)
    {
        ValidationErrorMessage = null;
        if (index < 0 || index >= SourceRemaps.Count)
        {
            ValidationErrorMessage = "Setup_Validation_SelectSourceToRemap".GetLocalizedOrKey();
            return false;
        }

        var remap = SourceRemaps[index];
        if (!setupService.CanRemapSourcePath(remap.OriginalPath, newPath, out var error))
        {
            ValidationErrorMessage = error;
            return false;
        }

        remap.CurrentPath = newPath;
        SourceRemaps[index] = remap;
        SelectedSourceRemap = remap;
        return true;
    }

    public async Task<bool> FinishNewSetupAsync()
    {
        ValidationErrorMessage = null;

        if (Sources.Count == 0)
        {
            ValidationErrorMessage = "Setup_Validation_AddAtLeastOneSource".GetLocalizedOrKey();
            return false;
        }

        var configuration = BuildNewSetupConfiguration();
        if (configuration == null)
        {
            return false;
        }

        if (SelectedTargetKind == MediaTargetKind.LocalDrive)
        {
            if (string.IsNullOrWhiteSpace(configuration.LocalBackupFolder))
            {
                ValidationErrorMessage = "Setup_Validation_SelectTargetDrive".GetLocalizedOrKey();
                return false;
            }

            // Only reject an existing folder when we have not already persisted this setup.
            if (configurationManager.IsConfigured != "1" &&
                !setupService.IsLocalBackupFolderAvailable(configuration.LocalBackupFolder))
            {
                ValidationErrorMessage = "Setup_Validation_TargetContainsBackup".GetLocalizedOrKey();
                return false;
            }
        }

        CurrentStep = SetupWizardStep.Progress;
        IsBusy = true;

        try
        {
            if (configurationManager.IsConfigured != "1")
            {
                setupService.ApplyNewConfiguration(configuration);
            }

            if (SelectedTaskType == TaskType.Manual)
            {
                statusService?.SetSystemStatus(SystemStatus.DEACTIVATED);
                navigationService.NavigateTo(typeof(SettingsViewModel).FullName!, clearNavigation: true);
                return true;
            }

            await orchestrationService.StartAsync(true);
            var firstBackup = await jobService.CreateBackupAsync(BackupTitles.First, "", statusDialog: false);
            if (!firstBackup.Started || firstBackup.Canceled)
            {
                ValidationErrorMessage = "Setup_Validation_FirstBackupFailed".GetLocalizedOrKey();
                CurrentStep = SetupWizardStep.Mode;
                return false;
            }

            navigationService.NavigateTo(typeof(MainViewModel).FullName!, clearNavigation: true);
            return true;
        }
        catch (Exception ex)
        {
            ValidationErrorMessage = ex.Message;
            CurrentStep = SetupWizardStep.Mode;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> FinishImportAsync()
    {
        ValidationErrorMessage = null;
        CurrentStep = SetupWizardStep.Progress;
        IsBusy = true;

        try
        {
            await setupService.RemapSourcesAsync(SourceRemaps.ToList());
            await orchestrationService.StartAsync(true);
            navigationService.NavigateTo(typeof(MainViewModel).FullName!, clearNavigation: true);
            return true;
        }
        catch (Exception ex)
        {
            ValidationErrorMessage = ex.Message;
            CurrentStep = SetupWizardStep.ImportRemap;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectTarget(MediaTargetKind kind)
    {
        SelectedTargetKind = kind;
    }

    [RelayCommand]
    private void SelectImportSource(SetupImportSourceKind kind)
    {
        SelectedImportSourceKind = kind;
    }

    [RelayCommand]
    private void StartNewSetup()
    {
        BeginNewSetup();
    }

    [RelayCommand]
    private void StartImport()
    {
        BeginImport();
    }

    [RelayCommand]
    private async Task AddSourceFolderAsync()
    {
        var folder = await PickFolderAsync();
        if (folder != null)
        {
            TryAddSourceFolder(folder);
        }
    }

    [RelayCommand]
    private void RemoveSourceFolder()
    {
        if (string.IsNullOrEmpty(SelectedSource))
        {
            return;
        }

        Sources.Remove(SelectedSource);
        SelectedSource = null;
    }

    [RelayCommand]
    private void RefreshDrives()
    {
        AvailableDrives.Clear();
        foreach (var drive in SetupDriveItem.GetReadyDrives())
        {
            AvailableDrives.Add(drive);
        }
    }

    [RelayCommand]
    private async Task BrowseExplicitImportPathAsync()
    {
        ValidationErrorMessage = null;
        var folder = await PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        ExplicitImportPath = folder;
        SelectedImportSourceKind = SetupImportSourceKind.ExplicitPath;
    }

    [RelayCommand]
    private async Task RemapSelectedSourceAsync()
    {
        if (SelectedSourceRemap == null)
        {
            ValidationErrorMessage = "Setup_Validation_SelectSourceToRemap".GetLocalizedOrKey();
            return;
        }

        var folder = await PickFolderAsync();
        if (folder == null)
        {
            return;
        }

        var index = SourceRemaps.IndexOf(SelectedSourceRemap);
        TryUpdateSourceRemap(index, folder);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task GoBackAsync()
    {
        ValidationErrorMessage = null;

        // After a database has been imported, going back would leave a half-finished state.
        if (CurrentStep == SetupWizardStep.ImportRemap)
        {
            return;
        }

        CurrentStep = CurrentStep switch
        {
            SetupWizardStep.Sources => SetupWizardStep.Welcome,
            SetupWizardStep.Target => SetupWizardStep.Sources,
            SetupWizardStep.Mode => SetupWizardStep.Target,
            SetupWizardStep.ImportMedia => SetupWizardStep.Welcome,
            SetupWizardStep.ImportSelect => SetupWizardStep.ImportMedia,
            _ => SetupWizardStep.Welcome
        };

        await Task.CompletedTask;
    }

    [RelayCommand]
    private async Task GoNextAsync()
    {
        ValidationErrorMessage = null;

        switch (CurrentStep)
        {
            case SetupWizardStep.Sources:
                if (Sources.Count == 0)
                {
                    ValidationErrorMessage = "Setup_Validation_AddAtLeastOneSource".GetLocalizedOrKey();
                    return;
                }

                CurrentStep = SetupWizardStep.Target;
                break;

            case SetupWizardStep.Target:
                if (!await ValidateTargetAsync())
                {
                    return;
                }

                CurrentStep = SetupWizardStep.Mode;
                break;

            case SetupWizardStep.Mode:
                await FinishNewSetupAsync();
                break;

            case SetupWizardStep.ImportMedia:
                await AdvanceImportMediaAsync();
                break;

            case SetupWizardStep.ImportSelect:
                await ImportSelectedLocalBackupAsync();
                break;

            case SetupWizardStep.ImportRemap:
                await FinishImportAsync();
                break;
        }
    }

    /// <summary>
    /// Runs the test in the background, because a slow or missing server would freeze the window.
    /// The test must not change a property shown in the window.
    /// </summary>
    private async Task<T> TestConnectionAsync<T>(Func<T> test)
    {
        IsTestingConnection = true;
        try
        {
            return await Task.Run(test);
        }
        finally
        {
            IsTestingConnection = false;
        }
    }

    private async Task<bool> ValidateTargetAsync()
    {
        switch (SelectedTargetKind)
        {
            case MediaTargetKind.LocalDrive:
                if (string.IsNullOrWhiteSpace(SelectedDriveRoot))
                {
                    ValidationErrorMessage = "Setup_Validation_SelectTargetDrive".GetLocalizedOrKey();
                    return false;
                }

                var backupFolder = setupService.BuildLocalBackupFolder(SelectedDriveRoot);
                if (!setupService.IsLocalBackupFolderAvailable(backupFolder))
                {
                    ValidationErrorMessage = "Setup_Validation_TargetContainsBackup".GetLocalizedOrKey();
                    return false;
                }

                return true;

            case MediaTargetKind.Unc:
                {
                    var probe = await TestConnectionAsync(() => UncTargetProbe.Probe(UncPath, UncUsername, UncPassword, requireEmptyTarget: false));
                    if (probe.Status == UncProbeStatus.Ok)
                    {
                        UncPath = probe.NormalizedPath;
                        return true;
                    }

                    if (probe.Status == UncProbeStatus.InvalidPath)
                    {
                        ValidationErrorMessage = "Setup_Validation_EnterNetworkPath".GetLocalizedOrKey();
                        return false;
                    }

                    ValidationErrorMessage = string.IsNullOrEmpty(probe.Detail)
                        ? "Setup_Validation_NetworkUnreachable".GetLocalizedOrKey()
                        : string.Format(
                            "Setup_Validation_NetworkUnreachableWithError".GetLocalizedOrKey(),
                            probe.Detail);
                    return false;
                }

            case MediaTargetKind.Ftp:
                try
                {
                    FtpFolder = FtpStorage.GetFtpPath(FtpFolder);
                    if (!int.TryParse(FtpPort, out var port))
                    {
                        ValidationErrorMessage = "Setup_Validation_FtpPortInvalid".GetLocalizedOrKey();
                        return false;
                    }

                    var ok = await TestConnectionAsync(() => FtpStorage.CheckConnection(FtpHost, port, FtpUser, FtpPassword, FtpFolder, FtpEncoding, !FtpEnforceUnencrypted, FtpAllowUntrustedCertificate));
                    if (!ok)
                    {
                        ValidationErrorMessage = "Setup_Validation_FtpDirectoryNotFound".GetLocalizedOrKey();
                        return false;
                    }

                    await presentationService.ShowMessageBoxAsync(
                        "Setup_FtpConnectionSuccessful_Title".GetLocalizedOrKey(),
                        "Setup_FtpConnectionSuccessful_Text".GetLocalizedOrKey(),
                        [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
                        severity: MessageSeverity.Success);
                    return true;
                }
                catch (Exception ex)
                {
                    ValidationErrorMessage = string.Format("Setup_Validation_FtpConnectionFailed".GetLocalizedOrKey(), ex.Message);
                    return false;
                }

            default:
                ValidationErrorMessage = "Setup_Validation_SelectBackupTarget".GetLocalizedOrKey();
                return false;
        }
    }

    private async Task AdvanceImportMediaAsync()
    {
        switch (SelectedImportSourceKind)
        {
            case SetupImportSourceKind.LocalMedia:
                if (SelectedImportDrive == null)
                {
                    ValidationErrorMessage = "Setup_Validation_SelectDeviceWithBackups".GetLocalizedOrKey();
                    return;
                }

                DiscoveredBackups.Clear();
                foreach (var backup in setupService.DiscoverBackupsOnDrive(SelectedImportDrive.RootPath))
                {
                    DiscoveredBackups.Add(backup);
                }

                CurrentStep = SetupWizardStep.ImportSelect;
                break;

            case SetupImportSourceKind.ExplicitPath:
                if (string.IsNullOrWhiteSpace(ExplicitImportPath) ||
                    !setupService.BackupDatabaseExists(ExplicitImportPath))
                {
                    ValidationErrorMessage = "Setup_Validation_NoDatabaseAtPath".GetLocalizedOrKey();
                    return;
                }

                await ImportFromFolderAsync(ExplicitImportPath, SetupImportSourceKind.ExplicitPath);
                break;

            case SetupImportSourceKind.Ftp:
                await ImportFromFtpAsync();
                break;
        }
    }

    private async Task ImportSelectedLocalBackupAsync()
    {
        if (SelectedDiscoveredBackup == null)
        {
            ValidationErrorMessage = "Setup_Validation_SelectBackupToImport".GetLocalizedOrKey();
            return;
        }

        await ImportFromFolderAsync(SelectedDiscoveredBackup.FolderPath, SetupImportSourceKind.LocalMedia);
    }

    private async Task ImportFromFolderAsync(string folderPath, SetupImportSourceKind sourceKind)
    {
        var confirmed = await ConfirmDatabaseReplacementAsync();
        if (!confirmed)
        {
            return;
        }

        CurrentStep = SetupWizardStep.Progress;
        IsBusy = true;

        try
        {
            var sourceDatabase = BackupDatabaseFile.FindInFolder(folderPath)
                ?? throw new FileNotFoundException("Setup_Validation_NoDatabaseAtPath".GetLocalizedOrKey());
            setupService.ReplaceDatabaseWithCopy(sourceDatabase, DatabaseFile);
            await ReinitializeAfterImportAsync();

            configurationManager.BackupFolder = folderPath;
            configurationManager.MediumType = MediaType.LocalDevice;

            if (sourceKind == SetupImportSourceKind.LocalMedia)
            {
                await setupService.ConvertFileTypesForLocalImportAsync();
            }

            PrepareSourceRemapStep();
            CurrentStep = SetupWizardStep.ImportRemap;
        }
        catch (Exception ex)
        {
            ValidationErrorMessage = ex.Message;
            CurrentStep = SetupWizardStep.ImportMedia;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ImportFromFtpAsync()
    {
        try
        {
            ImportFtpFolder = FtpStorage.GetFtpPath(ImportFtpFolder);
            if (!int.TryParse(ImportFtpPort, out var port))
            {
                ValidationErrorMessage = "Setup_Validation_FtpPortInvalid".GetLocalizedOrKey();
                return;
            }

            FtpStorage CreateStorage() => new(
                ImportFtpHost,
                port,
                ImportFtpUser,
                ImportFtpPassword,
                ImportFtpFolder,
                ImportFtpEncoding,
                !ImportFtpEnforceUnencrypted,
                0,
                ImportFtpAllowUntrustedCertificate);

            var hasDatabase = await TestConnectionAsync(() =>
            {
                using var storage = CreateStorage();
                storage.Open();
                return storage.FindDatabaseFile() != null;
            });
            if (!hasDatabase)
            {
                ValidationErrorMessage = "Setup_Validation_NoDatabaseOnFtp".GetLocalizedOrKey();
                return;
            }

            var confirmed = await ConfirmDatabaseReplacementAsync();
            if (!confirmed)
            {
                return;
            }

            CurrentStep = SetupWizardStep.Progress;
            IsBusy = true;

            await Task.Run(() =>
            {
                using var storage = CreateStorage();
                storage.Open();
                BackupDatabaseImport.DownloadFromStorage(storage, DatabaseFile);
            });

            await ReinitializeAfterImportAsync();

            MediaTargetApplier.ApplyFtpTarget(
                configurationManager, ImportFtpHost, ImportFtpPort, ImportFtpUser, ImportFtpPassword,
                ImportFtpFolder, ImportFtpEncoding, ImportFtpEnforceUnencrypted ? "0" : "3", ImportFtpAllowUntrustedCertificate);
            await setupService.ConvertFileTypesForFtpImportAsync();

            PrepareSourceRemapStep();
            CurrentStep = SetupWizardStep.ImportRemap;
        }
        catch (Exception ex)
        {
            ValidationErrorMessage = string.Format("Setup_Validation_FtpImportFailed".GetLocalizedOrKey(), ex.Message);
            CurrentStep = SetupWizardStep.ImportMedia;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void PrepareSourceRemapStep()
    {
        var sources = configurationManager.SourceFolder
            .Split('|', StringSplitOptions.RemoveEmptyEntries);
        LoadSourceRemaps(sources);
    }

    private async Task ReinitializeAfterImportAsync()
    {
        var factory = dbClientFactory ?? App.GetService<IDbClientFactory>();
        await factory.InitializeAsync(DatabaseFile);
        await configurationManager.InitializeAsync();

        // The medium can hold a database of an older release.
        await new DbMigrationService(factory, configurationManager).InitializeAsync();
    }

    private async Task<bool> ConfirmDatabaseReplacementAsync()
    {
        var result = await presentationService.ShowMessageBoxAsync(
            "Setup_ReplaceDatabase_Title".GetLocalizedOrKey(),
            "Setup_ReplaceDatabase_Text".GetLocalizedOrKey(),
            [new UICommand("MsgBox_Yes".GetLocalizedOrKey()), new UICommand("MsgBox_No".GetLocalizedOrKey())],
            defaultCommandIndex: 0,
            cancelCommandIndex: 1,
            severity: MessageSeverity.Warning);

        return result == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary;
    }

    private NewSetupConfiguration? BuildNewSetupConfiguration()
    {
        return SelectedTargetKind switch
        {
            MediaTargetKind.LocalDrive => new NewSetupConfiguration
            {
                SourceFolders = Sources.ToList(),
                TargetKind = MediaTargetKind.LocalDrive,
                LocalBackupFolder = string.IsNullOrWhiteSpace(SelectedDriveRoot)
                    ? null
                    : setupService.BuildLocalBackupFolder(SelectedDriveRoot),
                MediaVolumeSerial = MediaTargetApplier.ResolveVolumeSerial(SelectedDriveRoot),
                TaskType = SelectedTaskType
            },
            MediaTargetKind.Unc => new NewSetupConfiguration
            {
                SourceFolders = Sources.ToList(),
                TargetKind = MediaTargetKind.Unc,
                UncPath = UncPath,
                UncUsername = UncUsername,
                UncPassword = UncPassword,
                TaskType = SelectedTaskType
            },
            MediaTargetKind.Ftp => new NewSetupConfiguration
            {
                SourceFolders = Sources.ToList(),
                TargetKind = MediaTargetKind.Ftp,
                FtpHost = FtpHost,
                FtpPort = FtpPort,
                FtpUser = FtpUser,
                FtpPassword = FtpPassword,
                FtpFolder = FtpFolder,
                FtpEncoding = FtpEncoding,
                FtpEnforceUnencrypted = FtpEnforceUnencrypted,
                FtpAllowUntrustedCertificate = FtpAllowUntrustedCertificate,
                TaskType = SelectedTaskType
            },
            _ => null
        };
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            if (App.MainWindow?.Content == null)
            {
                ValidationErrorMessage = "Setup_Validation_WindowNotReady".GetLocalizedOrKey();
                return null;
            }

            var folderPicker = new FolderPicker(App.MainWindow.AppWindow.Id)
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder
            };

            var folder = await folderPicker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception ex)
        {
            ValidationErrorMessage = string.Format("Setup_Validation_FolderPickerFailed".GetLocalizedOrKey(), ex.Message);
            return null;
        }
    }

    private void UpdateStepPresentation()
    {
        WelcomeVisibility = CurrentStep == SetupWizardStep.Welcome ? Visibility.Visible : Visibility.Collapsed;
        WizardChromeVisibility = CurrentStep == SetupWizardStep.Welcome ? Visibility.Collapsed : Visibility.Visible;
        SourcesVisibility = CurrentStep == SetupWizardStep.Sources ? Visibility.Visible : Visibility.Collapsed;
        TargetVisibility = CurrentStep == SetupWizardStep.Target ? Visibility.Visible : Visibility.Collapsed;
        ModeVisibility = CurrentStep == SetupWizardStep.Mode ? Visibility.Visible : Visibility.Collapsed;
        ImportMediaVisibility = CurrentStep == SetupWizardStep.ImportMedia ? Visibility.Visible : Visibility.Collapsed;
        ImportSelectVisibility = CurrentStep == SetupWizardStep.ImportSelect ? Visibility.Visible : Visibility.Collapsed;
        ImportRemapVisibility = CurrentStep == SetupWizardStep.ImportRemap ? Visibility.Visible : Visibility.Collapsed;
        ProgressVisibility = CurrentStep == SetupWizardStep.Progress ? Visibility.Visible : Visibility.Collapsed;

        BackButtonVisibility = CurrentStep is SetupWizardStep.Welcome or SetupWizardStep.Progress or SetupWizardStep.ImportRemap
            ? Visibility.Collapsed
            : Visibility.Visible;
        NextButtonVisibility = CurrentStep is SetupWizardStep.Welcome or SetupWizardStep.Progress
            ? Visibility.Collapsed
            : Visibility.Visible;

        (Title, Description) = CurrentStep switch
        {
            SetupWizardStep.Welcome => ("", ""),
            SetupWizardStep.Sources => ("Setup_Step_Sources_Title".GetLocalizedOrKey(), "Setup_Step_Sources_Description".GetLocalizedOrKey()),
            SetupWizardStep.Target => ("Setup_Step_Target_Title".GetLocalizedOrKey(), "Setup_Step_Target_Description".GetLocalizedOrKey()),
            SetupWizardStep.Mode => ("Setup_Step_Mode_Title".GetLocalizedOrKey(), "Setup_Step_Mode_Description".GetLocalizedOrKey()),
            SetupWizardStep.ImportMedia => ("Setup_Step_ImportMedia_Title".GetLocalizedOrKey(), "Setup_Step_ImportMedia_Description".GetLocalizedOrKey()),
            SetupWizardStep.ImportSelect => ("Setup_Step_ImportSelect_Title".GetLocalizedOrKey(), "Setup_Step_ImportSelect_Description".GetLocalizedOrKey()),
            SetupWizardStep.ImportRemap => ("Setup_Step_ImportRemap_Title".GetLocalizedOrKey(), "Setup_Step_ImportRemap_Description".GetLocalizedOrKey()),
            SetupWizardStep.Progress => ("Setup_Step_Progress_Title".GetLocalizedOrKey(), "Setup_Step_Progress_Description".GetLocalizedOrKey()),
            _ => ("Setup_Step_Default_Title".GetLocalizedOrKey(), "")
        };

        UpdateTargetVisibility();
        UpdateImportSourceVisibility();
    }

    private void UpdateTargetVisibility()
    {
        LocalTargetVisibility = SelectedTargetKind == MediaTargetKind.LocalDrive ? Visibility.Visible : Visibility.Collapsed;
        UncTargetVisibility = SelectedTargetKind == MediaTargetKind.Unc ? Visibility.Visible : Visibility.Collapsed;
        FtpTargetVisibility = SelectedTargetKind == MediaTargetKind.Ftp ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateImportSourceVisibility()
    {
        LocalImportVisibility = SelectedImportSourceKind == SetupImportSourceKind.LocalMedia ? Visibility.Visible : Visibility.Collapsed;
        FtpImportVisibility = SelectedImportSourceKind == SetupImportSourceKind.Ftp ? Visibility.Visible : Visibility.Collapsed;
        ExplicitImportVisibility = SelectedImportSourceKind == SetupImportSourceKind.ExplicitPath ? Visibility.Visible : Visibility.Collapsed;
    }
}

public sealed class SetupDriveItem
{
    public required string DisplayName
    {
        get; init;
    }

    public required string RootPath
    {
        get; init;
    }

    public required DriveType DriveType
    {
        get; init;
    }

    /// <summary>
    /// Returns the drives that can be selected now. Drives that are not ready are left out.
    /// </summary>
    public static IEnumerable<SetupDriveItem> GetReadyDrives()
    {
        return DriveInfo.GetDrives().Where(drive => drive.IsReady).Select(drive => new SetupDriveItem
        {
            DisplayName = $"{drive.Name} ({SafeVolumeLabel(drive)})",
            RootPath = drive.RootDirectory.FullName,
            DriveType = drive.DriveType
        });
    }

    private static string SafeVolumeLabel(DriveInfo drive)
    {
        try
        {
            return drive.VolumeLabel;
        }
        catch
        {
            return drive.DriveType.ToString();
        }
    }
}
