// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using Brightbits.BSH.Engine.Database;

namespace Brightbits.BSH.Engine.Models;

public class VersionDetails
{
    public string Id
    {
        get; set;
    }

    public DateTime CreationDate
    {
        get; set;
    }

    /// <summary>
    /// First date of a backup whose date was refreshed because nothing had changed. Null if it was never
    /// refreshed, or if the start is unknown because an older release refreshed it.
    /// </summary>
    public DateTime? ValidSince
    {
        get; set;
    }

    public string Title
    {
        get; set;
    }

    public string Description
    {
        get; set;
    }

    public bool Stable
    {
        get; set;
    }

    public string Sources
    {
        get; set;
    }

    public long Size
    {
        get; set;
    }

    /// <summary>
    /// Some files are deleted or damaged because a deletion failed, was canceled, or was interrupted. Only set by
    /// <see cref="QueryManager.GetVersions"/>.
    /// </summary>
    public bool HasUnusableFiles
    {
        get; set;
    }

    public static VersionDetails FromReader(IDataReader reader)
    {
        const string dateFormat = "dd-MM-yyyy HH-mm-ss";
        var result = new VersionDetails
        {
            Id = reader.GetInt32("versionID").ToString(),
            CreationDate = reader.GetDateTimeParsed("versionDate", dateFormat),
            ValidSince = reader.IsDBNull(reader.GetOrdinal("versionValidSince"))
                ? null
                : reader.GetDateTimeParsed("versionValidSince", dateFormat),
            Title = reader.GetString("versionTitle"),
            Description = reader.GetString("versionDescription"),
            Stable = reader.GetBoolean(reader.GetOrdinal("versionStable")),
            Sources = reader.GetString("versionSources")
        };

        return result;
    }

    public static VersionDetails FromReaderDetailed(IDataReader reader)
    {
        var result = FromReader(reader);

        // SUM(fileSize) is NULL when the backup stored no files of its own.
        var sizeOrdinal = reader.GetOrdinal("versionSize");
        result.Size = reader.IsDBNull(sizeOrdinal) ? 0 : (long)reader.GetDouble(sizeOrdinal);
        result.HasUnusableFiles = reader.GetInt32("hasUnusableFiles") == 1;

        return result;
    }
}
