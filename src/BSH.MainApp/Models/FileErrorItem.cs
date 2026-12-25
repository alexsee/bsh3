// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Helpers;

namespace BSH.MainApp.Models;

/// <summary>
/// A row of the file error list: the full path and the reason the file failed.
/// </summary>
public sealed class FileErrorItem
{
    public FileErrorItem(string file, string problem)
    {
        File = file;
        Problem = problem;
    }

    public string File { get; }

    public string Problem { get; }

    /// <summary>
    /// Creates the rows sorted by path. Errors without a path concern the whole job and come first.
    /// </summary>
    public static IReadOnlyList<FileErrorItem> CreateSorted(IEnumerable<(string? Path, string Problem)> errors)
    {
        return errors
            .OrderBy(error => !string.IsNullOrWhiteSpace(error.Path))
            .ThenBy(error => error.Path, StringComparer.CurrentCultureIgnoreCase)
            .Select(error => new FileErrorItem(
                string.IsNullOrWhiteSpace(error.Path) ? "Status_Errors_WholeOperation".GetLocalizedOrKey() : error.Path,
                error.Problem))
            .ToList();
    }

    // Screen readers announce a list row by this text.
    public override string ToString() => string.IsNullOrWhiteSpace(Problem) ? File : $"{File}, {Problem}";
}
