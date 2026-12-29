// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Brightbits.BSH.Engine.Utils;

/// <summary>
/// File functions that .NET does not offer on Linux and macOS. They use the native library of the .NET
/// runtime, because the structures and constants of the C library differ between systems.
/// </summary>
internal static class UnixFile
{
    private const string NativeLibrary = "libSystem.Native";
    private const int FileTypeMask = 0xF000;
    private const int RegularFile = 0x8000;

    /// <summary>
    /// Returns false for symbolic links, pipes, sockets, and devices. Reading a pipe would block forever.
    /// </summary>
    /// <exception cref="FileNotFoundException">The file was deleted in the meantime.</exception>
    public static bool IsRegularFile(string path)
    {
        if (LStat(path, out var status) != 0)
        {
            const int ENOENT = 2;
            if (Marshal.GetLastPInvokeError() == ENOENT)
            {
                throw new FileNotFoundException(null, path);
            }

            throw new IOException($"Could not read the type of '{path}' (error {Marshal.GetLastPInvokeError()}).");
        }

        return (status.Mode & FileTypeMask) == RegularFile;
    }

    /// <summary>
    /// Writes the entries of a folder to the disk, so a power loss cannot undo a rename.
    /// </summary>
    public static void FlushDirectory(string path)
    {
        using var handle = Open(path, flags: 0, mode: 0);
        if (handle.IsInvalid || FSync(handle) != 0)
        {
            throw new IOException($"Could not write the folder '{path}' to the disk (error {Marshal.GetLastPInvokeError()}).");
        }
    }

    // The runtime fills a larger structure. Only the start is used here.
    [StructLayout(LayoutKind.Sequential, Size = 256)]
    private struct FileStatus
    {
        public int Flags;
        public int Mode;
    }

    [DllImport(NativeLibrary, EntryPoint = "SystemNative_LStat", SetLastError = true)]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out FileStatus status);

    [DllImport(NativeLibrary, EntryPoint = "SystemNative_Open", SetLastError = true)]
    private static extern SafeFileHandle Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, int mode);

    [DllImport(NativeLibrary, EntryPoint = "SystemNative_FSync", SetLastError = true)]
    private static extern int FSync(SafeFileHandle handle);
}
