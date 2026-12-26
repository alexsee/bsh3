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

public class TestWaitAnalyzerTests
{
    // #853 (4c5abe6): the waits between backups took more than half of the test run in CI.
    [TestCase("BSH.Test", "await Task.Delay(1100)", 1)]
    [TestCase("BSH.Test", "Thread.Sleep(1100)", 1)]
    [TestCase("BSH.Test", "await Task.Delay(50)", 0)]
    [TestCase("BSH.Test", "await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(15)))", 0)]
    [TestCase("BSH.Main", "Thread.Sleep(10000)", 0)]
    public async Task DiagnosesRealTimeWaits(string assemblyName, string statement, int expectedCount)
    {
        var source = $$"""
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public static class Example
            {
                public static async Task RunAsync(Task work)
                {
                    {{statement}};
                    await work;
                }
            }
            """;

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty,
            "Each fixture must compile, so a compiler error cannot masquerade as enforcement.");

        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new TestWaitAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();

        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(Enumerable.Repeat(TestWaitAnalyzer.DiagnosticId, expectedCount)));
    }
}
