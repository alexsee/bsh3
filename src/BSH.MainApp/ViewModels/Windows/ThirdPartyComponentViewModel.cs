// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class ThirdPartyComponentViewModel : ObservableObject
{
    private readonly ThirdPartyComponent component;
    private readonly Action<string> open;

    public ThirdPartyComponentViewModel(ThirdPartyComponent component, Action<string> open)
    {
        this.component = component;
        this.open = open;
    }

    public string Name => component.Name;

    public string Summary => component.License == null ? component.Copyright : $"{component.License} · {component.Copyright}";

    public bool HasNotices => component.NoticesFile != null;

    /// <summary>
    /// Empty until the component is expanded, so that opening the window does not read every file.
    /// </summary>
    [ObservableProperty]
    public partial string LicenseText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && LicenseText.Length == 0)
        {
            var texts = component.LicenseFiles.Select(file => File.ReadAllText(ThirdPartyComponent.GetFilePath(file)).Trim('\r', '\n'));
            LicenseText = string.Join("\n\n", texts.Prepend(component.Copyright));
        }
    }

    [RelayCommand]
    private void OpenNotices()
    {
        if (component.NoticesFile != null)
        {
            open(ThirdPartyComponent.GetFilePath(component.NoticesFile));
        }
    }
}
