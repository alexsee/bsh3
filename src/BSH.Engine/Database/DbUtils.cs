// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.Globalization;

namespace Brightbits.BSH.Engine.Database;

public static class DbUtils
{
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

    public static DateTime GetDateTime(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var index = reader.GetOrdinal(column);
        return reader.GetDateTime(index);
    }

    public static DateTime GetDateTimeParsed(this IDataReader reader, string column, string format)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var value = GetString(reader, column);
        return DateTime.ParseExact(value, format, CultureInfo.InvariantCulture);
    }

    public static DateTime GetDateTimeParsed(this IDataReader reader, string column)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var value = GetString(reader, column);
        return DateTime.Parse(value);
    }
}
