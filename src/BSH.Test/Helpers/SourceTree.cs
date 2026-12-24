// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using NUnit.Framework;

namespace BSH.Test.Helpers;

/// <summary>
/// Locates application sources for tests that read XAML or resource files.
/// </summary>
internal static class SourceTree
{
    /// <summary>
    /// Finds the BSH.MainApp project. Build output and app data can contain a folder with the
    /// same name, so only the folder with the project file counts.
    /// </summary>
    public static string LocateMainAppRoot()
    {
        // The current directory covers runners that execute a copy of the test assembly.
        foreach (var start in new[] { TestContext.CurrentContext.TestDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "BSH.MainApp");
                if (File.Exists(Path.Combine(candidate, "BSH.MainApp.csproj")))
                {
                    return candidate;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the BSH.MainApp project.");
    }
}
