// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ProcessStartShellAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0008";

    private static readonly DiagnosticDescriptor ProcessStartWithoutShell = new(
        DiagnosticId,
        "Open URLs and documents through the Windows shell",
        "Process.Start(string) does not use the shell on .NET and throws for URLs and documents; use Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(ProcessStartWithoutShell);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var method = ((IInvocationOperation)context.Operation).TargetMethod;
        if (method.Name != "Start" ||
            !method.IsStatic ||
            method.Parameters.Length != 1 ||
            method.Parameters[0].Type.SpecialType != SpecialType.System_String ||
            method.ContainingType.ToDisplayString() != "System.Diagnostics.Process")
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(ProcessStartWithoutShell, context.Operation.Syntax.GetLocation()));
    }
}
