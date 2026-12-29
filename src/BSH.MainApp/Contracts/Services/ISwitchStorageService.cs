// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Contracts;
using BSH.MainApp.Models;

namespace BSH.MainApp.Contracts.Services;

public interface ISwitchStorageService
{
    bool LocalTargetContainsBackupData(string driveRoot);

    Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget);

    Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget);

    Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget);

    Task SwitchToLocalAsync(string driveRoot, string? mediaVolumeSerial, bool updateOldMedium);

    Task SwitchToUncAsync(SwitchStorageUncTarget unc, bool updateOldMedium);

    Task SwitchToFtpAsync(SwitchStorageFtpTarget ftp, bool updateOldMedium);
}
