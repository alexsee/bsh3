// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using BSH.MainApp.Models;

namespace BSH.MainApp.Helpers;

/// <summary>
/// Describes the sort state of a column header in the backup browser.
/// </summary>
public static class BrowserColumnHeader
{
    public const string AscendingGlyph = "\uE70E";
    public const string DescendingGlyph = "\uE70D";

    public static string GetSortGlyph(BrowserSortColumn column, BrowserSortColumn sortColumn, bool descending)
    {
        if (column != sortColumn)
        {
            return string.Empty;
        }

        return descending ? DescendingGlyph : AscendingGlyph;
    }

    /// <summary>
    /// The name for screen readers, which cannot see the arrow.
    /// </summary>
    public static string GetAccessibleName(
        string labelKey,
        BrowserSortColumn column,
        BrowserSortColumn sortColumn,
        bool descending)
    {
        var label = labelKey.GetLocalizedOrKey();
        if (column != sortColumn)
        {
            return label;
        }

        return descending
            ? Format("Browser_Column_SortedDescending", "{0}, sorted descending", label)
            : Format("Browser_Column_SortedAscending", "{0}, sorted ascending", label);
    }

    private static string Format(string key, string fallback, string label) =>
        string.Format(CultureInfo.CurrentCulture, key.GetLocalizedOr(fallback), label);
}
