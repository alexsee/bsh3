// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Services.FileCollector;

namespace BSH.MainApp.Helpers;

public static class SourceFolderRules
{
    /// <summary>
    /// Adds <paramref name="folderPath"/> to <paramref name="sources"/>, or returns false with an
    /// error message when it cannot be a source.
    /// </summary>
    public static bool TryAddSourceFolder(IList<string> sources, string folderPath, IConfigurationManager configurationManager, out string? error)
    {
        error = null;

        if (!PathRules.TryNormalizeFolderPath(folderPath, out var fullPath))
        {
            error = "Settings_Sources_InvalidPath".GetLocalizedOrKey();
            return false;
        }

        if (PathRules.IsDriveRoot(fullPath))
        {
            error = "Settings_Sources_DriveRootRisky".GetLocalizedOrKey();
            return false;
        }

        var folderName = Path.GetFileName(fullPath);
        if (sources.Any(source =>
            string.Equals(
                Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                folderName,
                StringComparison.OrdinalIgnoreCase)))
        {
            error = "Settings_Sources_SameName".GetLocalizedOrKey();
            return false;
        }

        error = GetStoredNameConflictMessage(sources, fullPath, configurationManager);
        if (error != null)
        {
            return false;
        }

        sources.Add(fullPath);
        return true;
    }

    /// <summary>
    /// Returns an error message when <paramref name="newSource"/> would share a stored
    /// root with a configured source, including top-level folders of whole-drive sources
    /// kept from older versions; otherwise null.
    /// </summary>
    private static string? GetStoredNameConflictMessage(
        IEnumerable<string> sources,
        string newSource,
        IConfigurationManager configurationManager)
    {
        var conflicts = SourceFolders.FindConflictsWithNewSource(sources, newSource, configurationManager);
        if (conflicts.Count == 0)
        {
            return null;
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            "Settings_Sources_StoredNameConflict".GetLocalizedOrKey(),
            string.Join(Environment.NewLine, conflicts));
    }
}
