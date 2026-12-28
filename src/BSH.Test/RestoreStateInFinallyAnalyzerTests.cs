// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class RestoreStateInFinallyAnalyzerTests
{
    // #940: the settings stayed locked after a failed decryption.
    [TestCase("Enabled = false; await Work(); Enabled = true;", 1)]
    [TestCase("this.Enabled = false; await Work(); Enabled = true;", 1)]
    [TestCase("other.IsBusy = true; if (Enabled) { await Work(); } other.IsBusy = false;", 1)]
    [TestCase("Func<Task> run = async () => { Enabled = false; await Work(); Enabled = true; }; await run();", 1)]
    [TestCase("try { Enabled = false; await Work(); Enabled = true; } catch (InvalidOperationException) { }", 1)]
    [TestCase("try { Enabled = false; await Work(); } catch (Exception) { throw; } Enabled = true;", 1)]
    [TestCase("Enabled = false; try { await Work(); } finally { Enabled = true; }", 0)]
    [TestCase("var done = false; Enabled = false; try { await Work(); done = true; } finally { Enabled = done; } Enabled = true;", 0)]
    [TestCase("Enabled = false; try { await Work(); } catch (Exception) { } Enabled = true;", 0)]
    [TestCase("Enabled = false; Enabled = true; await Work();", 0)]
    [TestCase("Enabled = false; await Work(); other.Enabled = true;", 0)]
    [TestCase("if (IsBusy) { Enabled = false; await Work(); } else { Enabled = true; }", 0)]
    public async Task DiagnosesStateThatAFailureLeavesBehind(string body, int expectedCount)
    {
        var source = $$"""
            using System;
            using System.Threading.Tasks;

            public class Page
            {
                private readonly Page other = new();
                public bool Enabled { get; set; }
                public bool IsBusy { get; set; }
                private static Task Work() => Task.CompletedTask;

                public async Task RunAsync()
                {
                    {{body}}
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new RestoreStateInFinallyAnalyzer(), "BSH.Main", source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == RestoreStateInFinallyAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
