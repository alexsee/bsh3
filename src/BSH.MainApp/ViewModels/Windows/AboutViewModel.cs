// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class AboutViewModel
{
    internal const string WebsiteUrl = "https://www.brightbits.de/?pk_campaign=software_link&pk_kwd=about&pk_source=bsh-3";

    private readonly Action<string> open;

    /// <param name="open">Opens a website or a text file outside the app.</param>
    public AboutViewModel(string version, Action<string> open)
    {
        this.open = open;
        VersionText = string.Format("About_Version".GetLocalizedOrKey(), version);
        Components = ThirdPartyComponent.All.Select(component => new ThirdPartyComponentViewModel(component, open)).ToList();
    }

    public TaskCompletionSource<bool> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string VersionText { get; }

    public IReadOnlyList<ThirdPartyComponentViewModel> Components { get; }

    [RelayCommand]
    private void OpenWebsite() => open(WebsiteUrl);

    [RelayCommand]
    private void OpenAppLicense() => open(ThirdPartyComponent.GetFilePath(ThirdPartyComponent.ApacheFile));

    [RelayCommand]
    private void Close() => TaskCompletionSource.TrySetResult(true);
}
