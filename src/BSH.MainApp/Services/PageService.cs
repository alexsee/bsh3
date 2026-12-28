// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Contracts.Services;
using BSH.MainApp.ViewModels;
using BSH.MainApp.Views;

namespace BSH.MainApp.Services;

public class PageService : IPageService
{
    private readonly Dictionary<string, Type> _pages = new()
    {
        [typeof(MainViewModel).FullName!] = typeof(MainPage),
        [typeof(BrowserViewModel).FullName!] = typeof(BrowserPage),
        [typeof(SettingsViewModel).FullName!] = typeof(SettingsPage),
        [typeof(SetupViewModel).FullName!] = typeof(SetupPage)
    };

    public Type GetPageType(string key)
    {
        if (!_pages.TryGetValue(key, out var pageType))
        {
            throw new ArgumentException($"Page not found: {key}.");
        }

        return pageType;
    }
}
