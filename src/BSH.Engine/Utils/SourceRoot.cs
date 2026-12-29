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
    private static readonly char Separator = PlatformPath.Separator;

    /// <summary>
    /// Returns true when the source is a whole drive, such as <c>B:\</c>.
    /// </summary>
    public static bool IsDriveRoot(string source)
    {
        var trimmed = source?.TrimEnd(Separator) ?? "";
        return OperatingSystem.IsWindows() && trimmed.Length == 2 && trimmed[1] == ':';
    }

    /// <summary>
    /// Returns the last folder name of a source, also for network paths. Trailing separators are ignored,
    /// unlike in <see cref="GetStoredRootName"/>.
    /// </summary>
    public static string GetFolderName(string source)
    {
        var trimmed = source.TrimEnd(Separator);
        return trimmed[(trimmed.LastIndexOf(Separator) + 1)..];
    }

    /// <summary>
    /// Returns the stored root name of a source folder that is backed up as a unit,
    /// exactly as <c>BackupJob</c> derives it (a trailing separator yields an empty root).
    /// </summary>
    public static string GetStoredRootName(string source)
    {
        return Path.GetFileName(source);
    }

    /// <summary>
    /// Returns the stored roots that a source has in a backup. A whole-drive source has one for each of
    /// its top-level folders in that backup. An empty root is left out, because it matches every path.
    /// </summary>
    /// <param name="source">Configured source.</param>
    /// <param name="backupFolders">Expanded source folders of the backup.</param>
    public static IReadOnlyList<string> GetStoredRootNames(string source, IEnumerable<string> backupFolders)
    {
        IEnumerable<string> folders = [source];
        if (IsDriveRoot(source))
        {
            var drive = source.TrimEnd(Separator) + Separator;
            folders = backupFolders.Where(folder =>
                folder.StartsWith(drive, PlatformPath.Comparison) && !folder[drive.Length..].Contains(Separator));
        }

        return folders.Select(GetStoredRootName).Where(root => !string.IsNullOrEmpty(root)).ToList();
    }

    /// <summary>
    /// Returns the groups of source folders that would be stored under the same root.
    /// The folders must already be expanded (no whole-drive sources).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> FindCollisions(IEnumerable<string> folders)
    {
        return folders
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(GetStoredRootName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => (IReadOnlyList<string>)group.ToList())
            .ToList();
    }

    /// <summary>
    /// Returns every original folder a stored folder path can belong to. A named source
    /// matches when its folder name equals the stored root. A whole-drive source
    /// matches every stored root, because each top-level folder was its own root.
    /// More than one result means the original location is ambiguous.
    /// </summary>
    /// <param name="sources">Source folders of the backup version.</param>
    /// <param name="storedFolder">Stored folder path, such as <c>\Eigene Bilder\RAW\</c>.</param>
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
            else if (string.Equals(Path.GetFileName(source.TrimEnd(Separator)), rootName, PlatformPath.Comparison))
            {
                candidates.Add(Path.Combine(source, remainder));
            }
        }

        return candidates.Distinct(PlatformPath.Comparer).ToList();
    }
}
