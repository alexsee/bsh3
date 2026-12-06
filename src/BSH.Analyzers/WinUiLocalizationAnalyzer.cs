// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WinUiLocalizationAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0004";

    private static readonly DiagnosticDescriptor DirectGetLocalized = new(
        DiagnosticId,
        "Use ResourceHelpers instead of GetLocalized",
        "Use GetLocalizedOrKey() for display text or GetLocalizedOr(fallback) for stored values instead of CommunityToolkit's GetLocalized(), which returns empty text for missing resources",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DirectGetLocalized);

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
        if (method.Name != "GetLocalized" ||
            method.ContainingType?.Name != "StringExtensions" ||
            method.ContainingType.ContainingNamespace?.ToDisplayString() != "CommunityToolkit.WinUI")
        {
            return;
        }

        if (IsInsideResourceHelpers(context.ContainingSymbol))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(DirectGetLocalized, invocation.Syntax.GetLocation()));
    }

    private static bool IsInsideResourceHelpers(ISymbol containingSymbol)
    {
        var containingType = containingSymbol?.ContainingType;
        return containingType?.Name == "ResourceHelpers" &&
            containingType.ContainingNamespace?.ToDisplayString() == "BSH.MainApp.Helpers";
    }
}
