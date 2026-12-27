// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using NUnit.Framework;

namespace BSH.Test;

public class AboutViewModelTests
{
    /// <summary>
    /// Package names, or their beginning if they end with a dot, and the component in About that covers them.
    /// </summary>
    private static readonly Dictionary<string, string> Packages = new()
    {
        ["AlphaVSS"] = "AlphaVSS",
        ["AlphaVSS."] = "AlphaVSS",
        ["Autoupdater.NET.Official"] = "AutoUpdater.NET",
        ["CommunityToolkit.Common"] = ".NET Community Toolkit",
        ["CommunityToolkit.Mvvm"] = ".NET Community Toolkit",
        ["CommunityToolkit.WinUI."] = "Windows Community Toolkit",
        ["FluentFTP"] = "FluentFTP",
        ["FluentFTP."] = "FluentFTP",
        ["H.GeneratedIcons."] = "H.NotifyIcon",
        ["H.NotifyIcon"] = "H.NotifyIcon",
        ["H.NotifyIcon."] = "H.NotifyIcon",
        ["Humanizer."] = "Humanizer",
        ["Microsoft.Extensions."] = ".NET",
        ["Microsoft.Web.WebView2"] = "Microsoft Edge WebView2",
        ["Microsoft.Win32.SystemEvents"] = ".NET",
        ["Microsoft.WindowsAppSDK"] = "Windows App SDK",
        ["Microsoft.WindowsAppSDK."] = "Windows App SDK",
        ["Microsoft.Xaml.Behaviors.WinUI.Managed"] = "XAML Behaviors",
        ["Quartz"] = "Quartz.NET",
        ["Serilog"] = "Serilog",
        ["Serilog."] = "Serilog",
        ["ServiceWire"] = "ServiceWire",
        ["Stub.System.Data.SQLite."] = "SQLite",
        ["System.CodeDom"] = ".NET",
        ["System.Configuration.ConfigurationManager"] = ".NET",
        ["System.Data.SQLite."] = "SQLite",
        ["System.Diagnostics.EventLog"] = ".NET",
        ["System.Drawing.Common"] = ".NET",
        ["System.Management"] = ".NET",
        ["System.Numerics.Tensors"] = ".NET",
        ["System.Security.Cryptography.ProtectedData"] = ".NET",
        ["System.ServiceProcess.ServiceController"] = ".NET",
        ["WinUIEx"] = "WinUIEx",
    };

    private static readonly string[] NotInstalled =
    [
        // Excluded in BSH.MainApp.csproj.
        "Microsoft.Windows.AI.MachineLearning",
        // Only used to build the app.
        "Microsoft.Windows.SDK.BuildTools",
        "Microsoft.Windows.SDK.BuildTools.MSIX",
    ];

    [TestCase("BSH.MainApp")]
    [TestCase("BSH.Service")]
    [TestCase("SmartPreview")]
    public void EveryInstalledPackage_IsListed(string project)
    {
        var lockFile = Path.Combine(WinUiResourceParityTests.MainAppRoot, "..", project, "packages.lock.json");
        using var document = JsonDocument.Parse(File.ReadAllText(lockFile));
        var packages = document.RootElement.GetProperty("dependencies").EnumerateObject()
            .SelectMany(framework => framework.Value.EnumerateObject())
            .Where(package => package.Value.GetProperty("type").GetString() != "Project")
            .Select(package => package.Name)
            .Distinct()
            .Except(NotInstalled)
            .ToList();
        var names = ThirdPartyComponent.All.Select(component => component.Name).ToList();

        Assert.That(packages, Is.Not.Empty);
        Assert.That(packages.Where(package => !names.Contains(FindComponent(package))), Is.Empty,
            "Add the license of these packages to ThirdPartyComponent.All, and the package to this test.");
    }

    [Test]
    public void EveryComponent_ShowsItsLicenseAndHasItsNotices()
    {
        var viewModel = new AboutViewModel("4.0.0.4", _ => { });

        Assert.Multiple(() =>
        {
            foreach (var component in viewModel.Components)
            {
                Assert.That(component.LicenseText, Is.Empty, component.Name);
                component.IsExpanded = true;
                Assert.That(component.LicenseText, Has.Length.GreaterThan(100), component.Name);
            }

            foreach (var file in ThirdPartyComponent.All.Select(component => component.NoticesFile).OfType<string>())
            {
                Assert.That(ThirdPartyComponent.GetFilePath(file), Does.Exist);
            }
        });
    }

    [Test]
    public void LicenseText_StartsWithTheCopyright()
    {
        var component = new AboutViewModel("4.0.0.4", _ => { }).Components.Single(item => item.Name == "WinUIEx");

        component.IsExpanded = true;

        Assert.That(component.LicenseText, Does.StartWith("© 2021 Morten Nielsen\n\nPermission is hereby granted"));
    }

    [Test]
    public void Links_OpenTheWebsiteTheLicenseAndTheNotices()
    {
        var opened = new List<string>();
        var viewModel = new AboutViewModel("4.0.0.4", opened.Add);

        viewModel.OpenWebsiteCommand.Execute(null);
        viewModel.OpenAppLicenseCommand.Execute(null);
        viewModel.Components.Single(item => item.Name == ".NET").OpenNoticesCommand.Execute(null);
        viewModel.Components.Single(item => item.Name == "WinUIEx").OpenNoticesCommand.Execute(null);

        Assert.That(opened, Is.EqualTo(new[]
        {
            AboutViewModel.WebsiteUrl,
            ThirdPartyComponent.GetFilePath("Apache-2.0.txt"),
            ThirdPartyComponent.GetFilePath("DotNet-Notices.txt")
        }));
    }

    [Test]
    public void Close_CompletesTheDialog()
    {
        var viewModel = new AboutViewModel("4.0.0.4", _ => { });

        viewModel.CloseCommand.Execute(null);

        Assert.That(viewModel.TaskCompletionSource.Task.IsCompleted, Is.True);
    }

    private static string? FindComponent(string package) => Packages
        .Where(entry => entry.Key.EndsWith('.')
            ? package.StartsWith(entry.Key, StringComparison.OrdinalIgnoreCase)
            : package.Equals(entry.Key, StringComparison.OrdinalIgnoreCase))
        .Select(entry => entry.Value)
        .FirstOrDefault();
}
