// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Models;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BSH.MainApp.Utils;

/// <summary>
/// Assigns shell icons to browser file rows. One lookup per extension keeps a large folder
/// from repeating the same shell call for every file.
/// </summary>
internal static class BrowserIconAssignment
{
    /// <summary>
    /// Sets <see cref="FileOrFolderItem.Icon16"/> and <see cref="FileOrFolderItem.Icon64"/>.
    /// Pass <paramref name="displayDpi"/> when the current window scale is known.
    /// </summary>
    public static async Task AssignAsync(IEnumerable<FileOrFolderItem> items, uint? displayDpi = null)
    {
        var icons16 = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
        var icons64 = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (!item.IsFile)
            {
                continue;
            }

            var extension = Path.GetExtension(item.Name);
            if (string.IsNullOrEmpty(extension))
            {
                item.Icon16 = null;
                item.Icon64 = null;
                continue;
            }

            if (!icons16.TryGetValue(extension, out var icon16))
            {
                icon16 = displayDpi is uint dpi
                    ? await FileSystemIconHelpers.GetFileIconAsync(item.Name, 16, dpi)
                    : await FileSystemIconHelpers.GetFileIconAsync(item.Name);
                icons16[extension] = icon16;
            }

            if (!icons64.TryGetValue(extension, out var icon64))
            {
                icon64 = displayDpi is uint dpi
                    ? await FileSystemIconHelpers.GetFileIconAsync(item.Name, 64, dpi)
                    : await FileSystemIconHelpers.GetFileIconAsync(item.Name, 64);
                icons64[extension] = icon64;
            }

            item.Icon16 = icon16;
            item.Icon64 = icon64;
        }
    }
}
