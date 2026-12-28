// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Brightbits.BSH.Engine;

namespace BSH.MainApp.Utils;

/// <summary>
/// File type names as Windows Explorer shows them, in the language of Windows.
/// Lookup uses file attributes only, so the file does not have to exist.
/// </summary>
public static class FileTypeNames
{
    private static readonly ConcurrentDictionary<string, string> cachedNames = new(StringComparer.OrdinalIgnoreCase);

    public static string GetTypeName(string? fileName) =>
        cachedNames.GetOrAdd(Path.GetExtension(fileName) ?? string.Empty, QueryTypeName);

    private static string QueryTypeName(string extension)
    {
        // The shell needs a non-empty name. Any name without an extension yields the generic type.
        var lookupName = extension.Length == 0 ? "file" : extension;
        var result = Win32Stuff.SHGetFileInfo(
            lookupName,
            Win32Stuff.FILE_ATTRIBUTE_NORMAL,
            out var info,
            (uint)Marshal.SizeOf<Win32Stuff.SHFILEINFO>(),
            (uint)(Win32Stuff.SHGFI.SHGFI_TYPENAME | Win32Stuff.SHGFI.SHGFI_USEFILEATTRIBUTES));

        return result == 0 ? string.Empty : info.szTypeName ?? string.Empty;
    }
}
