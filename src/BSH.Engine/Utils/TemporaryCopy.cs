// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Serilog;

namespace Brightbits.BSH.Engine.Utils;

/// <summary>
/// Temporary copies of user files. Each copy gets its own folder, so it cannot collide with a file
/// of another program, and keeps its name, because a compressed backup stores the file under that name.
/// </summary>
public static class TemporaryCopy
{
    private const string FolderPrefix = "bsh-temp-";

    public static string CreatePath(string fileName)
    {
        var folder = Path.Combine(Path.GetTempPath(), FolderPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, fileName);
    }

    public static void Delete(string filePath)
    {
        File.Delete(filePath);

        var folder = Path.GetDirectoryName(filePath);
        if (Path.GetFileName(folder).StartsWith(FolderPrefix, StringComparison.Ordinal))
        {
            Directory.Delete(folder);
        }
    }

    public static void TryDelete(string filePath)
    {
        try
        {
            Delete(filePath);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Temporary copy {FilePath} could not be deleted.", filePath);
        }
    }
}
