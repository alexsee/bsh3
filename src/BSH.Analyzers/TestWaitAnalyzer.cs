// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestWaitAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0013";

    private const int LongestWaitMilliseconds = 500;

    private static readonly DiagnosticDescriptor RealTimeWait = new(
        DiagnosticId,
        "Do not wait in real time in tests",
        "This wait takes {0} ms on every run; to give backups different dates, set BackupJob.Clock to a TestClock and call Advance()",
        "Performance",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(RealTimeWait);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            if (startContext.Compilation.AssemblyName?.EndsWith(".Test", StringComparison.OrdinalIgnoreCase) == true)
            {
                startContext.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
            }
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (invocation.TargetMethod is { Name: "Delay", ContainingType.Name: "Task" } or { Name: "Sleep", ContainingType.Name: "Thread" } &&
            invocation.Arguments[0].Value.ConstantValue is { HasValue: true, Value: int and > LongestWaitMilliseconds } wait)
        {
            context.ReportDiagnostic(Diagnostic.Create(RealTimeWait, invocation.Syntax.GetLocation(), wait.Value));
        }
    }
}
