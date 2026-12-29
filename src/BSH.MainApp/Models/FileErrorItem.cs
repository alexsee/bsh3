// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;

namespace BSH.MainApp.Models;

public sealed class FileErrorItem
{
    public FileErrorItem(string? path, string problem, FileErrorReason reason)
    {
        Path = path ?? "";
        Problem = problem;
        Reason = reason;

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

    public string RowMessage => IsWholeOperation || Reason == FileErrorReason.Other ? Problem : "";

    // Screen readers announce a list row by this text.
    public override string ToString() => string.Join(", ", new[] { Path, RowMessage }.Where(text => !string.IsNullOrWhiteSpace(text)));
}
