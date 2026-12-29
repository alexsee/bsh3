// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Utils;

namespace Brightbits.BSH.Engine.Repo;

internal static class DeleteContentFilter
{
    public static (string Predicate, (string, object)[] Parameters) ForFiles(string fileName, string path)
    {
        if (!string.IsNullOrEmpty(fileName))
        {
            return ("fileName = @fileName AND filePath = @filePath", [("fileName", fileName), ("filePath", path)]);
        }

        return (MatchDirectoryPrefix("filePath"), [("folderPrefix", DirectoryPrefix(path))]);
    }

    // Allow historical folder rows without a trailing separator.
    public static string ForFolders => MatchDirectoryPrefix("folder || " + PlatformPath.SqlSeparator);

    public static string DirectoryPrefix(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var relativePath = path.Trim(PlatformPath.Separator);
        return relativePath.Length == 0 ? PlatformPath.Root : PlatformPath.Root + relativePath + PlatformPath.Root;
    }

    public static string MatchDirectoryPrefix(string pathExpression, string prefixExpression = "@folderPrefix") =>
        $"substr({pathExpression}, 1, length({prefixExpression})) = {prefixExpression}{PlatformPath.SqlCollation}";
}
