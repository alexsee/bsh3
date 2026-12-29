// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Helpers;

namespace BSH.MainApp.Models;

public sealed class FileErrorGroup : List<FileErrorItem>
{
    private FileErrorGroup(string key, string glyph, IEnumerable<FileErrorItem> items)
        : base(items)
    {
        Title = $"Status_FileError_{key}_Title".GetLocalizedOrKey();
        Explanation = $"Status_FileError_{key}_Text".GetLocalizedOrKey();
        Glyph = glyph;
    }

    public string Title { get; }

    public string Explanation { get; }

    public string Glyph { get; }

    public static IReadOnlyList<FileErrorGroup> Create(IEnumerable<FileErrorItem> items)
    {
        return items
            .GroupBy(item => (item.IsWholeOperation, Reason: item.IsWholeOperation ? FileErrorReason.Other : item.Reason))
            .OrderByDescending(group => group.Key.IsWholeOperation)
            .ThenBy(group => group.Key.Reason == FileErrorReason.Other)
            .ThenBy(group => group.Key.Reason)
            .Select(group => new FileErrorGroup(
                GetResourceName(group.Key.IsWholeOperation, group.Key.Reason),
                GetGlyph(group.Key.Reason),
                group.OrderBy(item => item.Path, StringComparer.CurrentCultureIgnoreCase)))
            .ToList();
    }

    internal static string GetResourceName(bool isWholeOperation, FileErrorReason reason) =>
        isWholeOperation ? "WholeOperation" : reason.ToString();

    private static string GetGlyph(FileErrorReason reason) => reason switch
    {
        FileErrorReason.InUse => "\uE72E",
        FileErrorReason.AccessDenied => "\uE8D7",
        FileErrorReason.NotFound => "\uE9CE",
        FileErrorReason.PathTooLong => "\uE8AC",
        FileErrorReason.DiskFull => "\uEDA2",
        FileErrorReason.DeviceUnavailable => "\uE8CD",
        _ => "\uE7BA"
    };
}
