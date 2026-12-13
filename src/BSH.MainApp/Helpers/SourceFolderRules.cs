// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Services.FileCollector;

namespace BSH.MainApp.Helpers;

public static class SourceFolderRules
{
    /// <summary>
    /// Returns an error message when <paramref name="newSource"/> would share a stored
    /// root with a configured source, including top-level folders of whole-drive sources
    /// kept from older versions; otherwise null.
    /// </summary>
    public static string? GetStoredNameConflictMessage(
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
