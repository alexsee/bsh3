// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Services.FileCollector;

internal static class ExclusionSetting
{
    public static string[] Split(string value) => string.IsNullOrEmpty(value) ? [] : value.Split('|');
}

/// <summary>
/// Implementations read their settings when they are created, so a change during a backup
/// applies to the next one.
/// </summary>
public interface IFileExclusion
{
    bool IsFileExcluded(FileTableRow file);
}

public class DatabaseFileExclusion : IFileExclusion
{
    public bool IsFileExcluded(FileTableRow file)
    {
        var appDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Alexosoft", "Backup Service Home 3") + PlatformPath.Separator;
        return file.FileNamePath().StartsWith(appDataFolder, PlatformPath.Comparison);
    }
}

public class PathFileExclusion(IConfigurationManager configurationManager) : IFileExclusion
{
    private readonly string[] excludeFolders = ExclusionSetting.Split(configurationManager.ExcludeFolder);
    private static readonly ILogger _logger = Log.ForContext<PathFileExclusion>();

    public bool IsFileExcluded(FileTableRow file)
    {
        if (Array.Exists(excludeFolders, entry => (PlatformPath.Root + Path.Combine(Path.GetFileName(file.FileRoot), file.FilePath) + PlatformPath.Root).StartsWith(entry + PlatformPath.Root, PlatformPath.Comparison)))
        {
            _logger.Debug("{FileName} was ignored due to file path filter.", file.FileNamePath());
            return true;
        }

        var folder = Path.GetDirectoryName(file.FileNamePath());
        if (Array.Exists(excludeFolders, entry => ExclusionPath.IsMatchedByAbsoluteRule(entry, file.FileRoot, folder)))
        {
            _logger.Debug("{FileName} was ignored due to absolute file path filter.", file.FileNamePath());
            return true;
        }

        return false;
    }
}

public class TypeFileExclusion(IConfigurationManager configurationManager) : IFileExclusion
{
    private readonly string[] excludeFileTypes = ExclusionSetting.Split(configurationManager.ExcludeFileTypes);
    private static readonly ILogger _logger = Log.ForContext<TypeFileExclusion>();

    public bool IsFileExcluded(FileTableRow file)
    {
        foreach (var entry in excludeFileTypes)
        {
            var fileExt = Path.GetExtension(file.FileNamePath());

            if (string.Equals("." + entry, fileExt, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Debug("{FileName} was ignored due to file extension filter.", file.FileNamePath());
                return true;
            }
        }

        return false;
    }
}

public class SizeFileExclusion(IConfigurationManager configurationManager) : IFileExclusion
{
    private readonly string maxFileSize = configurationManager.ExcludeFileBigger;
    private static readonly ILogger _logger = Log.ForContext<SizeFileExclusion>();

    public bool IsFileExcluded(FileTableRow file)
    {
        // ExcludeFileBigger has always been entered and stored as megabytes.
        if (MaxFileSize.TryGetBytes(maxFileSize, out var limitBytes) && file.FileSize > limitBytes)
        {
            _logger.Debug("{FileName} was ignored due to file size filter.", file.FileNamePath());
            return true;
        }

        return false;
    }
}

public class MaskFileExclusion(IConfigurationManager configurationManager) : IFileExclusion
{
    private static readonly ILogger _logger = Log.ForContext<MaskFileExclusion>();
    private readonly ExclusionMask _mask = new(configurationManager.ExcludeMask);

    public bool IsFileExcluded(FileTableRow file)
    {
        var path = file.FileNamePath();
        if (_mask.IsMatch(path))
        {
            _logger.Debug("{FileName} was ignored due to regex filter.", path);
            return true;
        }

        return false;
    }
}

public class NameFileExclusion(IConfigurationManager configurationManager) : IFileExclusion
{
    private readonly string[] excludeFiles = ExclusionSetting.Split(configurationManager.ExcludeFile);
    private static readonly ILogger _logger = Log.ForContext<NameFileExclusion>();

    public bool IsFileExcluded(FileTableRow file)
    {
        if (Array.Exists(excludeFiles, entry => file.FileNamePath().EndsWith(entry, PlatformPath.Comparison)))
        {
            _logger.Debug("{FileName} was ignored due to file name filter.", file.FileNamePath());
            return true;
        }

        return false;
    }
}
