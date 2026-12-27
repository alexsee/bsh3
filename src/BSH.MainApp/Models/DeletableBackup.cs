// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Converters;

namespace BSH.MainApp.Models;

/// <summary>
/// A backup in the list of the Delete backups window.
/// </summary>
public class DeletableBackup(VersionDetails version)
{
    public string Id { get; } = version.Id;

    public string Date { get; } = BrowserDateTimeConverter.FormatVersionDate(version.CreationDate);

    public string Title { get; } = version.Title ?? string.Empty;

    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);

    public bool IsLocked { get; } = version.Stable;

    /// <summary>
    /// The full title and the description, or null if the backup has neither.
    /// </summary>
    public string? Details { get; } = string.Join(
        Environment.NewLine,
        new[] { version.Title, version.Description }.Where(text => !string.IsNullOrWhiteSpace(text))) is { Length: > 0 } details
            ? details
            : null;

    /// <summary>
    /// Screen readers read this text for the list entry.
    /// </summary>
    public override string ToString() => string.Join(
        ", ",
        new[] { Date, Title, IsLocked ? "Browser_DeleteBackups_Locked".GetLocalizedOrKey() : string.Empty }
            .Where(text => !string.IsNullOrWhiteSpace(text)));
}
