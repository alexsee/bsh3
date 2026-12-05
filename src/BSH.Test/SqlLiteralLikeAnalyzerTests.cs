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

public class SqlLiteralLikeAnalyzerTests
{
    private const string SharedStubs = """
        using System.Data;
        using System.Threading.Tasks;

        namespace Brightbits.BSH.Engine.Database
        {
            public class DbClient
            {
                public Task<object> ExecuteDataReaderAsync(CommandType commandType, string commandText, (string, object)[] parameters) => Task.FromResult<object>(null);
                public Task<object> ExecuteScalarAsync(CommandType commandType, string commandText, (string, object)[] parameters) => Task.FromResult<object>(null);
            }
        }
        """;

    // #514 (be3d721): exact single-file lookup used LIKE on fileName and filePath.
    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName), (\"filePath\", filePath) };",
        "\"SELECT * FROM filetable WHERE filetable.fileName LIKE @fileName AND filetable.filePath LIKE @filePath\"",
        2)]
    // QueryManager.GetVersionsByFileAsync before fix: unqualified column names with LIKE.
    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName), (\"filePath\", filePath) };",
        "\"SELECT * FROM filetable WHERE fileName LIKE @fileName AND filePath LIKE @filePath\"",
        2)]
    // Exact equality is required for literal file lookups.
    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName), (\"filePath\", filePath) };",
        "\"SELECT * FROM filetable WHERE filetable.fileName = @fileName AND filetable.filePath = @filePath\"",
        0)]
    // Intentional substring search wraps the parameter with '%'.
    [TestCase(
        "var parameters = new (string, object)[] { (\"searchTerm\", \"%\" + searchTerm + \"%\") };",
        "\"SELECT * FROM filetable WHERE filetable.fileName LIKE @searchTerm OR filetable.filePath LIKE @searchTerm\"",
        0)]
    // Intentional prefix search appends '%'.
    [TestCase(
        "var parameters = new (string, object)[] { (\"path\", filePath + \"%\") };",
        "\"SELECT * FROM filetable WHERE filetable.filePath LIKE @path\"",
        0)]
    // Caller-supplied wildcard path pattern without fileName lookup (GetFolderListAsync).
    [TestCase(
        "var parameters = new (string, object)[] { (\"path\", filePath) };",
        "\"SELECT DISTINCT filePath FROM filetable WHERE filetable.filePath LIKE @path\"",
        0)]
    // Explicit ESCAPE clause is allowed.
    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName) };",
        "\"SELECT * FROM filetable WHERE fileName LIKE @fileName ESCAPE '\\\\'\"",
        0)]
    public async Task DiagnosesLiteralLikeOnFileColumns(string parameterSetup, string sqlExpression, int expectedCount)
    {
        var source = $$"""
            using System.Data;
            using System.Threading.Tasks;
            using Brightbits.BSH.Engine.Database;

            class Example
            {
                async Task Run(DbClient dbClient, string fileName, string filePath, string searchTerm)
                {
                    {{parameterSetup}}
                    await dbClient.ExecuteDataReaderAsync(CommandType.Text, {{sqlExpression}}, parameters);
                }
            }
            """;

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "BSH.Engine",
            new[] { CSharpSyntaxTree.ParseText(SharedStubs), CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty,
            "Each fixture must compile, so a compiler error cannot masquerade as enforcement.");

        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new SqlLiteralLikeAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == SqlLiteralLikeAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
