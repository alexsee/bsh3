// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LoggerContextAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0012";

    private static readonly DiagnosticDescriptor ForeignLoggerContext = new(
        DiagnosticId,
        "Create a logger for the class that uses it",
        "This logger writes its entries under '{0}'; use Log.ForContext<{1}>(), or Log.ForContext(typeof({1})) in a static class",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(ForeignLoggerContext);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        if (method.Name != "ForContext" || method.ContainingType.ToDisplayString() is not ("Serilog.Log" or "Serilog.ILogger"))
        {
            return;
        }

        var source = method.IsGenericMethod
            ? method.TypeArguments[0]
            : invocation.Arguments.Select(argument => argument.Value).OfType<ITypeOfOperation>().FirstOrDefault()?.TypeOperand;
        var user = context.ContainingSymbol.ContainingType;
        if (source == null || user == null || SymbolEqualityComparer.Default.Equals(source.OriginalDefinition, user.OriginalDefinition))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            ForeignLoggerContext, invocation.Syntax.GetLocation(), source.Name, user.Name));
    }
}
