// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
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

    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName), (\"filePath\", filePath) };",
        "\"SELECT * FROM filetable WHERE filetable.fileName LIKE @fileName AND filetable.filePath LIKE @filePath\"",
        2)]
    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName), (\"filePath\", filePath) };",
        "\"SELECT * FROM filetable WHERE fileName LIKE @fileName AND filePath LIKE @filePath\"",
        2)]
    [TestCase(
        "var parameters = new (string, object)[] { (\"fileName\", fileName), (\"filePath\", filePath) };",
        "\"SELECT * FROM filetable WHERE filetable.fileName = @fileName AND filetable.filePath = @filePath\"",
        0)]
    [TestCase(
        "var parameters = new (string, object)[] { (\"searchTerm\", \"%\" + searchTerm + \"%\") };",
        "\"SELECT * FROM filetable WHERE filetable.fileName LIKE @searchTerm OR filetable.filePath LIKE @searchTerm\"",
        0)]
    [TestCase(
        "var parameters = new (string, object)[] { (\"path\", filePath + \"%\") };",
        "\"SELECT * FROM filetable WHERE filetable.filePath LIKE @path\"",
        0)]
    [TestCase(
        "var parameters = new (string, object)[] { (\"path\", filePath) };",
        "\"SELECT DISTINCT filePath FROM filetable WHERE filetable.filePath LIKE @path\"",
        0)]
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

        var diagnostics = await AnalyzerRunner.RunAsync(new SqlLiteralLikeAnalyzer(), "BSH.Engine", SharedStubs, source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == SqlLiteralLikeAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
