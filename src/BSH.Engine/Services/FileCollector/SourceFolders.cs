// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Services.FileCollector;

/// <summary>
/// Expands configured backup sources into the folders a backup stores as units,
/// and finds sources whose files would share a stored root (#787).
/// </summary>
public static class SourceFolders
{
    private static readonly ILogger _logger = Log.ForContext(typeof(SourceFolders));

    /// <summary>
    /// Returns the folders that a backup stores as units. A whole-drive source is
    /// replaced by its top-level folders, without system, temporary and junction folders
    /// and without the folders the user excluded. Other sources are always returned.
    /// </summary>
    /// <exception cref="IOException">A whole-drive source can't be read.</exception>
    public static List<string> Expand(IEnumerable<string> sources, IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var sourceList = sources.ToList();
        var pathExclusion = new PathFolderExclusion(configurationManager);
        var maskExclusion = new MaskFolderExclusion(configurationManager);
        var namedRoots = sourceList
            .Where(source => !SourceRoot.IsDriveRoot(source))
            .Select(SourceRoot.GetStoredRootName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return Expand(sourceList, configurationManager, IsExcludedByUser);

        bool IsExcludedByUser(string drive, DirectoryInfo folder)
        {
            if (maskExclusion.IsFolderFiltered(drive, folder))
            {
                return true;
            }

            // A source-relative rule also empties a selected source with the same folder name.
            // Keep the folder so that the backup reports the shared root instead of
            // silently skipping both.
            return namedRoots.Contains(folder.Name)
                ? pathExclusion.IsFilteredByAbsoluteRule(drive, folder)
                : pathExclusion.IsFolderFiltered(drive, folder);
        }
    }

    private static List<string> Expand(
        IEnumerable<string> sources,
        IConfigurationManager configurationManager,
        Func<string, DirectoryInfo, bool> isExcludedByUser)
    {
        var folderList = new List<string>();
        IFolderExclusion[] driveRootExclusions =
        [
            new ReparsePointFolderExclusion(),
            new SystemFolderExclusion(configurationManager),
            new TemporaryFolderExclusion()
        ];

        foreach (var source in sources)
        {
            if (!SourceRoot.IsDriveRoot(source))
            {
                // single folder
                folderList.Add(source);
                continue;
            }

            // entire drive; "B:" alone would mean the current directory on B:
            var folder = source.TrimEnd('\\') + "\\";
            foreach (var subFolder in Directory.GetDirectories(folder))
            {
                try
                {
                    var folderInfo = new DirectoryInfo(subFolder);
                    if (driveRootExclusions.Any(exclusion => exclusion.IsFolderFiltered(folder, folderInfo))
                        || isExcludedByUser(folder, folderInfo))
                    {
                        continue;
                    }

                    folderList.Add(subFolder);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Could not obtain directory information for {Dir}; directory will be ignored.", subFolder);
                }
            }
        }

        return folderList;
    }

    /// <summary>
    /// Returns the folders that would share a stored root with <paramref name="newSource"/>
    /// if it were added to <paramref name="sources"/>. Collisions among the existing
    /// sources alone are ignored. Whole drives that can't be read are skipped, because the
    /// backup checks again when it starts. Top-level folders the user excluded still count,
    /// because removing the exclusion later would make both folders share the stored root.
    /// </summary>
    /// <returns>The conflicting folders of the other sources; empty when the source can be added.</returns>
    public static IReadOnlyList<string> FindConflictsWithNewSource(
        IEnumerable<string> sources,
        string newSource,
        IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(newSource);

        var newFolders = ExpandReadable([newSource], configurationManager);
        var otherFolders = ExpandReadable(sources, configurationManager);

        return SourceRoot.FindCollisions(newFolders.Concat(otherFolders))
            .Where(group => group.Any(folder => newFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)))
            .SelectMany(group => group)
            .Where(folder => !newFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    private static List<string> ExpandReadable(IEnumerable<string> sources, IConfigurationManager configurationManager)
    {
        var folders = new List<string>();
        foreach (var source in sources.Where(source => !string.IsNullOrWhiteSpace(source)))
        {
            try
            {
                folders.AddRange(Expand([source], configurationManager, (_, _) => false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Warning(ex, "Source {Source} could not be read for the collision check.", source);
            }
        }

        return folders;
    }
}
