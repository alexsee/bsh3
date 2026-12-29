// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Web;

namespace BSH.MainApp.Services;

public static class ToastNotificationActivation
{
    public const string ActionOverview = "overview";
    public const string ActionSettings = "settings";
    public const string ActionErrors = "errors";

    public const string PageKeyOverview = "BSH.MainApp.ViewModels.MainViewModel";
    public const string PageKeySettings = "BSH.MainApp.ViewModels.SettingsViewModel";

    public static string ResolvePageKey(string? arguments)
    {
        return GetAction(arguments) == ActionSettings ? PageKeySettings : PageKeyOverview;
    }

    public static bool OpensErrors(string? arguments) => GetAction(arguments) == ActionErrors;

    private static string? GetAction(string? arguments)
    {
        try
        {
            return HttpUtility.ParseQueryString(arguments ?? string.Empty).Get("action");
        }
        catch
        {
            return null;
        }
    }
}
