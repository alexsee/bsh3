// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Repo;

/// <summary>
/// Recognizes stored files whose deletion failed. They keep their row in fileversiontable so that a later
/// job can delete them, but no backup links to them.
/// </summary>
internal static class LeftoverFile
{
    /// <summary>
    /// Value of fileStatus. Older releases only reuse files with status 1, so they ignore leftovers.
    /// </summary>
    public const int Status = 3;

    /// <summary>
    /// Condition for leftover rows of fileversiontable. Never evaluates to NULL.
    /// </summary>
    /// <param name="table">Name or alias of fileversiontable in the query.</param>
    public static string Is(string table) => $"({table}.fileStatus IS {Status})";
}
