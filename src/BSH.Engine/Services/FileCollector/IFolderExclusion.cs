// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Services.FileCollector;

/// <summary>
/// Implementations read their settings when they are created, so a change during a backup
/// applies to the next one.
/// </summary>
public interface IFolderExclusion
{
    bool IsFolderFiltered(string root, DirectoryInfo directory);
}

public class PathFolderExclusion(IConfigurationManager configurationManager) : IFolderExclusion
{
    private static readonly ILogger _logger = Log.ForContext<PathFolderExclusion>();
    private readonly string[] excludeFolders = ExclusionSetting.Split(configurationManager.ExcludeFolder);

    public bool IsFolderFiltered(string root, DirectoryInfo directory)
    {
        foreach (var entry in excludeFolders)
        {
            // check if source folder (for drive backup)
            if (("\\" + Path.GetFileName(directory.FullName) + "\\").StartsWith(entry + "\\", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Debug("{FolderName} was ignored due to root folder path filter.", directory.FullName);
                return true;
            }

            if (("\\" + Path.Combine(Path.GetFileName(root), IOUtils.GetRelativeFolder(directory.FullName, root)) + "\\").StartsWith(entry + "\\", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Debug("{FolderName} was ignored due to folder path filter.", directory.FullName);
                return true;
            }
        }

        return IsFilteredByAbsoluteRule(root, directory);
    }

    internal bool IsFilteredByAbsoluteRule(string root, DirectoryInfo directory)
    {
        if (Array.Exists(excludeFolders, entry => ExclusionPath.IsMatchedByAbsoluteRule(entry, root, directory.FullName)))
        {
            _logger.Debug("{FolderName} was ignored due to absolute folder path filter.", directory.FullName);
            return true;
        }

        return false;
    }
}

public class MaskFolderExclusion(IConfigurationManager configurationManager) : IFolderExclusion
{
    private static readonly ILogger _logger = Log.ForContext<MaskFolderExclusion>();
    private readonly string pattern = configurationManager.ExcludeMask;
    private readonly ExclusionMask _mask = new();

    public bool IsFolderFiltered(string root, DirectoryInfo directory)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        if (_mask.IsMatch(pattern, directory.FullName))
        {
            _logger.Debug("{FolderName} was ignored due to regex path filter.", directory.FullName);
            return true;
        }

        return false;
    }
}

public class ReparsePointFolderExclusion() : IFolderExclusion
{
    public bool IsFolderFiltered(string root, DirectoryInfo directory) => (directory.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
}

public class SystemFolderExclusion(IConfigurationManager configurationManager) : IFolderExclusion
{
    private readonly bool includeSystemFolders = configurationManager.IncludeSystemFolders == "1";

    public bool IsFolderFiltered(string root, DirectoryInfo directory)
    {
        if (includeSystemFolders)
        {
            return false;
        }

        return (directory.Attributes & FileAttributes.System) == FileAttributes.System;
    }
}

public class TemporaryFolderExclusion() : IFolderExclusion
{
    public bool IsFolderFiltered(string root, DirectoryInfo directory) => (directory.Attributes & FileAttributes.Temporary) == FileAttributes.Temporary;
}
