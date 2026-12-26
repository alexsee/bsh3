// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Models;

/// <summary>
/// Why a file could not be processed. The values are stored with the last backup result, so do not renumber them.
/// </summary>
public enum FileErrorReason
{
    Other = 0,
    InUse = 1,
    AccessDenied = 2,
    NotFound = 3,
    PathTooLong = 4,
    DiskFull = 5,
    DeviceUnavailable = 6
}
