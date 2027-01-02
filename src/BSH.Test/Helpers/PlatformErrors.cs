// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace BSH.Test.Helpers;

internal static class PlatformErrors
{
    /// <summary>
    /// The error code that .NET reports for a full disk on this system.
    /// </summary>
    public static readonly int DiskFull = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;
}
