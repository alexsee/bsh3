// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class ProcessStartShellAnalyzerTests
{
    // #298 (ab1486c) and #793 (61b55a2): menu, About, and Filter links silently did nothing.
    [TestCase("Process.Start(\"https://www.brightbits.de/?pk_campaign=software_link&pk_kwd=about&pk_source=bsh-3\")", 1)]
    [TestCase("Process.Start(logFile)", 1)]
    [TestCase("Process.Start(new ProcessStartInfo(logFile) { UseShellExecute = true })", 0)]
    [TestCase("Process.Start(\"shutdown.exe\", \"-s -t 60\")", 0)]
    public async Task DiagnosesProcessStartWithoutShell(string statement, int expectedCount)
    {
        var source = $$"""
            using System.Diagnostics;

            public static class Links
            {
                public static void Open(string logFile)
                {
                    {{statement}};
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new ProcessStartShellAnalyzer(), "BSH.Main", source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == ProcessStartShellAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
