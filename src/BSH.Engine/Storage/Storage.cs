// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Storage;

public abstract class Storage
{
    private static readonly ILogger _logger = Log.ForContext<Storage>();

    protected static string CleanRemoteFileName(string remoteFile)
    {
        ArgumentNullException.ThrowIfNull(remoteFile);

        return remoteFile.StartsWith(PlatformPath.Separator) ? remoteFile[1..] : remoteFile;
    }

    protected static string GetLocalFileName(string localFile)
    {
        ArgumentNullException.ThrowIfNull(localFile);

        // The prefix for long paths exists only on Windows.
        if (!OperatingSystem.IsWindows() || localFile.StartsWith("\\\\", StringComparison.OrdinalIgnoreCase))
        {
            return localFile;
        }

        return "\\\\?\\" + localFile;
    }

    protected static void TryDeleteTempFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not delete temporary file {TemporaryFile}.", path);
        }
    }
}
