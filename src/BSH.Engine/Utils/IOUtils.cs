// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine.Utils;

public static class IOUtils
{
    public static string GetRelativeFolder(string path, string rootPath)
    {
        ArgumentNullException.ThrowIfNull(path);

        // The name of the root can occur again further down, for example in /data/copy/data.
        var result = path.StartsWith(rootPath, PlatformPath.Comparison) ? path[rootPath.Length..] : path;

        if (result.StartsWith(PlatformPath.Separator) && result.Length > 1)
        {
            result = result[1..];
        }
        else if (result == PlatformPath.Root)
        {
            return "";
        }

        return result;
    }
}
