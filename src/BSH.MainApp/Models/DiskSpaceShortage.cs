// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Models;

/// <summary>
/// Describes why a backup ran out of space.
/// </summary>
/// <param name="IsBackupLocationFull">False when this computer has no space left for temporary files.</param>
/// <param name="RequiredBytes">Estimated space the backup needs, or 0 when unknown.</param>
/// <param name="FreeBytes">Free space at the backup location, or 0 when unknown.</param>
public sealed record DiskSpaceShortage(bool IsBackupLocationFull, long RequiredBytes, long FreeBytes);
