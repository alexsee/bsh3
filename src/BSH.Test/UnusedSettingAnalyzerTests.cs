// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class UnusedSettingAnalyzerTests
{
    // #940: the check mark for the update search was saved, but no code searched for updates.
    [TestCase("Checked = settings.AutoSearch; settings.AutoSearch = Checked;", 1)]
    [TestCase("settings.AutoSearch = true;", 1)]
    [TestCase("Checked = settings.AutoSearch; settings.AutoSearch = Checked; if (settings.AutoSearch) { Search(); }", 0)]
    [TestCase("settings.Width = 5; Width = settings.Width;", 0)]
    public async Task DiagnosesASettingThatNothingUses(string body, int expectedCount)
    {
        var source = $$"""
            using System.Configuration;

            public class Settings : ApplicationSettingsBase
            {
                public bool AutoSearch { get; set; }
                public int Width { get; set; }
            }

            public class Menu
            {
                private readonly Settings settings = new();
                public bool Checked { get; set; }
                public int Width { get; set; }
                private void Search() { }

                public void Run()
                {
                    {{body}}
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new UnusedSettingAnalyzer(), "BSH.Main", source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == UnusedSettingAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
