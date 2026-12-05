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
public sealed class LongFilesPathAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0006";

    private static readonly DiagnosticDescriptor HardcodedLongFilesSegment = new(
        DiagnosticId,
        "Centralize long-files storage path construction in StoragePath",
        "Do not hardcode the long-files directory name ('{0}'); use StoragePath.BuildRemoteFilePath or StoragePath.BuildLongFilePath",
        "Maintainability",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(HardcodedLongFilesSegment);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            var assemblyName = startContext.Compilation.AssemblyName;
            if (assemblyName != null &&
                (assemblyName.EndsWith(".Test", StringComparison.OrdinalIgnoreCase) ||
                 assemblyName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            startContext.RegisterSyntaxNodeAction(
                AnalyzeStringLiteral,
                SyntaxKind.StringLiteralExpression,
                SyntaxKind.InterpolatedStringText);
        });
    }

    private static void AnalyzeStringLiteral(SyntaxNodeAnalysisContext context)
    {
        var text = context.Node switch
        {
            LiteralExpressionSyntax literal => literal.Token.ValueText,
            InterpolatedStringTextSyntax interpolated => interpolated.TextToken.ValueText,
            _ => null
        };

        if (string.IsNullOrEmpty(text) || !ContainsLongFilesMarker(text))
        {
            return;
        }

        var containingType = context.ContainingSymbol?.ContainingType;
        if (containingType?.Name == "StoragePath" &&
            containingType.ContainingNamespace?.ToDisplayString() == "Brightbits.BSH.Engine.Storage")
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            HardcodedLongFilesSegment,
            context.Node.GetLocation(),
            text));
    }

    private static bool ContainsLongFilesMarker(string value)
    {
        return value.IndexOf("_LONGFILES_", StringComparison.OrdinalIgnoreCase) >= 0 ||
            value.IndexOf("_LONG_FILES", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
