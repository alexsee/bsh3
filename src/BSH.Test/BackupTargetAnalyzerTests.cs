// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class BackupTargetAnalyzerTests
{
    // #939: the import changed the folder, but kept the storage type FTP.
    [TestCase("BSH.Main", "configuration.BackupFolder = folder;", 1)]
    [TestCase("BSH.MainApp", "configuration.MediumType = MediaType.LocalDevice;", 1)]
    [TestCase("BSH.Main", "new ConfigurationManager(null).FtpHost = folder;", 1)]
    [TestCase("BSH.Main", "configuration.UNCUsername = folder;", 0)]
    [TestCase("BSH.Main", "configuration.RemindAfterDays = folder;", 0)]
    [TestCase("BSH.Main", "MediaTargetApplier.ApplyLocalTarget(configuration, folder);", 0)]
    [TestCase("BSH.Engine", "configuration.BackupFolder = folder;", 0)]
    [TestCase("BSH.Test", "configuration.BackupFolder = folder;", 0)]
    public async Task DiagnosesATargetThatIsOnlyPartlyChanged(string assemblyName, string body, int expectedCount)
    {
        var source = $$"""
            using Brightbits.BSH.Engine;
            using Brightbits.BSH.Engine.Contracts;
            using Brightbits.BSH.Engine.Services;

            public static class Setup
            {
                public static void Import(IConfigurationManager configuration, string folder)
                {
                    {{body}}
                }
            }
            """;

        var diagnostics = await AnalyzerRunner.RunAsync(new BackupTargetAnalyzer(), assemblyName, source);

        Assert.That(diagnostics.Length, Is.EqualTo(expectedCount));
        Assert.That(diagnostics.All(d => d.Id == BackupTargetAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
