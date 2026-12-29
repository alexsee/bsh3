// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Serilog;

namespace BSH.MainApp.Helpers;

public static class Formatter
{
    public static string HumanizeDate(this DateTime date)
    {
        if (date == DateTime.MaxValue)
        {
            return "Formatter_Never".GetLocalizedOrKey();
        }

        var today = DateTime.Today;
        string formattedDate;
        if (date.Date == today)
        {
            formattedDate = string.Format("Formatter_Today".GetLocalizedOrKey(), date.ToShortTimeString());
        }
        else if (date.Date == today.AddDays(-1))
        {
            formattedDate = string.Format("Formatter_Yesterday".GetLocalizedOrKey(), date.ToShortTimeString());
        }
        else
        {
            formattedDate = DisplayCulture.ToWrittenDate(date) + " " + date.ToShortTimeString();
        }

        return formattedDate;
    }

    public static string ShortenPathMiddle(string? path, int maxLength)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxLength)
        {
            return path ?? string.Empty;
        }

        const string ellipsis = "...";

        var fileName = Path.GetFileName(path);
        var directory = Path.GetDirectoryName(path);

        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            return MiddleTruncate(path, maxLength, ellipsis);
        }

        var reserved = fileName.Length + ellipsis.Length + 1;
        if (reserved >= maxLength)
        {
            return MiddleTruncate(path, maxLength, ellipsis);
        }

        var headLength = maxLength - reserved;
        var head = directory.Length > headLength ? directory.Substring(0, headLength) : directory;

        return head + ellipsis + Path.DirectorySeparatorChar + fileName;
    }

    public static string ShortenPathMiddleSafe(string? path, int maxLength, ILogger? logger = null)
    {
        try
        {
            return ShortenPathMiddle(path, maxLength);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "Could not shorten file path.");
            return path ?? string.Empty;
        }
    }

    private static string MiddleTruncate(string value, int maxLength, string ellipsis)
    {
        if (maxLength <= ellipsis.Length)
        {
            return value.Substring(0, Math.Max(0, maxLength));
        }

        var keep = maxLength - ellipsis.Length;
        var front = (int)Math.Ceiling(keep / 2.0);
        var back = keep - front;

        return value.Substring(0, front) + ellipsis + value.Substring(value.Length - back);
    }
}
