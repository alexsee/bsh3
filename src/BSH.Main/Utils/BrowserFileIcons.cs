// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using static Brightbits.BSH.Engine.Win32Stuff;

namespace BSH.Main.Utils;

/// <summary>
/// Shell type names for the WinForms backup browser.
/// Lookup uses file attributes only, so ordinary files share one query per extension.
/// </summary>
internal static class BrowserFileIcons
{
    private static readonly Dictionary<string, string> TypeNames = new(StringComparer.OrdinalIgnoreCase);

    internal static int TypeNameLookupCount
    {
        get; private set;
    }

    internal static void ResetCache()
    {
        TypeNames.Clear();
        TypeNameLookupCount = 0;
    }

    /// <summary>
    /// Returns the shell type name for <paramref name="fileName"/>, caching by extension.
    /// Files without an extension share the shell's generic file type name.
    /// </summary>
    public static string GetTypeName(string fileName)
    {
        var extension = Path.GetExtension(fileName) ?? string.Empty;
        if (TypeNames.TryGetValue(extension, out var cached))
        {
            return cached;
        }

        TypeNameLookupCount++;
        var typeName = QueryTypeName(extension);
        TypeNames[extension] = typeName;
        return typeName;
    }

    private static string QueryTypeName(string extension)
    {
        // The shell needs a non-empty name. Any name without an extension yields the generic type.
        var lookupName = extension.Length == 0 ? "file" : extension;

        if (SHGetFileInfo(
                lookupName,
                FILE_ATTRIBUTE_NORMAL,
                out var info,
                (uint)Marshal.SizeOf(typeof(SHFILEINFO)),
                (uint)(SHGFI.SHGFI_TYPENAME | SHGFI.SHGFI_USEFILEATTRIBUTES)) != 0)
        {
            return info.szTypeName ?? string.Empty;
        }

        return string.Empty;
    }
}
