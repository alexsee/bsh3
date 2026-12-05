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

public class LongFilesPathAnalyzerTests
{
    // #513 (585c57b): DeleteSingleJob misspelled "_LONGFILES_" as "_LONG_FILES".
    [TestCase("BSH.Engine", "Brightbits.BSH.Engine.Jobs", "DeleteSingleJob", "Path.Combine(versionDate, \"_LONG_FILES\", longFileName)", 1)]
    // Duplicated literals in BackupJob and QueryManager prior to centralization.
    [TestCase("BSH.Engine", "Brightbits.BSH.Engine.Jobs", "BackupJob", "Path.Combine(versionDate, \"_LONGFILES_\", longFileName)", 1)]
    [TestCase("BSH.Engine", "Brightbits.BSH.Engine", "QueryManager", "$\"{versionDate}\\\\_LONGFILES_\\\\{longFileName}\"", 1)]
    [TestCase("BSH.Engine", "Brightbits.BSH.Engine.Storage", "StoragePath", "Path.Combine(versionDate, \"_LONGFILES_\", longFileName)", 0)]
    [TestCase("BSH.Test", "BSH.Test", "DeleteTests", "Path.Combine(versionDate, \"_LONGFILES_\", longFileName)", 0)]
    [TestCase("BSH.Engine", "Brightbits.BSH.Engine.Jobs", "BackupJob", "Path.Combine(versionDate, \"regular\", longFileName)", 0)]
    public async Task DiagnosesHardcodedLongFilesDirectoryLiterals(
        string assemblyName,
        string ns,
        string typeName,
        string expression,
        int expectedCount)
    {
        var source = $$"""
            using System.IO;

            namespace {{ns}}
            {
                public static class {{typeName}}
                {
                    public static string Build(string versionDate, string longFileName) => {{expression}};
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
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new LongFilesPathAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == LongFilesPathAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
