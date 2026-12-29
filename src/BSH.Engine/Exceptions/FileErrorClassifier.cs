// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Engine.Exceptions;

public static class FileErrorClassifier
{
    private const int Win32HResultPrefix = unchecked((int)0x80070000);
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorAccessDenied = 5;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorFileNameTooLong = 206;
    private const int ErrorHandleDiskFull = 39;
    private const int ErrorDiskFull = 112;
    private const int ErrorNotReady = 21;
    private const int ErrorBadNetworkPath = 53;
    private const int ErrorDeviceNoLongerExists = 55;
    private const int ErrorUnexpectedNetworkError = 59;
    private const int ErrorNetworkNameDeleted = 64;
    private const int ErrorBadNetworkName = 67;
    private const int ErrorDeviceNotConnected = 1167;
    private const int ErrorNetworkUnreachable = 1231;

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
        IOException when (exception.HResult & ~0xFFFF) == Win32HResultPrefix => ClassifyWin32Error(exception.HResult & 0xFFFF),
        _ => FileErrorReason.Other
    };

    private static FileErrorReason ClassifyWin32Error(int errorCode) => errorCode switch
    {
        ErrorSharingViolation or ErrorLockViolation => FileErrorReason.InUse,

        ErrorAccessDenied => FileErrorReason.AccessDenied,

        ErrorFileNotFound or ErrorPathNotFound => FileErrorReason.NotFound,

        ErrorFileNameTooLong => FileErrorReason.PathTooLong,

        ErrorHandleDiskFull or ErrorDiskFull => FileErrorReason.DiskFull,

        ErrorNotReady or ErrorBadNetworkPath or ErrorDeviceNoLongerExists or ErrorUnexpectedNetworkError
            or ErrorNetworkNameDeleted or ErrorBadNetworkName or ErrorDeviceNotConnected or ErrorNetworkUnreachable => FileErrorReason.DeviceUnavailable,

        _ => FileErrorReason.Other
    };
}
