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

public static class SourceFolders
{
    private static readonly ILogger _logger = Log.ForContext(typeof(SourceFolders));

    public static List<string> Expand(IEnumerable<string> sources, IConfigurationManager configurationManager)
    {
        return Expand(sources, CreateExclusions(configurationManager));
    }

    public static List<string> Expand(IEnumerable<string> sources, IReadOnlyCollection<IFolderExclusion> exclusions)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(exclusions);

        var sourceList = sources.ToList();
        var namedRoots = sourceList
            .Where(source => !SourceRoot.IsDriveRoot(source))
            .Select(SourceRoot.GetStoredRootName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return Expand(sourceList, (drive, folder) => exclusions.Any(exclusion => IsExcluded(exclusion, drive, folder)));

        bool IsExcluded(IFolderExclusion exclusion, string drive, DirectoryInfo folder)
        {
            return exclusion is PathFolderExclusion pathExclusion && namedRoots.Contains(folder.Name)
                ? pathExclusion.IsFilteredByAbsoluteRule(drive, folder)
                : exclusion.IsFolderFiltered(drive, folder);
        }
    }

    public static List<IFolderExclusion> CreateExclusions(IConfigurationManager configurationManager) =>
    [
        new PathFolderExclusion(configurationManager),
        new MaskFolderExclusion(configurationManager),
        .. CreateSystemExclusions(configurationManager)
    ];

    private static IFolderExclusion[] CreateSystemExclusions(IConfigurationManager configurationManager) =>
    [
        new ReparsePointFolderExclusion(),
        new SystemFolderExclusion(configurationManager),
        new TemporaryFolderExclusion()
    ];

    private static List<string> Expand(IEnumerable<string> sources, Func<string, DirectoryInfo, bool> isExcluded)
    {
        var folderList = new List<string>();

        foreach (var source in sources)
        {
            if (!SourceRoot.IsDriveRoot(source))
            {
                folderList.Add(source);
                continue;
            }

            // entire drive; "B:" alone would mean the current directory on B:
            var folder = source.TrimEnd(PlatformPath.Separator) + PlatformPath.Root;
            foreach (var subFolder in Directory.GetDirectories(folder))
            {
                try
                {
                    var folderInfo = new DirectoryInfo(subFolder);
                    if (isExcluded(folder, folderInfo))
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
        var exclusions = CreateSystemExclusions(configurationManager);
        var folders = new List<string>();
        foreach (var source in sources.Where(source => !string.IsNullOrWhiteSpace(source)))
        {
            try
            {
                folders.AddRange(Expand([source], (drive, folder) => Array.Exists(exclusions, exclusion => exclusion.IsFolderFiltered(drive, folder))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Warning(ex, "Source {Source} could not be read for the collision check.", source);
            }
        }

        return folders;
    }
}
