// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using BSH.MainApp.Models;

namespace BSH.MainApp.Helpers;

public static class BrowserItemSorter
{
    public static IReadOnlyList<FileOrFolderItem> Sort(
        IEnumerable<FileOrFolderItem> items,
        BrowserSortColumn column,
        bool descending)
    {
        var names = StringComparer.Create(
            CultureInfo.CurrentCulture,
            CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
        var foldersFirst = items.OrderBy(x => x.IsFile);
        var sorted = column switch
        {
            BrowserSortColumn.LastModified => ThenBy(foldersFirst, x => x.IsFile ? x.FileDateModified : default, null, descending),
            BrowserSortColumn.Size => ThenBy(foldersFirst, x => x.IsFile ? x.FileSize : 0, null, descending),
            _ => ThenBy(foldersFirst, x => x.Name, names, descending)
        };

        return sorted
            .ThenBy(x => x.Name, names)
            .ThenBy(x => x.FullPath, names)
            .ToList();
    }

    public static IEnumerable<(int Start, int Length)> FindRanges(
        IReadOnlyList<FileOrFolderItem> items,
        IEnumerable<FileOrFolderItem> wanted)
    {
        var wantedItems = wanted.ToHashSet();
        var length = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (wantedItems.Contains(items[i]))
            {
                length++;
                continue;
            }

            if (length > 0)
            {
                yield return (i - length, length);
                length = 0;
            }
        }

        if (length > 0)
        {
            yield return (items.Count - length, length);
        }
    }

    private static IOrderedEnumerable<FileOrFolderItem> ThenBy<TKey>(
        IOrderedEnumerable<FileOrFolderItem> items,
        Func<FileOrFolderItem, TKey> key,
        IComparer<TKey>? comparer,
        bool descending) =>
        descending ? items.ThenByDescending(key, comparer) : items.ThenBy(key, comparer);
}
