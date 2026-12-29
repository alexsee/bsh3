// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;

namespace Brightbits.BSH.Engine.Utils;

/// <summary>
/// Path rules of the operating system. Stored paths use the separator of the system that made the
/// backup, so a backup can only be used on the same kind of system. On Linux and macOS a backslash is a
/// valid character in a file name and must never be treated as a separator.
/// </summary>
public static class PlatformPath
{
    public static readonly char Separator = Path.DirectorySeparatorChar;

    /// <summary>
    /// The separator as text. This is also the stored path of the whole backup.
    /// </summary>
    public static readonly string Root = Separator.ToString();

    /// <summary>
    /// Linux distinguishes <c>Docs</c> and <c>docs</c>. Windows and macOS do not by default.
    /// </summary>
    public static readonly StringComparison Comparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public static readonly StringComparer Comparer = StringComparer.FromComparison(Comparison);

    /// <summary>
    /// SQL expression for the separator.
    /// </summary>
    internal static readonly string SqlSeparator = $"char({(int)Separator})";

    internal static readonly string SqlCollation = OperatingSystem.IsLinux() ? "" : " COLLATE NOCASE";
}
