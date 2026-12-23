// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Contracts;
using BSH.MainApp.Models;

namespace BSH.MainApp.Contracts.Services;

public interface ISwitchStorageService
{
    bool LocalTargetContainsBackupData(string driveRoot);

    /// <summary>
    /// Changes the target without moving to a new medium. Returns false if there are still backups.
    /// </summary>
    Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget);

    /// <inheritdoc cref="Brightbits.BSH.Engine.Contracts.Services.IBackupService.ChangeTargetAsync"/>
    Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget);

    /// <inheritdoc cref="Brightbits.BSH.Engine.Contracts.Services.IBackupService.MoveBackupFolderAsync"/>
    Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget);

    Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial, bool updateOldMedium);

    Task SwitchToUncAsync(SwitchStorageUncTarget unc, bool updateOldMedium);

    Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp, bool updateOldMedium);
}
