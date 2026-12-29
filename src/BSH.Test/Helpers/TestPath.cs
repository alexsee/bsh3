// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace BSH.Test.Helpers;

/// <summary>
/// Lets the engine tests keep their Windows paths when they run on Linux and macOS.
/// </summary>
internal static class TestPath
{
    /// <summary>
    /// Returns the path in capital letters, which means the same folder except on Linux. There it stays unchanged.
    /// </summary>
    public static string WithOtherCase(string path) => OperatingSystem.IsLinux() ? path : path.ToUpperInvariant();

    /// <summary>
    /// Returns the path unchanged on Windows. Elsewhere, <c>D:\Docs\a.txt</c> becomes <c>/D/Docs/a.txt</c>.
    /// A test that needs a whole drive or a network path is ignored there, because neither exists.
    /// </summary>
    /// <param name="path">One path, or several that are separated by <c>|</c> or <c>&gt;</c>.</param>
    public static string Native(string path)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrEmpty(path))
        {
            return path;
        }

        if (path.Split('|', '>').Any(part => Regex.IsMatch(part, @"^([A-Za-z]:\\?$|\\\\[^\\])")))
        {
            Assert.Ignore($"'{path}' exists only on Windows.");
        }

        return Regex.Replace(path, @"(^|[|>'])([A-Za-z]):\\", @"$1\$2\").Replace('\\', '/');
    }
}
