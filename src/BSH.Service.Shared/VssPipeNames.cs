// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;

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

        return trimmed.All(character => char.IsAsciiLetterOrDigit(character) || character == '-') ? trimmed : Stable;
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
