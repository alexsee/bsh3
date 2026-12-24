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

public class EmptyDocumentationAnalyzerTests
{
    // #806 (8de4c0b) removed empty tags from QueryManager, but 34 stayed in other files.
    [TestCase("<returns></returns>", 1)]
    [TestCase("<param name=\"version\"></param>", 1)]
    [TestCase("<param name=\"version\" />", 1)]
    [TestCase("<param name=\"version\">The backup to open.</param>", 0)]
    [TestCase("<exception cref=\"System.IO.IOException\"></exception>", 0)]
    [TestCase("<inheritdoc />", 0)]
    public async Task DiagnosesEmptyTags(string documentation, int expectedCount)
    {
        var source = $$"""
            public static class Example
            {
                /// {{documentation}}
                public static int Open(int version) => version;
            }
            """;

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "BSH.Engine",
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty,
            "Each fixture must compile, so a compiler error cannot masquerade as enforcement.");

        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new EmptyDocumentationAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();

        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(Enumerable.Repeat(EmptyDocumentationAnalyzer.DiagnosticId, expectedCount)));
    }
}
