// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

#nullable enable

using System;
using System.IO;

namespace Brightbits.BSH.Engine.Storage;

/// <summary>
/// Finds the database on a backup medium. An FTP server that does not replace files on rename has no
/// <see cref="Name"/> for a moment during an update. If the update stops there, the last complete
/// database is <see cref="PreviousName"/>. The new ".tmp" file is never used, because it can be incomplete.
/// </summary>
public static class BackupDatabaseFile
{
    public const string Name = "backup.bshdb";

    internal const string PreviousName = Name + ".old";

    public static string? FindName(Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        if (fileExists(Name))
        {
            return Name;
        }

        return fileExists(PreviousName) ? PreviousName : null;
    }

    public static string? FindInFolder(string folder)
    {
        var name = FindName(fileName => File.Exists(Path.Combine(folder, fileName)));
        return name == null ? null : Path.Combine(folder, name);
    }
}
