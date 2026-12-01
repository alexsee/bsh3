// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Markup;

namespace BSH.MainApp.Helpers;

[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class ResourceString : MarkupExtension
{
    public string Name { get; set; } = string.Empty;

    protected override object ProvideValue()
    {
        return Name.GetLocalizedOrKey();
    }
}

internal static class ResourceHelpers
{
    /// <summary>
    /// Returns the localized string, or the resource key when no translation is available,
    /// so a missing resource is visible in the UI instead of rendering as blank text.
    /// Do not use for values that are stored, such as backup titles.
    /// </summary>
    public static string GetLocalizedOrKey(this string resourceKey)
    {
        return resourceKey.GetLocalizedOr(resourceKey);
    }

    /// <summary>
    /// Returns the localized string, or <paramref name="fallback"/> when no translation is available.
    /// </summary>
    public static string GetLocalizedOr(this string resourceKey, string fallback)
    {
        // CommunityToolkit returns an empty string (or null) when the key or PRI map is unavailable.
        var value = resourceKey.GetLocalized();
        return string.IsNullOrEmpty(value) || value == resourceKey ? fallback : value;
    }
}

internal static class BackupTitles
{
    // Stored with the backup and shown in the history, so fall back to English rather than a resource key.
    public static string Manual => "CreateBackup_Title_Manual".GetLocalizedOr("Manual backup");

    public static string First => "CreateBackup_Title_First".GetLocalizedOr("First backup");
}
