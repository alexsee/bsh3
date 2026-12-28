// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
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

        var diagnostics = await AnalyzerRunner.RunAsync(new LoggerContextAnalyzer(), "BSH.Engine", source);

        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(Enumerable.Repeat(LoggerContextAnalyzer.DiagnosticId, expectedCount)));
    }
}
