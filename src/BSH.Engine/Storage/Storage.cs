// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine.Storage;

public abstract class Storage
{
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
}
