// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;

namespace BSH.MainApp.Services;

public sealed class SwitchStorageService : ISwitchStorageService
{
    private readonly IBackupService backupService;
    private readonly ISetupService setupService;

    public SwitchStorageService(
        IBackupService backupService,
        ISetupService setupService)
    {
        this.backupService = backupService;
        this.setupService = setupService;
    }

    public bool LocalTargetContainsBackupData(string driveRoot)
    {
        var backupFolder = setupService.BuildLocalBackupFolder(driveRoot);
        return BackupDatabaseFile.FindInFolder(backupFolder) != null;
    }

    public Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget)
    {
        return backupService.TryChangeTargetWithoutBackupsAsync(applyTarget);
    }

    public Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget)
    {
        return backupService.ChangeTargetAsync(applyTarget);
    }

    public Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget)
    {
        return backupService.MoveBackupFolderAsync(newFolder, applyTarget);
    }

    public Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial, bool updateOldMedium)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driveRoot);

        var backupFolder = setupService.BuildLocalBackupFolder(driveRoot);
        return backupService.SwitchMediumAsync(configuration =>
            MediaTargetApplier.ApplyLocalTarget(configuration, backupFolder, mediaVolumeSerial), updateOldMedium);
    }

    public Task SwitchToUncAsync(SwitchStorageUncTarget unc, bool updateOldMedium)
    {
        ArgumentNullException.ThrowIfNull(unc);

        return backupService.SwitchMediumAsync(configuration =>
            MediaTargetApplier.ApplyUncTarget(configuration, unc.Path, unc.Username, unc.Password), updateOldMedium);
    }

    public Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp, bool updateOldMedium)
    {
        ArgumentNullException.ThrowIfNull(ftp);

        return backupService.SwitchMediumAsync(configuration =>
            MediaTargetApplier.ApplyFtpTarget(
                configuration,
                ftp.Host,
                ftp.Port,
                ftp.User,
                ftp.Password,
                ftp.Folder,
                string.IsNullOrWhiteSpace(ftp.Encoding) ? "UTF8" : ftp.Encoding,
                encryptionMode: ftp.EnforceUnencrypted ? "0" : "3",
                allowUntrustedCertificate: ftp.AllowUntrustedCertificate), updateOldMedium);
    }
}
