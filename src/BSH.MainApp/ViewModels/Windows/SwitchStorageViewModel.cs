// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Serilog;

namespace BSH.MainApp.ViewModels.Windows;

public partial class SwitchStorageViewModel : ObservableObject
{
    private readonly ISwitchStorageService switchStorageService;

    public TaskCompletionSource<bool> TaskCompletionSource { get; } = new();

    /// <summary>
    /// Asks the user to continue although the old medium could not be updated. Set by the window.
    /// </summary>
    public Func<Task<bool>> ConfirmWithoutOldMediumAsync { get; set; } = () => Task.FromResult(false);

    /// <summary>
    /// The window stays open during the switch, because a running switch cannot be canceled.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsSwitching { get; set; }

    public bool CanEdit => !IsSwitching;

    /// <summary>
    /// Says what the switch is doing. Null while nothing is running or the user is asked a question.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    public partial string? ProgressText { get; set; }

    public bool HasProgress => ProgressText != null;

    public ObservableCollection<SetupDriveItem> AvailableDrives { get; } = new();

    public IReadOnlyList<MediaTargetOption> MediumOptions
    {
        get;
    } =
    [
        new(MediaTargetKind.LocalDrive, "SwitchStorage_LocalDrive".GetLocalizedOrKey()),
        new(MediaTargetKind.Ftp, "SwitchStorage_FtpServer".GetLocalizedOrKey()),
        new(MediaTargetKind.Unc, "Setup_Target_Unc_Title".GetLocalizedOrKey()),
    ];

    public IReadOnlyList<string> FtpEncodings { get; } = ["ISO-8859-1", "UTF-8"];

    [ObservableProperty]
    public partial MediaTargetOption? SelectedMedium { get; set; }

    [ObservableProperty]
    public partial Visibility LocalTargetVisibility { get; set; } = Visibility.Visible;

    [ObservableProperty]
    public partial Visibility FtpTargetVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility UncTargetVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial SetupDriveItem? SelectedDrive { get; set; }

    [ObservableProperty]
    public partial string UncPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UncUsername { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UncPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpHost { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpPort { get; set; } = "21";

    [ObservableProperty]
    public partial string FtpUser { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FtpEncoding { get; set; } = "UTF-8";

    [ObservableProperty]
    public partial bool FtpEnforceUnencrypted { get; set; }

    [ObservableProperty]
    public partial bool FtpAllowUntrustedCertificate { get; set; }

    partial void OnFtpHostChanged(string value) => FtpAllowUntrustedCertificate = false;

    partial void OnFtpPortChanged(string value) => FtpAllowUntrustedCertificate = false;

    [ObservableProperty]
    public partial string? ValidationErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectionSuccess))]
    public partial string? ConnectionSuccessMessage { get; set; }

    public bool HasConnectionSuccess => !string.IsNullOrEmpty(ConnectionSuccessMessage);

    public SwitchStorageViewModel(ISwitchStorageService switchStorageService)
    {
        this.switchStorageService = switchStorageService;
    }

    public void Initialize()
    {
        RefreshDrives();
        SelectedMedium = MediumOptions[0];
        UpdateTargetVisibility();
    }

    partial void OnSelectedMediumChanged(MediaTargetOption? value)
    {
        UpdateTargetVisibility();
        ClearMessages();
    }

    private void ClearMessages()
    {
        ValidationErrorMessage = null;
        ConnectionSuccessMessage = null;
    }

