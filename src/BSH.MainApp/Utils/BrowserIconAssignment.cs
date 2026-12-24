// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Models;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BSH.MainApp.Utils;

/// <summary>
/// Assigns shell icons to browser file rows. One lookup per extension keeps a large folder
/// from repeating a failed shell call for every file; the shared icon cache keeps only successes.
/// </summary>
internal static class BrowserIconAssignment
{
    /// <summary>
    /// Assigns icons for the current window scale. <paramref name="scale"/> is the XAML rasterization scale.
    /// </summary>
    public static Task AssignForDisplayScaleAsync(IEnumerable<FileOrFolderItem> items, double scale)
    {
        var dpi = (uint)Math.Round(scale * 96);
        return AssignAsync(items, dpi);
    }

    /// <summary>
    /// Sets <see cref="FileOrFolderItem.Icon16"/> and <see cref="FileOrFolderItem.Icon64"/>.
    /// Pass <paramref name="displayDpi"/> when the current window scale is known.
    /// </summary>
    public static async Task AssignAsync(IEnumerable<FileOrFolderItem> items, uint? displayDpi = null)
    {
        var dpi = displayDpi ?? FileSystemIconHelpers.CurrentDisplayDpi();
        var icons = new Dictionary<string, (BitmapSource? Icon16, BitmapSource? Icon64)>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items.Where(x => x.IsFile))
        {
            var extension = Path.GetExtension(item.Name) ?? string.Empty;
            if (!icons.TryGetValue(extension, out var pair))
            {
                pair = (
                    await FileSystemIconHelpers.GetFileIconAsync(item.Name, 16, dpi),
                    await FileSystemIconHelpers.GetFileIconAsync(item.Name, 64, dpi));
                icons[extension] = pair;
            }

            (item.Icon16, item.Icon64) = pair;
        }
    }
}
