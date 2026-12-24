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

public class LoggerContextAnalyzerTests
{
    // f112f4e to 29d8df0 (#466): DeleteSingleJob, EditJob, and RestoreJob logged as DeleteJob.
    [TestCase("Log.ForContext<DeleteJob>()", 1)]
    [TestCase("Log.ForContext(typeof(DeleteJob))", 1)]
    [TestCase("Log.Logger.ForContext<DeleteJob>()", 1)]
    [TestCase("Log.ForContext<RestoreJob>()", 0)]
    [TestCase("Log.ForContext(typeof(RestoreJob))", 0)]
    [TestCase("Log.ForContext(\"Job\", 1)", 0)]
    public async Task DiagnosesForeignLoggerContext(string logger, int expectedCount)
    {
        var source = $$"""
            using Serilog;

            public class DeleteJob { }

            public class RestoreJob
            {
                private static readonly ILogger _logger = {{logger}};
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
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new LoggerContextAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();

        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(Enumerable.Repeat(LoggerContextAnalyzer.DiagnosticId, expectedCount)));
    }
}
