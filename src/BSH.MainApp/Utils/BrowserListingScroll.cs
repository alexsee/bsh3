// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Controls;

namespace BSH.MainApp.Utils;

/// <summary>
/// Keeps the backup browser list at the same offset when a reload replaces the rows.
/// </summary>
internal static class BrowserListingScroll
{
    /// <summary>
    /// Current vertical offset of <paramref name="list"/>, or 0 when the list has no scroll viewer yet.
    /// </summary>
    public static double CaptureOffset(ListView list)
    {
        return list.FindDescendant<ScrollViewer>()?.VerticalOffset ?? 0;
    }

    /// <summary>
    /// Restores <paramref name="offset"/> after the rows were replaced. A top-of-list offset needs no restore.
    /// </summary>
    public static void RestoreOffset(ListView list, double offset)
    {
        if (offset <= 0)
        {
            return;
        }

        // The reset scrolls the list to the top. Lay out the new rows first, because
        // ChangeView limits the offset to the current scroll range.
        list.UpdateLayout();
        list.FindDescendant<ScrollViewer>()?.ChangeView(null, offset, null, disableAnimation: true);

        // Apply the offset now, so a reload that follows at once does not read the top position.
        list.UpdateLayout();
    }
}
