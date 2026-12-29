// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Brightbits.BSH.Engine.Security;
using Serilog;

namespace Brightbits.BSH.Engine.Storage;

public abstract class Storage
{
    private static readonly ILogger _logger = Log.ForContext<Storage>();

    protected static string CleanRemoteFileName(string remoteFile)
    {
        ArgumentNullException.ThrowIfNull(remoteFile);

        return remoteFile.StartsWith('\\') ? remoteFile[1..] : remoteFile;
    }

    protected static string GetLocalFileName(string localFile)
    {
        ArgumentNullException.ThrowIfNull(localFile);

        if (localFile.StartsWith("\\\\", StringComparison.OrdinalIgnoreCase))
        {
            return localFile;
        }

        return "\\\\?\\" + localFile;
    }

    protected static bool Decrypt(string sourceFile, string targetFile, string password, EncryptionFormat format)
    {
        return format switch
        {
            EncryptionFormat.Legacy => LegacyEncryption.Decode(sourceFile, targetFile, password),
            EncryptionFormat.Authenticated => FileEncryption.Decode(sourceFile, targetFile, password),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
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
