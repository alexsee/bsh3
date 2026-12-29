// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using Brightbits.BSH.Engine.Utils;

namespace Brightbits.BSH.Engine.Services.FileCollector;

/// <summary>
/// Converts and matches the two formats of path exclusions. A source-relative rule such as
/// <c>\Data\Cache</c> starts with the folder name of its source. An absolute rule such as
/// <c>C:\Data\Cache</c> was saved by older WinUI versions, and is still used where the
/// source-relative format can't identify a folder.
/// </summary>
public static class ExclusionPath
{
    private static readonly char Separator = PlatformPath.Separator;

    public static bool IsInSources(string path, IEnumerable<string> sources)
    {
        return sources.Any(source => !string.IsNullOrWhiteSpace(source) && IsSameOrBelow(path, source));
    }

    public static string CreateRule(string path, IEnumerable<string> sources)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(sources);

        path = path.TrimEnd(Separator);
        var allSources = sources
            .Where(source => !string.IsNullOrWhiteSpace(source))
            .DistinctBy(source => source.TrimEnd(Separator), PlatformPath.Comparer)
            .ToList();
        var containing = allSources.Where(source => IsSameOrBelow(path, source)).ToList();

        if (containing.Count == 0)
        {
            return null;
        }

        if (containing.Count > 1)
        {
            return path;
        }

        var owner = containing[0];
        var prefixLength = SourceRoot.IsDriveRoot(owner) ? 2 : owner.LastIndexOf(Separator);
        var rule = path[prefixLength..];
        if (rule.Length == 0)
        {
            return null;
        }

        var segments = rule.Trim(Separator).Split(Separator);

        var isAmbiguous = segments.Length == 1
            || allSources.Any(source => source != owner
                && !SourceRoot.IsDriveRoot(source)
                && string.Equals(SourceRoot.GetFolderName(source), segments[0], PlatformPath.Comparison));
        if (!isAmbiguous)
        {
            return rule;
        }

        return IsSameOrBelow(owner, path) ? null : path;
    }

    public static bool ContainsRule(IEnumerable<string> rules, string path, IEnumerable<string> sources)
    {
        var rule = CreateRule(path, sources);
        return rules.Any(existing =>
            string.Equals(existing, path, PlatformPath.Comparison)
            || string.Equals(existing, rule, PlatformPath.Comparison));
    }

    public static string RemapRules(string rules, IReadOnlyCollection<(string OriginalPath, string NewPath)> remaps)
    {
        ArgumentNullException.ThrowIfNull(remaps);

        return string.Join('|', (rules ?? "").Split('|')
            .SelectMany(rule => RemapRule(rule, remaps))
            .Distinct(PlatformPath.Comparer));
    }

    private static List<string> RemapRule(string rule, IEnumerable<(string OriginalPath, string NewPath)> remaps)
    {
        var moved = remaps
            .Where(remap => !string.IsNullOrWhiteSpace(remap.OriginalPath)
                && IsSameOrBelow(rule, remap.OriginalPath)
                && !IsSameOrBelow(remap.OriginalPath, rule))
            .Select(remap => remap.NewPath.TrimEnd(Separator) + rule[remap.OriginalPath.TrimEnd(Separator).Length..])
            .ToList();
        return moved.Count > 0 ? moved : [rule];
    }

    internal static bool IsMatchedByAbsoluteRule(string rule, string root, string path)
    {
        return IsAbsolute(rule)
            && IsSameOrBelow(path, rule)
            && IsSameOrBelow(rule, root)
            && !IsSameOrBelow(root, rule);
    }

    private static bool IsAbsolute(string rule)
    {
        if (!OperatingSystem.IsWindows())
        {
            // Both formats begin with the separator here. The caller also checks that the rule is below a source.
            return rule.StartsWith(Separator);
        }

        return rule.StartsWith(@"\\", StringComparison.Ordinal)
            || (rule.Length > 2 && rule[1] == ':' && rule[2] == Separator);
    }

    private static bool IsSameOrBelow(string path, string parent)
    {
        return (path.TrimEnd(Separator) + Separator)
            .StartsWith(parent.TrimEnd(Separator) + Separator, PlatformPath.Comparison);
    }
}
