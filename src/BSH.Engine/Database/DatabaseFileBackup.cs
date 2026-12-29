// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.IO;

namespace Brightbits.BSH.Engine.Database;

public static class DatabaseFileBackup
{
    public static string CreateTimestampedCopy(string databaseFile, DateTime timestamp)
    {
        if (string.IsNullOrWhiteSpace(databaseFile))
        {
            throw new ArgumentException("A database path is required.", nameof(databaseFile));
        }

        if (!File.Exists(databaseFile))
        {
            throw new FileNotFoundException("The database file does not exist.", databaseFile);
        }

        var backupPath = NextAvailablePath(databaseFile, timestamp);
        CopyShared(databaseFile, backupPath);
        var (wal, shm) = GetSidecars(backupPath);
        CopySidecarIfPresent(databaseFile + "-wal", wal);
        CopySidecarIfPresent(databaseFile + "-shm", shm);
        return backupPath;
    }

    /// <summary>
    /// Returns all copies that <see cref="CreateTimestampedCopy"/> made of the database.
    /// </summary>
    internal static string[] FindCopies(string databaseFile)
    {
        var path = Path.GetFullPath(databaseFile);
        return Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".*.bak");
    }

    internal static (string Wal, string Shm) GetSidecars(string copy) => (copy + ".wal", copy + ".shm");

    private static string NextAvailablePath(string databaseFile, DateTime timestamp)
    {
        var directory = Path.GetDirectoryName(databaseFile);
        if (string.IsNullOrEmpty(directory))
        {
            directory = ".";
        }

        var name = Path.GetFileName(databaseFile);
        var stamp = timestamp.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var candidate = Path.Combine(directory, name + "." + stamp + ".bak");
        var suffix = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, name + "." + stamp + "-" + suffix.ToString(CultureInfo.InvariantCulture) + ".bak");
            suffix++;
        }

        return candidate;
    }

    private static void CopySidecarIfPresent(string source, string destination)
    {
        if (File.Exists(source))
        {
            CopyShared(source, destination);
        }
    }

    private static void CopyShared(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }
}
