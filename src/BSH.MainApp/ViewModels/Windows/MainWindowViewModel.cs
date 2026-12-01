// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using Brightbits.BSH.Engine.Runtime.Ports;
using BSH.MainApp.Contracts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;

namespace BSH.MainApp.ViewModels.Windows;

public partial class MainWindowViewModel : ObservableObject
{
    private static class ViewModelKeys
    {
        public const string Main = "BSH.MainApp.ViewModels.MainViewModel";
        public const string Browser = "BSH.MainApp.ViewModels.BrowserViewModel";
        public const string Settings = "BSH.MainApp.ViewModels.SettingsViewModel";
    }

    public static class SupportActionKeys
    {
        public const string About = "Support.About";
        public const string Help = "Support.Help";
        public const string EventLog = "Support.EventLog";
        public const string CheckForUpdates = "Support.CheckForUpdates";
        public const string ClearStoredPassword = "Support.ClearStoredPassword";
        public const string ResetUniqueUserId = "Support.ResetUniqueUserId";
        public const string ResetConfiguration = "Support.ResetConfiguration";
    }

    private readonly IPresentationService? presentationService;
    private readonly INavigationService? navigationService;
    private readonly IUpdateService? updateService;
    private readonly IStoredPasswordAdapter? storedPasswordAdapter;

    [ObservableProperty]
    public partial NavigationViewItem? CurrentPage { get; set; }

    [ObservableProperty]
    public partial bool IsShellNavigationEnabled { get; set; } = true;

    public ObservableCollection<NavigationViewItem> NavigationItems { get; } = [];
    public ObservableCollection<NavigationViewItem> FooterNavigationItems { get; } = [];

    public MainWindowViewModel(
        IPresentationService? presentationService = null,
        INavigationService? navigationService = null,
        IUpdateService? updateService = null,
        IStoredPasswordAdapter? storedPasswordAdapter = null,
        bool buildNavigationItems = true)
    {
        this.presentationService = presentationService;
        this.navigationService = navigationService;
        this.updateService = updateService;
        this.storedPasswordAdapter = storedPasswordAdapter;

        if (!buildNavigationItems)
        {
            return;
        }

        NavigationItems = [
            new NavigationViewItem { Tag = ViewModelKeys.Main, Icon = new SymbolIcon(Symbol.Home), Content = "Nav_Overview".GetLocalizedOrKey() },
            new NavigationViewItem { Tag = ViewModelKeys.Browser, Icon = new SymbolIcon(Symbol.BrowsePhotos), Content = "Nav_BackupBrowser".GetLocalizedOrKey() },
        ];
        FooterNavigationItems = [
            new NavigationViewItem
            {
                SelectsOnInvoked = false,
                Icon = new FontIcon { Glyph = "\uE946" },
                Content = "Nav_ExtrasAndSupport".GetLocalizedOrKey(),
                MenuItems =
                {
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.About, Icon = new FontIcon { Glyph = "\uE946" }, Content = "Support_About".GetLocalizedOrKey() },
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.Help, Icon = new SymbolIcon(Symbol.Link), Content = "Support_Help".GetLocalizedOrKey() },
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.EventLog, Icon = new SymbolIcon(Symbol.Document), Content = "Support_EventLog".GetLocalizedOrKey() },
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.CheckForUpdates, Icon = new SymbolIcon(Symbol.Sync), Content = "Support_CheckForUpdates".GetLocalizedOrKey() },
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.ClearStoredPassword, Icon = new SymbolIcon(Symbol.Permissions), Content = "Support_ClearStoredPassword".GetLocalizedOrKey() },
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.ResetUniqueUserId, Icon = new SymbolIcon(Symbol.Contact), Content = "Support_ResetUniqueUserId".GetLocalizedOrKey() },
                    new NavigationViewItem { SelectsOnInvoked = false, Tag = SupportActionKeys.ResetConfiguration, Icon = new SymbolIcon(Symbol.Delete), Content = "Support_ResetConfiguration".GetLocalizedOrKey() },
                }
            }
        ];
        CurrentPage = NavigationItems[0];
    }

    public void SetSetupMode(bool isSetup)
    {
        IsShellNavigationEnabled = !isSetup;
        if (isSetup)
        {
            CurrentPage = null;
        }
    }

    partial void OnIsShellNavigationEnabledChanged(bool value)
    {
        ApplyNavigationItemEnabled(value);
    }

    [RelayCommand]
    private void NavigateToMainPage(NavigationViewItemInvokedEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!IsShellNavigationEnabled)
        {
            return;
        }

        if (args.IsSettingsInvoked)
        {
            GetNavigationService().NavigateTo(ViewModelKeys.Settings);
            return;
        }

        if (args.InvokedItemContainer.Tag == null)
        {
            return;
        }

        var page = args.InvokedItemContainer.Tag.ToString();
        if (HandleSupportAction(page))
        {
            return;
        }

        if (!string.IsNullOrEmpty(page))
        {
            GetNavigationService().NavigateTo(page);
        }
    }

    public bool HandleSupportAction(string? action)
    {
        if (!IsShellNavigationEnabled)
        {
            return false;
        }

        switch (action)
        {
            case SupportActionKeys.About:
                _ = GetPresentationService().ShowAboutWindowAsync();
                return true;
            case SupportActionKeys.Help:
                _ = GetPresentationService().OpenHelpSupportAsync();
                return true;
            case SupportActionKeys.EventLog:
                _ = GetPresentationService().OpenCurrentEventLogAsync();
                return true;
            case SupportActionKeys.CheckForUpdates:
                _ = GetUpdateService().CheckAsync(notifyWhenUpToDate: true);
                return true;
            case SupportActionKeys.ClearStoredPassword:
                _ = GetStoredPasswordAdapter().StorePasswordAsync(string.Empty);
                return true;
            case SupportActionKeys.ResetUniqueUserId:
                _ = GetUpdateService().ResetUniqueUserIdAsync();
                return true;
            case SupportActionKeys.ResetConfiguration:
                _ = GetPresentationService().ResetConfigurationAsync();
                return true;
            default:
                return false;
        }
    }

    private IPresentationService GetPresentationService()
    {
        return presentationService ?? App.GetService<IPresentationService>();
    }

    private INavigationService GetNavigationService()
    {
        return navigationService ?? App.GetService<INavigationService>();
    }

    private IUpdateService GetUpdateService()
    {
        return updateService ?? App.GetService<IUpdateService>();
    }

    private IStoredPasswordAdapter GetStoredPasswordAdapter()
    {
        return storedPasswordAdapter ?? App.GetService<IStoredPasswordAdapter>();
    }

    private void ApplyNavigationItemEnabled(bool enabled)
    {
        foreach (var item in NavigationItems)
        {
            SetItemEnabled(item, enabled);
        }

        foreach (var item in FooterNavigationItems)
        {
            SetItemEnabled(item, enabled);
        }
    }

    private static void SetItemEnabled(NavigationViewItem item, bool enabled)
    {
        item.IsEnabled = enabled;
        foreach (var child in item.MenuItems.OfType<NavigationViewItem>())
        {
            SetItemEnabled(child, enabled);
        }
    }
}
