// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Models;

/// <summary>
/// What happens to the existing backups when the user selects a new backup folder.
/// </summary>
public enum BackupFolderChange
{
    None,
    MoveBackups,
    UseFolder
}
