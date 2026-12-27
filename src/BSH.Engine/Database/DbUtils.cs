// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.Globalization;

namespace Brightbits.BSH.Engine.Database;

public static class DbUtils
{
    private static readonly CultureInfo StoredCulture = CultureInfo.GetCultureInfo("de-DE");

    public static string GetString(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var index = reader.GetOrdinal(column);

        if (reader.IsDBNull(index))
        {
            return null;
        }

        return reader.GetString(index);
    }

    public static int GetInt32(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var index = reader.GetOrdinal(column);
        return reader.GetInt32(index);
    }

    public static double GetDouble(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var index = reader.GetOrdinal(column);
        return reader.GetDouble(index);
    }

    /// <summary>
    /// Returns local time. SQLite already converts the stored UTC time but leaves the kind unspecified, and
    /// <see cref="DateTime.ToLocalTime"/> would then add the UTC offset again.
    /// </summary>
    public static DateTime GetDateTime(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var index = reader.GetOrdinal(column);
        return DateTime.SpecifyKind(reader.GetDateTime(index), DateTimeKind.Local);
    }

    public static DateTime GetDateTimeParsed(this IDataReader reader, string column, string format)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var value = GetString(reader, column);
        return DateTime.ParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal);
    }

    /// <summary>
    /// Reads a date in the German format that all releases store, independent of the formats the app shows.
    /// </summary>
    public static DateTime GetDateTimeParsed(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var value = GetString(reader, column);
        return DateTime.Parse(value, StoredCulture, DateTimeStyles.AssumeLocal);
    }
}
