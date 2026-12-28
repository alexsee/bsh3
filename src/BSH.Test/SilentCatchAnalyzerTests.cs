// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class SilentCatchAnalyzerTests
{
    // #793 (61b55a2): frmAbout and frmFilter hid a failing link behind "catch { // ignore error }".
    [TestCase("BSH.Main", "catch\n{\n    // ignore error\n}", 1)]
    [TestCase("BSH.Engine", "catch (Exception)\n{\n}", 1)]
    [TestCase("BSH.MainApp", "catch (System.Exception ex)\n{\n}", 1)]
    [TestCase("BSH.Main", "catch (Exception ex)\n{\n    Log.Warning(ex, \"Could not open link.\");\n}", 0)]
    [TestCase("BSH.Main", "catch (InvalidOperationException)\n{\n}", 0)]
    [TestCase("BSH.Main", "catch (Exception ex) when (ex is IOException)\n{\n}", 0)]
    [TestCase("BSH.Service", "catch\n{\n}", 0)]
    public async Task DiagnosesSilentCatchAll(string assemblyName, string catchClause, int expectedCount)
    {
        var source = $$"""
            using System;
            using System.IO;

            public static class Log
            {
                public static void Warning(Exception ex, string message) { }
            }

            public static class Links
            {
                public static void Open(Action open)
                {
                    try
                    {
                        open();
                    }
                    {{catchClause}}
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SilentCatchAnalyzer(), assemblyName, source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == SilentCatchAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
