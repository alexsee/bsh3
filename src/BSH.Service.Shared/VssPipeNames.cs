// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;

namespace BSH.Service.Shared;

public static class VssPipeNames
{
    public const string Stable = "backupservicehome";
    public const string Preview = "backupservicehome-preview";
    public const string PipeFileName = "vss.pipe";

    public static string Normalize(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return Stable;
        }

        var trimmed = candidate.Trim();
        if (trimmed.Length > 80)
        {
            return Stable;
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                return Stable;
            }
        }

        return trimmed;
    }

    public static string ReadInstalledPipeName(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return Stable;
        }

        try
        {
            return Normalize(File.ReadAllText(Path.Combine(directory, PipeFileName)));
        }
        catch (IOException)
        {
            return Stable;
        }
        catch (UnauthorizedAccessException)
        {
            return Stable;
        }
    }
}
