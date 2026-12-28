// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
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

        var diagnostics = await AnalyzerRunner.RunAsync(new LongFilesPathAnalyzer(), assemblyName, source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == LongFilesPathAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
