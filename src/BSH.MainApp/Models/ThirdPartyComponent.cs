// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Models;

/// <summary>
/// Software by others that is installed with this app, including BSH.Service and SmartPreview.
/// </summary>
/// <param name="License">The name of the license, or null if the source does not state one.</param>
/// <param name="LicenseFiles">Files in Assets\Licenses, shown one after the other.</param>
/// <param name="NoticesFile">A file in Assets\Licenses with the notices for software inside this component.</param>
public sealed record ThirdPartyComponent(
    string Name, string Copyright, string? License, IReadOnlyList<string> LicenseFiles, string? NoticesFile = null)
{
    private const string Mit = "MIT License";
    private const string Apache = "Apache License 2.0";
    private const string MitFile = "MIT.txt";
    private const string DotNetFoundation = "© .NET Foundation and Contributors";

    public const string ApacheFile = "Apache-2.0.txt";

    public static IReadOnlyList<ThirdPartyComponent> All { get; } =
    [
        new(".NET", DotNetFoundation, Mit, [MitFile], "DotNet-Notices.txt"),
        new(".NET Community Toolkit", DotNetFoundation, Mit, [MitFile], "CommunityToolkit-Notices.txt"),
        new("AlphaVSS", "© Peter Palotas", Apache, [ApacheFile]),
        new("AutoUpdater.NET", "© 2012-2026 RBSoft", Mit, [MitFile]),
        new("Coding4Fun Developer Kit", "Microsoft", null, ["Coding4Fun.txt"]),
        new("CSharpFormat", "© 2001-2003 Jean-Claude Manoli", "zlib License", ["CSharpFormat.txt"]),
        new("FluentFTP", "© 2015 Robin Rodricks and FluentFTP Contributors", Mit, [MitFile]),
        new("H.NotifyIcon", "© 2020 havendv", Mit, [MitFile]),
        new("Humanizer", DotNetFoundation, Mit, [MitFile]),
        new("LoadingCircle", "© 2006, 2007 Martin R. Gagné", "BSD 2-Clause License", ["LoadingCircle.txt"]),
        new("Microsoft Edge WebView2", "© Microsoft Corporation", "BSD 3-Clause License", ["WebView2.txt"]),
        new("Quartz.NET", "© Marko Lahma", Apache, [ApacheFile]),
        new("Serilog", "© Serilog Contributors", Apache, [ApacheFile]),
        new("ServiceWire", "© Tyler Jensen", Apache, ["ServiceWire.txt", ApacheFile]),
        new("SimplePSD", "© Igor Tolmachev", "Code Project Open License 1.02", ["CPOL-1.02.txt"]),
        new("SQLite", "SQLite Development Team", "Public Domain", ["SQLite.txt"]),
        new("Windows App SDK", "© Microsoft Corporation", "Microsoft Software License Terms", ["WindowsAppSDK.txt"], "WindowsAppSDK-Notices.txt"),
        new("Windows Community Toolkit", DotNetFoundation, Mit, [MitFile]),
        new("WinUIEx", "© 2021 Morten Nielsen", Mit, [MitFile]),
        new("XAML Behaviors", "© 2015 Microsoft", Mit, [MitFile])
    ];

    public static string GetFilePath(string fileName) => Path.Combine(AppContext.BaseDirectory, "Assets", "Licenses", fileName);
}
