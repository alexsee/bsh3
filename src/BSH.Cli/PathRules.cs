// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Utils;

namespace Brightbits.BSH.Cli;

/// <summary>
/// Checks the folders the user types before they are saved.
/// </summary>
public static class PathRules
{
    /// <summary>
    /// Returns the full path without a trailing separator. A source with one would have no stored name.
    /// </summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new CliException("A path is empty.");
        }

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (fullPath.Contains('|'))
        {
            throw new CliException($"Paths with the character | are not supported: {fullPath}");
        }

        return fullPath;
    }

    /// <summary>
    /// Returns true when both paths lead to the same folder or the first lies below the second.
    /// </summary>
    public static bool IsSameOrBelow(string path, string folder)
    {
        path = ResolveLinks(path);
        folder = ResolveLinks(folder);
        return string.Equals(path, folder, PlatformPath.Comparison)
            || path.StartsWith(folder.TrimEnd(PlatformPath.Separator) + PlatformPath.Root, PlatformPath.Comparison);
    }

    /// <summary>
    /// Follows the symbolic links of every folder in the path. Parts that do not exist stay as they are.
    /// </summary>
    private static string ResolveLinks(string path)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent == null)
        {
            return path;
        }

        var resolved = Path.Combine(ResolveLinks(parent), Path.GetFileName(path));
        var folder = new DirectoryInfo(resolved);
        var target = folder.Exists ? folder.ResolveLinkTarget(returnFinalTarget: true)?.FullName : null;

        // The target can contain links itself.
        return target == null ? resolved : ResolveLinks(Path.TrimEndingDirectorySeparator(target));
    }
}
