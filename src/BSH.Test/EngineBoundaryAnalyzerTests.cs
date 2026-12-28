// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class EngineBoundaryAnalyzerTests
{
    private const string Stubs = """
        namespace Brightbits.BSH.Engine.Database
        {
            public class DbClient
            {
                public void BeginTransaction() { }
                public int ExecuteNonQuery(string sql) => 0;
            }
        }

        namespace Brightbits.BSH.Engine.Storage
        {
            public interface IStorageProvider { void Open(); }
            public class FtpStorage : IStorageProvider { public void Open() { } }
            public class FileSystemStorage : IStorageProvider { public void Open() { } }
        }
        """;

    [TestCase("Jobs", "client.ExecuteNonQuery(\"DELETE FROM filelink\");", EngineBoundaryAnalyzer.JobSqlId)]
    [TestCase("Runtime", "client.ExecuteNonQuery(\"DELETE FROM filelink\");", EngineBoundaryAnalyzer.JobSqlId)]
    [TestCase("Repo", "client.ExecuteNonQuery(\"DELETE FROM filelink\");", null)]
    [TestCase("Jobs", "client.BeginTransaction();", null)]
    public Task DiagnosesSqlInJobs(string layer, string statement, string expectedId) =>
        AssertDiagnosticAsync("BSH.Engine", layer, "Example", statement, expectedId);

    [TestCase("BSH.Engine", "Example", "IStorageProvider created = new FtpStorage();", EngineBoundaryAnalyzer.ConcreteStorageId)]
    [TestCase("BSH.Engine", "StorageFactory", "IStorageProvider created = new FtpStorage();", null)]
    [TestCase("BSH.MainApp", "Example", "IStorageProvider created = new FtpStorage();", null)]
    [TestCase("BSH.Engine", "Example", "_ = storage is FtpStorage;", EngineBoundaryAnalyzer.ConcreteStorageId)]
    [TestCase("BSH.Main", "Example", "if (storage is FileSystemStorage local) { local.Open(); }", EngineBoundaryAnalyzer.ConcreteStorageId)]
    [TestCase("BSH.MainApp", "Example", "_ = storage as FtpStorage;", EngineBoundaryAnalyzer.ConcreteStorageId)]
    [TestCase("BSH.Engine", "Example", "_ = storage switch { FtpStorage => 1, _ => 0 };", EngineBoundaryAnalyzer.ConcreteStorageId)]
    [TestCase("BSH.Engine", "Example", "storage.Open();", null)]
    [TestCase("BSH.Test", "Example", "_ = storage is FtpStorage;", null)]
    public Task DiagnosesConcreteStorage(string assemblyName, string typeName, string statement, string expectedId) =>
        AssertDiagnosticAsync(assemblyName, "Services", typeName, statement, expectedId);

    private static async Task AssertDiagnosticAsync(
        string assemblyName, string layer, string typeName, string statement, string expectedId)
    {
        var source = $$"""
            using Brightbits.BSH.Engine.Database;
            using Brightbits.BSH.Engine.Storage;

            namespace Brightbits.BSH.Engine.{{layer}}
            {
                class {{typeName}}
                {
                    void Run(DbClient client, IStorageProvider storage)
                    {
                        {{statement}}
                    }
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new EngineBoundaryAnalyzer(), assemblyName, Stubs, source);

        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(expectedId == null ? [] : new[] { expectedId }));
    }
}
