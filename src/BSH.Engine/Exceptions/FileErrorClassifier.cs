// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Engine.Exceptions;

/// <summary>
/// Finds out why a file failed, so that the shells can explain it to the user.
/// </summary>
public static class FileErrorClassifier
{
    // HRESULT_FROM_WIN32 sets these upper bits. The lower 16 bits hold the Windows error code.
    private const int Win32Facility = unchecked((int)0x80070000);

    /// <summary>
    /// Returns the reason of the first exception in the chain that has a known one.
    /// </summary>
    public static FileErrorReason Classify(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            var reason = ClassifySingle(current);
            if (reason != FileErrorReason.Other)
            {
                return reason;
            }
        }

        return FileErrorReason.Other;
    }

    private static FileErrorReason ClassifySingle(Exception exception) => exception switch
    {
        UnauthorizedAccessException => FileErrorReason.AccessDenied,
        FileNotFoundException or DirectoryNotFoundException => FileErrorReason.NotFound,
        PathTooLongException => FileErrorReason.PathTooLong,
        DeviceNotReadyException => FileErrorReason.DeviceUnavailable,
        IOException when (exception.HResult & ~0xFFFF) == Win32Facility => ClassifyWin32Error(exception.HResult & 0xFFFF),
        _ => FileErrorReason.Other
    };

    private static FileErrorReason ClassifyWin32Error(int errorCode) => errorCode switch
    {
        // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        32 or 33 => FileErrorReason.InUse,

        // ERROR_ACCESS_DENIED
        5 => FileErrorReason.AccessDenied,

        // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
        2 or 3 => FileErrorReason.NotFound,

        // ERROR_FILENAME_EXCED_RANGE
        206 => FileErrorReason.PathTooLong,

        // ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL
        39 or 112 => FileErrorReason.DiskFull,

        // ERROR_NOT_READY, ERROR_BAD_NETPATH, ERROR_DEV_NOT_EXIST, ERROR_UNEXP_NET_ERR,
        // ERROR_NETNAME_DELETED, ERROR_BAD_NET_NAME, ERROR_DEVICE_NOT_CONNECTED, ERROR_NETWORK_UNREACHABLE
        21 or 53 or 55 or 59 or 64 or 67 or 1167 or 1231 => FileErrorReason.DeviceUnavailable,

        _ => FileErrorReason.Other
    };
}
