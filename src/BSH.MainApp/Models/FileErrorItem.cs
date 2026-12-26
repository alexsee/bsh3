// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;

namespace BSH.MainApp.Models;

/// <summary>
/// An error of the last job. Errors without a path concern the whole job.
/// </summary>
public sealed class FileErrorItem
{
    public FileErrorItem(string? path, string problem, FileErrorReason reason)
    {
        Path = path ?? "";
        Problem = problem;
        Reason = reason;

        // The path of an unreadable folder can end with a separator.
        var trimmedPath = System.IO.Path.TrimEndingDirectorySeparator(Path);
        var name = System.IO.Path.GetFileName(trimmedPath);
        Name = string.IsNullOrEmpty(name) ? trimmedPath : name;
        Folder = System.IO.Path.GetDirectoryName(trimmedPath) ?? "";
    }

    public string Path { get; }

    public string Name { get; }

    public string Folder { get; }

    public string Problem { get; }

    public FileErrorReason Reason { get; }

    public bool IsWholeOperation => string.IsNullOrWhiteSpace(Path);

    /// <summary>
    /// The message to show in the row. It is empty if the group already explains the error.
    /// </summary>
    public string RowMessage => IsWholeOperation || Reason == FileErrorReason.Other ? Problem : "";

    // Screen readers announce a list row by this text.
    public override string ToString() => string.Join(", ", new[] { Path, RowMessage }.Where(text => !string.IsNullOrWhiteSpace(text)));
}
