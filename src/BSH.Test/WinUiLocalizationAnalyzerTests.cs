// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;

namespace BSH.Test;

public class WinUiLocalizationAnalyzerTests
{
    private const string SharedStubs = """
        namespace CommunityToolkit.WinUI
        {
            public static class StringExtensions
            {
                public static string GetLocalized(this string resourceKey) => string.Empty;
                public static string GetLocalized(this string resourceKey, string resourcePath) => string.Empty;
            }
        }

        namespace BSH.MainApp.Helpers
        {
            using CommunityToolkit.WinUI;

            internal static class ResourceHelpers
            {
                public static string GetLocalizedOrKey(this string resourceKey) => resourceKey.GetLocalizedOr(resourceKey);

                public static string GetLocalizedOr(this string resourceKey, string fallback)
                {
                    var value = resourceKey.GetLocalized();
                    return string.IsNullOrEmpty(value) || value == resourceKey ? fallback : value;
                }
            }
        }
        """;

    // #769 (4d6e6a7): direct GetLocalized() returned empty strings for missing WinUI keys.
    [TestCase("\"Settings_Target_DriveRootNotSupported\".GetLocalized()", 1)]
    [TestCase("CommunityToolkit.WinUI.StringExtensions.GetLocalized(\"Settings_Target_FolderNotEmpty\")", 1)]
    [TestCase("\"Settings_Target_FolderNotEmpty\".GetLocalized(\"/Resources\")", 1)]
    [TestCase("\"Settings_Target_DriveRootNotSupported\".GetLocalizedOrKey()", 0)]
    [TestCase("\"CreateBackup_Title_Manual\".GetLocalizedOr(\"Manual backup\")", 0)]
    public async Task DiagnosesDirectCommunityToolkitGetLocalizedCalls(string expression, int expectedCount)
    {
        var source = $$"""
            using BSH.MainApp.Helpers;
            using CommunityToolkit.WinUI;

            namespace BSH.MainApp.Services
            {
                public sealed class ExampleService
                {
                    public string Read() => {{expression}};
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == WinUiLocalizationAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }

    [Test]
    public async Task AllowsUnrelatedGetLocalizedMethodOnOtherTypes()
    {
        var source = """
            namespace Other
            {
                public static class CustomExtensions
                {
                    public static string GetLocalized(this string key) => key;
                }

                public sealed class Consumer
                {
                    public string Read() => "Key".GetLocalized();
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        Assert.That(diagnostics, Is.Empty);
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator)
            .Where(path =>
            {
                var fileName = Path.GetFileName(path);
                return !fileName.StartsWith("CommunityToolkit.", StringComparison.OrdinalIgnoreCase) &&
                       !fileName.StartsWith("BSH.", StringComparison.OrdinalIgnoreCase);
            })
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "BSH.MainApp",
            new[] { CSharpSyntaxTree.ParseText(SharedStubs), CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty,
            "Each fixture must compile, so a compiler error cannot masquerade as enforcement.");

        return await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new WinUiLocalizationAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }
}
