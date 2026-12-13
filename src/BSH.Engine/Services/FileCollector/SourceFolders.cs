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
    /// replaced by its top-level folders, without system, temporary and junction folders.
    /// </summary>
    /// <exception cref="IOException">A whole-drive source can't be read.</exception>
    public static List<string> Expand(IEnumerable<string> sources, IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var folderList = new List<string>();
        IFolderExclusion[] driveRootExclusions =
        [
            new ReparsePointFolderExclusion(),
            new SystemFolderExclusion(configurationManager),
            new TemporaryFolderExclusion()
        ];

        foreach (var folder in sources)
        {
            if (!SourceRoot.IsDriveRoot(folder))
            {
                // single folder
                folderList.Add(folder);
                continue;
            }

            // entire drive
            foreach (var subFolder in Directory.GetDirectories(folder))
            {
                try
                {
                    var folderInfo = new DirectoryInfo(subFolder);
                    if (driveRootExclusions.Any(exclusion => exclusion.IsFolderFiltered(folder, folderInfo)))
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
    /// backup checks again when it starts.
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
            // "B:" alone means the current directory on B:, so enumerate the drive root instead.
            var folder = SourceRoot.IsDriveRoot(source) ? source.TrimEnd('\\') + "\\" : source;
            try
            {
                folders.AddRange(Expand([folder], configurationManager));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Warning(ex, "Source {Source} could not be read for the collision check.", source);
            }
        }

        return folders;
    }
}
