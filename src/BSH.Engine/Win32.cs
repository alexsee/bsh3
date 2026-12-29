// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Utils;
using Microsoft.Win32.SafeHandles;
using Serilog;

namespace Brightbits.BSH.Engine;

public class Win32Stuff
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(
        string PathName,
        StringBuilder VolumeNameBuffer,
        UInt32 VolumeNameSize,
        ref UInt32 VolumeSerialNumber,
        ref UInt32 MaximumComponentLength,
        ref UInt32 FileSystemFlags,
        StringBuilder FileSystemNameBuffer,
        UInt32 FileSystemNameSize);

    public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    public const uint SHGFI_DISPLAYNAME = 0x000000200;     // get display name

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    public static extern int SHGetFileInfo(string pszPath, uint dwFileAttributes,
        out SHFILEINFO psfi, uint cbFileInfo, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [Flags]
    public enum SHGFI : uint
    {
        SHGFI_ICON = 0x000000100,
        SHGFI_DISPLAYNAME = 0x000000200,
        SHGFI_TYPENAME = 0x000000400,
        SHGFI_ATTRIBUTES = 0x000000800,
        SHGFI_ICONLOCATION = 0x000001000,
        SHGFI_EXETYPE = 0x000002000,
        SHGFI_SYSICONINDEX = 0x000004000,
        SHGFI_LINKOVERLAY = 0x000008000,
        SHGFI_SELECTED = 0x000010000,
        SHGFI_ATTR_SPECIFIED = 0x000020000,
        SHGFI_LARGEICON = 0x000000000,
        SHGFI_SMALLICON = 0x000000001,
        SHGFI_OPENICON = 0x000000002,
        SHGFI_SHELLICONSIZE = 0x000000004,
        SHGFI_PIDL = 0x000000008,
        SHGFI_USEFILEATTRIBUTES = 0x000000010,
        SHGFI_ADDOVERLAYS = 0x000000020,
        SHGFI_OVERLAYINDEX = 0x000000040
    }

    [DllImport("mpr.dll")]
    public static extern int WNetAddConnection2(NetResource netResource, string password, string username, int flags);

    [DllImport("mpr.dll")]
    public static extern int WNetCancelConnection2(string name, int flags, bool force);

    [StructLayout(LayoutKind.Sequential)]
    public class NetResource
    {
        public ResourceScope Scope;
        public ResourceType ResourceType;
        public ResourceDisplaytype DisplayType;
        public int Usage;
        public string LocalName;
        public string RemoteName;
        public string Comment;
        public string Provider;
    }

    public enum ResourceScope : int
    {
        Connected = 1,
        GlobalNetwork,
        Remembered,
        Recent,
        Context
    };

    public enum ResourceType : int
    {
        Any = 0,
        Disk = 1,
        Print = 2,
        Reserved = 8,
    }

    public enum ResourceDisplaytype : int
    {
        Generic = 0x0,
        Domain = 0x01,
        Server = 0x02,
        Share = 0x03,
        File = 0x04,
        Group = 0x05,
        Network = 0x06,
        Root = 0x07,
        Shareadmin = 0x08,
        Directory = 0x09,
        Tree = 0x0a,
        Ndscontainer = 0x0b
    }

    public static string GetDisplayName(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        SHFILEINFO shfi;
        if (0 != SHGetFileInfo(path, FILE_ATTRIBUTE_NORMAL, out shfi,
            (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_DISPLAYNAME))
        {
            return shfi.szDisplayName;
        }
        return null;
    }

    /// <summary>
    /// Returns true when a folder can have a shell display name that differs from
    /// its file-system name. Ordinary folders skip the slow SHGetFileInfo lookup.
    /// </summary>
    public static bool DirectoryMayHaveAlternateDisplayName(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            return File.Exists(Path.Combine(path, "desktop.ini"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to the shell lookup so a transient attribute read cannot
            // drop a localized or junction display name.
            return true;
        }
    }

    public static string GetVolumeSerial(string pathName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        uint serial_number = 0;
        uint max_component_length = 0;
        var sb_volume_name = new StringBuilder(256);
        var file_system_flags = new UInt32();
        var sb_file_system_name = new StringBuilder(256);

        if (!GetVolumeInformation(pathName, sb_volume_name,
            (UInt32)sb_volume_name.Capacity, ref serial_number,
            ref max_component_length, ref file_system_flags,
            sb_file_system_name,
            (UInt32)sb_file_system_name.Capacity))
        {
            return null;
        }
        else
        {
            return serial_number.ToString();
        }
    }

    /// <summary>
    /// Prevents automatic sleep until the returned request is disposed. Unlike SetThreadExecutionState,
    /// the request does not belong to a thread, so a job can end on another thread than it started on.
    /// </summary>
    /// <returns>The request, or null if Windows rejected it.</returns>
    public static IDisposable KeepSystemAwake()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var context = new REASON_CONTEXT
        {
            Version = POWER_REQUEST_CONTEXT_VERSION,
            Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING,
            SimpleReasonString = "Backup Service Home"
        };

        var request = PowerCreateRequest(ref context);
        if (!request.IsInvalid && PowerSetRequest(request, PowerRequestSystemRequired))
        {
            return request;
        }

        Log.Warning("Automatic sleep could not be prevented (error {ErrorCode}).", Marshal.GetLastWin32Error());
        request.Dispose();
        return null;
    }

    private const uint POWER_REQUEST_CONTEXT_VERSION = 0;
    private const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x1;
    private const int PowerRequestSystemRequired = 1;

    // The native structure ends with a union whose larger member is not used here.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct REASON_CONTEXT
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string SimpleReasonString;
    }

    private sealed class PowerRequestHandle() : SafeHandleMinusOneIsInvalid(ownsHandle: true)
    {
        protected override bool ReleaseHandle()
        {
            PowerClearRequest(handle, PowerRequestSystemRequired);
            return CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern PowerRequestHandle PowerCreateRequest(ref REASON_CONTEXT context);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerSetRequest(PowerRequestHandle powerRequest, int requestType);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerClearRequest(IntPtr powerRequest, int requestType);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    public static List<ExplorerWindow> GetWindowsExplorerPaths()
    {
        var result = new List<ExplorerWindow>();

        var t = Type.GetTypeFromProgID("Shell.Application");
        dynamic o = Activator.CreateInstance(t);

        try
        {
            var ws = o.Windows();
            for (var i = 0; i < ws.Count; i++)
            {
                var ie = ws.Item(i);

                if (ie == null)
                {
                    continue;
                }

                var path = System.IO.Path.GetFileName((string)ie.FullName);
                if (path.ToLower() == "explorer.exe" && !string.IsNullOrEmpty(ie.LocationURL))
                {
                    var location = new Uri(ie.LocationURL).LocalPath;
                    result.Add(new ExplorerWindow(location, ie.document.folder.title));
                }
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(o);
        }

        return result;
    }

    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string existingFileName, string newFileName, uint flags);

    /// <summary>
    /// Moves a file within a volume, replaces an existing target, and returns only after Windows has
    /// written the move to the disk. <see cref="File.Move(string, string, bool)"/> does not wait for that.
    /// </summary>
    public static void MoveFileWriteThrough(string sourceFile, string targetFile)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Move(sourceFile, targetFile, overwrite: true);
            UnixFile.FlushDirectory(Path.GetDirectoryName(Path.GetFullPath(targetFile)));
            return;
        }

        const uint MOVEFILE_REPLACE_EXISTING = 0x1;
        const uint MOVEFILE_WRITE_THROUGH = 0x8;

        if (!MoveFileEx(ToExtendedPath(sourceFile), ToExtendedPath(targetFile), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
        {
            var error = Marshal.GetLastWin32Error();
            throw new IOException(
                $"Could not replace '{targetFile}': {new Win32Exception(error).Message}",
                unchecked((int)0x80070000) | error);
        }
    }

    /// <summary>
    /// Adds the prefix that allows paths longer than 260 characters.
    /// </summary>
    private static string ToExtendedPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return fullPath;
        }

        return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath[2..]
            : @"\\?\" + fullPath;
    }

    public static bool IsDiskFull(Exception ex)
    {
        if (!OperatingSystem.IsWindows())
        {
            const int ENOSPC = 28;
            return ex is IOException && ex.HResult == ENOSPC;
        }

        const int HR_ERROR_HANDLE_DISK_FULL = unchecked((int)0x80070027);
        const int HR_ERROR_DISK_FULL = unchecked((int)0x80070070);

        return ex.HResult == HR_ERROR_HANDLE_DISK_FULL
            || ex.HResult == HR_ERROR_DISK_FULL;
    }
}