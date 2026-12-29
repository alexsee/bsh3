// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Runtime.InteropServices;
using Serilog;

namespace Brightbits.BSH.Engine.Utils;

/// <summary>
/// Reads the type of a file, which .NET does not offer on Linux and macOS. It uses the native library of the .NET
/// runtime, because the structures of the C library differ between systems.
/// </summary>
internal static class UnixFile
{
    private const int FileTypeMask = 0xF000;
    private const int RegularFile = 0x8000;
    private const int Folder = 0x4000;

    /// <summary>
    /// Returns false for symbolic links, pipes, sockets, and devices, because reading a pipe would block forever.
    /// Also returns false if the entry was deleted in the meantime.
    /// </summary>
    public static bool IsRegularFileOrFolder(string path)
    {
        if (LStat(path, out var status) != 0)
        {
            const int ENOENT = 2;
            var error = Marshal.GetLastPInvokeError();
            return error == ENOENT ? false : throw new IOException($"Could not read the type of '{path}' (error {error}).");
        }

        if ((status.Mode & FileTypeMask) is RegularFile or Folder)
        {
            return true;
        }

        Log.Debug("{Path} is a symbolic link or special file and is not backed up.", path);
        return false;
    }

    // The runtime fills a larger structure. Only the start is used here.
    [StructLayout(LayoutKind.Sequential, Size = 256)]
    private struct FileStatus
    {
        public int Flags;
        public int Mode;
    }

    [DllImport("libSystem.Native", EntryPoint = "SystemNative_LStat", SetLastError = true)]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out FileStatus status);
}
