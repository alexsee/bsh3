// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Brightbits.BSH.Engine.Utils;

/// <summary>
/// Maps backup source folders to the stored root, the first segment of a stored
/// path such as <c>\Eigene Bilder\RAW\</c>. The stored root is only the last folder
/// name of the source, so different sources can share it. A whole-drive source is
/// expanded into its top-level folders, and each of those becomes a stored root.
/// </summary>
public static class SourceRoot
{
    private const char Separator = '\\';

    public static bool IsDriveRoot(string source)
    {
        var trimmed = source?.TrimEnd(Separator) ?? "";
        return trimmed.Length == 2 && trimmed[1] == ':';
    }

    public static string GetFolderName(string source)
    {
        var trimmed = source.TrimEnd(Separator);
        return trimmed[(trimmed.LastIndexOf(Separator) + 1)..];
    }

    public static string GetStoredRootName(string source)
    {
        return Path.GetFileName(source);
    }

    public static IReadOnlyList<string> GetStoredRootNames(string source, IEnumerable<string> backupFolders)
    {
        IEnumerable<string> folders = [source];
        if (IsDriveRoot(source))
        {
            var drive = source.TrimEnd(Separator) + Separator;
            folders = backupFolders.Where(folder =>
                folder.StartsWith(drive, StringComparison.OrdinalIgnoreCase) && !folder[drive.Length..].Contains(Separator));
        }

        return folders.Select(GetStoredRootName).Where(root => !string.IsNullOrEmpty(root)).ToList();
    }

    public static IReadOnlyList<IReadOnlyList<string>> FindCollisions(IEnumerable<string> folders)
    {
        return folders
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(GetStoredRootName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => (IReadOnlyList<string>)group.ToList())
            .ToList();
    }

    public static IReadOnlyList<string> GetOriginalFolderCandidates(IEnumerable<string> sources, string storedFolder)
    {
        var relative = (storedFolder ?? "").Trim(Separator);
        var parts = relative.Split(Separator, 2);
        var rootName = parts[0];
        var remainder = parts.Length > 1 ? parts[1] : "";

        if (string.IsNullOrEmpty(rootName))
        {
            return [];
        }

        var candidates = new List<string>();
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                continue;
            }

            if (IsDriveRoot(source))
            {
                candidates.Add(Path.Combine(source.TrimEnd(Separator) + Separator, relative));
            }
            else if (string.Equals(Path.GetFileName(source.TrimEnd(Separator)), rootName, StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(Path.Combine(source, remainder));
            }
        }

        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
