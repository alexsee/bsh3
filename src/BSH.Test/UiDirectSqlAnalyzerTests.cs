// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class UiDirectSqlAnalyzerTests
{
    private const string SharedStubs = """
        using System;
        using System.Data;
        using System.Threading.Tasks;

        namespace System.Data.SQLite
        {
            public sealed class SQLiteConnection : IDisposable
            {
                public SQLiteConnection(string connectionString) { }
                public void Dispose() { }
            }

            public sealed class SQLiteCommand : IDisposable
            {
                public SQLiteCommand(string sql) { }
                public int ExecuteNonQuery() => 0;
                public void Dispose() { }
            }
        }

        namespace Brightbits.BSH.Engine.Database
        {
            public class DbClient : IDisposable
            {
                public DbClient(string connectionString) { }
                public Task<int> ExecuteNonQueryAsync(string sql) => Task.FromResult(0);
                public void Dispose() { }
            }

            public class DbClientFactory : Brightbits.BSH.Engine.Contracts.Database.IDbClientFactory
            {
                public static void ClosePool() { }
                public Task InitializeAsync(string databaseFile) => Task.CompletedTask;
                public DbClient CreateDbClient() => null;
                public Task ExecuteNonQueryAsync(string query) => Task.CompletedTask;
            }
        }

        namespace Brightbits.BSH.Engine.Contracts.Database
        {
            public interface IDbClientFactory
            {
                Task InitializeAsync(string databaseFile);
                Brightbits.BSH.Engine.Database.DbClient CreateDbClient();
                Task ExecuteNonQueryAsync(string query);
            }
        }
        """;

    // #728/#743 (e55f22d): WinForms UI spliced source paths into IDbClientFactory.ExecuteNonQueryAsync.
    [TestCase("BSH.Main", "await factory.ExecuteNonQueryAsync(\"UPDATE versiontable SET versionSources = '\" + path + \"'\");", 1)]
    [TestCase("BSH.MainApp", "await factory.ExecuteNonQueryAsync(\"DELETE FROM versiontable\");", 1)]
    [TestCase("BSH.Main", "using var client = factory.CreateDbClient(); await client.ExecuteNonQueryAsync(\"DELETE FROM versiontable\");", 2)]
    [TestCase("BSH.MainApp", "using var client = new DbClient(\"Data Source=test.db\");", 1)]
    [TestCase("BSH.Main", "using var conn = new System.Data.SQLite.SQLiteConnection(\"Data Source=test.db\");", 1)]
    [TestCase("BSH.Main", "await factory.InitializeAsync(\"backup.bshdb\"); DbClientFactory.ClosePool();", 0)]
    [TestCase("BSH.MainApp", "await factory.InitializeAsync(\"backup.bshdb\"); DbClientFactory.ClosePool();", 0)]
    [TestCase("BSH.Engine", "using var client = factory.CreateDbClient(); await client.ExecuteNonQueryAsync(\"DELETE FROM versiontable\");", 0)]
    public async Task DiagnosesDirectSqlInUiAssemblies(string assemblyName, string statement, int expectedCount)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using Brightbits.BSH.Engine.Contracts.Database;
            using Brightbits.BSH.Engine.Database;

            class Example
            {
                async Task Run(IDbClientFactory factory, string path)
                {
                    {{statement}}
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new UiDirectSqlAnalyzer(), assemblyName, SharedStubs, source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == UiDirectSqlAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
