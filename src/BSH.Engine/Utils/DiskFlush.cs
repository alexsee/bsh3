// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;

namespace Brightbits.BSH.Engine.Utils;

/// <summary>
/// Writes a copied file from the Windows cache to the disk. Until then, a power loss can destroy a file
/// that Windows already reported as copied.
/// </summary>
internal static class DiskFlush
{
    private const int ErrorSharingViolation = unchecked((int)0x80070020);
    private const int Attempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    /// <exception cref="IOException">The file is missing, in use, or could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException"></exception>
    public static void Flush(string path)
    {
        var attributes = File.GetAttributes(path);
        var isReadOnly = attributes.HasFlag(FileAttributes.ReadOnly);
        if (isReadOnly)
        {
            // Windows only flushes files that are open for writing.
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }

        try
        {
            using var stream = OpenForFlush(path);
            stream.Flush(flushToDisk: true);
        }
        finally
        {
            if (isReadOnly)
            {
                File.SetAttributes(path, attributes);
            }
        }
    }

    public static bool IsSharingViolation(Exception ex) => ex is IOException && ex.HResult == ErrorSharingViolation;

    private static FileStream OpenForFlush(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException ex) when (IsSharingViolation(ex) && attempt < Attempts)
            {
                // Virus scanners open new files for a short time.
                Thread.Sleep(RetryDelay);
            }
        }
    }
}
