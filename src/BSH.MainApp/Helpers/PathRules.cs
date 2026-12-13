// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Helpers;

public static class PathRules
{
    public static bool IsDriveRoot(string folderPath)
    {
        // "C:" is drive-relative and resolves to the current directory on C:, which is
        // not a root. Treat it as the drive it names.
        if (IsBareDrive(folderPath.Trim()))
        {
            return true;
        }

        var fullPath = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetPathRoot(fullPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return !string.IsNullOrEmpty(root) && string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryNormalizeFolderPath(string folderPath, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        try
        {
            // "C:" would mean the current directory on C:, so keep the separator of a drive root.
            var input = folderPath.Trim();
            if (IsBareDrive(input))
            {
                input += Path.DirectorySeparatorChar;
            }

            var trimmed = Path.GetFullPath(input).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            normalizedPath = IsBareDrive(trimmed) ? trimmed + Path.DirectorySeparatorChar : trimmed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsBareDrive(string path)
    {
        return path.Length == 2 && path[1] == ':' && char.IsAsciiLetter(path[0]);
    }
}
