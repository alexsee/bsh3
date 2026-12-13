// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SilentCatchAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0009";

    private static readonly DiagnosticDescriptor SilentCatchAll = new(
        DiagnosticId,
        "Do not silently swallow every exception",
        "This catch discards every exception without a trace; log it with Serilog Log.Warning(ex, \"...\") or catch only the specific exception type you expect",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly ImmutableHashSet<string> SerilogAssemblies = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "BSH.Engine",
        "BSH.Main",
        "BSH.MainApp");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(SilentCatchAll);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            if (startContext.Compilation.AssemblyName is not string assemblyName ||
                !SerilogAssemblies.Contains(assemblyName))
            {
                return;
            }

            var exceptionType = startContext.Compilation.GetTypeByMetadataName("System.Exception");
            startContext.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeCatch(nodeContext, exceptionType),
                SyntaxKind.CatchClause);
        });
    }

    private static void AnalyzeCatch(SyntaxNodeAnalysisContext context, INamedTypeSymbol? exceptionType)
    {
        var catchClause = (CatchClauseSyntax)context.Node;
        if (catchClause.Block.Statements.Count > 0 || catchClause.Filter != null)
        {
            return;
        }

        if (catchClause.Declaration != null)
        {
            var caught = context.SemanticModel.GetTypeInfo(catchClause.Declaration.Type, context.CancellationToken).Type;
            if (!SymbolEqualityComparer.Default.Equals(caught, exceptionType))
            {
                return;
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(SilentCatchAll, catchClause.CatchKeyword.GetLocation()));
    }
}