    [RelayCommand]
    private void RefreshDrives()
    {
        AvailableDrives.Clear();
        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.IsReady))
        {
            AvailableDrives.Add(new SetupDriveItem
            {
                DisplayName = $"{drive.Name} ({SafeVolumeLabel(drive)})",
                RootPath = drive.RootDirectory.FullName,
                DriveType = drive.DriveType
            });
        }
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        ClearMessages();

        switch (SelectedMedium?.Kind)
        {
            case MediaTargetKind.LocalDrive:
                if (SelectedDrive == null)
                {
                    ValidationErrorMessage = "SwitchStorage_SelectDriveRequired".GetLocalizedOrKey();
                    return;
                }

                var driveRoot = SelectedDrive.RootPath;
                await SwitchAsync(
                    () => switchStorageService.LocalTargetContainsBackupData(driveRoot)
                        ? "SwitchStorage_MediumNotEmpty".GetLocalizedOrKey()
                        : null,
                    async updateOldMedium => await switchStorageService.SwitchToLocalAsync(
                        driveRoot,
                        await Task.Run(() => MediaTargetApplier.ResolveVolumeSerial(driveRoot)),
                        updateOldMedium));
                return;

            case MediaTargetKind.Unc:
                // The check runs in the background, where it must not change a property shown in the window.
                UncPath = UncPath.Trim().Replace('/', '\\');
                await SwitchAsync(
                    () => TryValidateUnc(requireEmptyTarget: true, out var error) ? null : error,
                    updateOldMedium => switchStorageService.SwitchToUncAsync(CreateUncTarget(), updateOldMedium));
                return;

            case MediaTargetKind.Ftp:
                // The check runs in the background, where it must not change a property shown in the window.
                FtpFolder = FtpStorage.GetFtpPath(FtpFolder);
                await SwitchAsync(
                    () => TryOpenFtp(requireEmptyTarget: true, out var error) ? null : error,
                    updateOldMedium => switchStorageService.SwitchToFtpAsync(CreateFtpTarget(), updateOldMedium));
                return;

            default:
                ValidationErrorMessage = "Setup_Validation_SelectBackupTarget".GetLocalizedOrKey();
                return;
        }
    }

    /// <summary>
    /// Checks the new medium and switches to it. Closes the window only after a successful switch,
    /// so the user can read the error and try again.
    /// </summary>
    /// <param name="findProblem">Returns why the new medium cannot be used, or null. Runs in the background.</param>
    private async Task SwitchAsync(Func<string?> findProblem, Func<bool, Task> switchMedium)
    {
        IsSwitching = true;
        try
        {
            ProgressText = "SwitchStorage_Progress_Checking".GetLocalizedOrKey();
            var problem = await Task.Run(findProblem);
            if (problem != null)
            {
                ValidationErrorMessage = problem;
                return;
            }

            ProgressText = "SwitchStorage_Progress_Switching".GetLocalizedOrKey();
            try
            {
                await switchMedium(true);
            }
            catch (OldMediumNotUpdatedException)
            {
                ProgressText = null;
                if (!await ConfirmWithoutOldMediumAsync())
                {
                    return;
                }

                ProgressText = "SwitchStorage_Progress_Switching".GetLocalizedOrKey();
                await switchMedium(false);
            }
        }
        catch (TaskRunningException)
        {
            ValidationErrorMessage = "SwitchStorage_JobRunning".GetLocalizedOrKey();
            return;
        }
        catch (MediumNotEmptyException)
        {
            ValidationErrorMessage = "SwitchStorage_MediumNotEmpty".GetLocalizedOrKey();
            return;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The backup medium could not be switched.");
            ValidationErrorMessage = string.Format("SwitchStorage_Failed".GetLocalizedOrKey(), ex.Message);
            return;
        }
        finally
        {
            ProgressText = null;
            IsSwitching = false;
        }

        TaskCompletionSource.TrySetResult(true);
    }

    [RelayCommand]
    private void TestUncConnection()
    {
        ClearMessages();
        if (TryValidateUnc(requireEmptyTarget: false, out var error))
        {
            ConnectionSuccessMessage = "SwitchStorage_NetworkConnectionSuccessful".GetLocalizedOrKey();
        }
        else
        {
            ValidationErrorMessage = error;
        }
    }

    [RelayCommand]
    private void TestFtpConnection()
    {
        ClearMessages();
        if (TryOpenFtp(requireEmptyTarget: false, out var error))
        {
            ConnectionSuccessMessage = "SwitchStorage_FtpConnectionSuccessful".GetLocalizedOrKey();
        }
        else
        {
            ValidationErrorMessage = error;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    private bool CanCancel() => !IsSwitching;

    private bool TryValidateUnc(bool requireEmptyTarget, out string? error)
    {
        error = null;

        var probe = UncTargetProbe.Probe(UncPath, UncUsername, UncPassword, requireEmptyTarget);
        switch (probe.Status)
        {
            case UncProbeStatus.Ok:
                UncPath = probe.NormalizedPath;
                return true;

            case UncProbeStatus.InvalidPath:
                error = "Setup_Validation_EnterNetworkPath".GetLocalizedOrKey();
                return false;

            case UncProbeStatus.ContainsBackupData:
                error = "SwitchStorage_MediumNotEmpty".GetLocalizedOrKey();
                return false;

            default:
                error = string.IsNullOrEmpty(probe.Detail)
                    ? "Setup_Validation_NetworkUnreachable".GetLocalizedOrKey()
                    : string.Format(
                        "Setup_Validation_NetworkUnreachableWithError".GetLocalizedOrKey(),
                        probe.Detail);
                return false;
        }
    }

    private bool TryOpenFtp(bool requireEmptyTarget, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(FtpHost) || string.IsNullOrWhiteSpace(FtpUser))
        {
            error = "SwitchStorage_FtpHostUserRequired".GetLocalizedOrKey();
            return false;
        }

        if (!int.TryParse(FtpPort, out var port))
        {
            error = "SwitchStorage_FtpPortInvalid".GetLocalizedOrKey();
            return false;
        }

        try
        {
            FtpFolder = FtpStorage.GetFtpPath(FtpFolder);

            using var storage = new FtpStorage(
                FtpHost,
                port,
                FtpUser,
                FtpPassword,
                FtpFolder,
                string.IsNullOrWhiteSpace(FtpEncoding) ? "UTF-8" : FtpEncoding,
                !FtpEnforceUnencrypted,
                0,
                FtpAllowUntrustedCertificate);
            storage.Open();

            if (requireEmptyTarget && storage.FindDatabaseFile() != null)
            {
                error = "SwitchStorage_MediumNotEmpty".GetLocalizedOrKey();
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = string.Format("SwitchStorage_FtpConnectionFailed".GetLocalizedOrKey(), ex.Message);
            return false;
        }
    }

    private SwitchStorageUncTarget CreateUncTarget()
    {
        return new SwitchStorageUncTarget(
            UncPath.Trim().Replace('/', '\\'),
            UncUsername ?? "",
            UncPassword ?? "");
    }

    private SwitchStorageFtpTarget CreateFtpTarget()
    {
        return new SwitchStorageFtpTarget(
            FtpHost,
            string.IsNullOrWhiteSpace(FtpPort) ? "21" : FtpPort,
            FtpUser,
            FtpPassword,
            FtpFolder,
            string.IsNullOrWhiteSpace(FtpEncoding) ? "UTF-8" : FtpEncoding,
            FtpEnforceUnencrypted,
            FtpAllowUntrustedCertificate);
    }

    private void UpdateTargetVisibility()
    {
        var kind = SelectedMedium?.Kind;
        LocalTargetVisibility = kind == MediaTargetKind.LocalDrive ? Visibility.Visible : Visibility.Collapsed;
        FtpTargetVisibility = kind == MediaTargetKind.Ftp ? Visibility.Visible : Visibility.Collapsed;
        UncTargetVisibility = kind == MediaTargetKind.Unc ? Visibility.Visible : Visibility.Collapsed;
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

public sealed record MediaTargetOption(MediaTargetKind Kind, string DisplayName)
{
    public override string ToString() => DisplayName;
}
