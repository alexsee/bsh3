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
    public static string GetLocalizedOrKey(this string resourceKey)
    {
        return resourceKey.GetLocalized() ?? resourceKey;
    }
}
