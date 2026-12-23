// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Repo;

/// <summary>
/// Recognizes stored files whose deletion failed. Their row in fileversiontable stays without links, so a
/// later job can delete them. filePackage holds the negated version ID: queries that look for the files of
/// a version do not find them, also in older releases.
/// </summary>
internal static class LeftoverFilter
{
    /// <summary>
    /// Condition for leftover rows. Never evaluates to NULL.
    /// </summary>
    /// <param name="table">Name or alias of fileversiontable in the query.</param>
    public static string Is(string table) => $"({table}.filePackage IS NOT NULL AND {table}.filePackage < 0)";
}
