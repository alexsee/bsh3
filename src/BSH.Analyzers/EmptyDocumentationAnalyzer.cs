// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EmptyDocumentationAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0014";

    private static readonly DiagnosticDescriptor EmptyTag = new(
        DiagnosticId,
        "Remove empty documentation tags",
        "The <{0}> tag is empty; delete the line, or describe what the name and type do not show",
        "Documentation",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly Regex EmptyTagPattern = new(
        @"<(summary|param|typeparam|returns|value|remarks)\b[^<>]*(/>|>[\s/]*</\1>)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(EmptyTag);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        foreach (var trivia in context.Tree.GetRoot(context.CancellationToken).DescendantTrivia())
        {
            // The compiler parses documentation only when it writes an XML file. Otherwise it is a plain comment.
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                continue;
            }

            foreach (Match match in EmptyTagPattern.Matches(trivia.ToFullString()))
            {
                var span = new TextSpan(trivia.FullSpan.Start + match.Index, match.Length);
                context.ReportDiagnostic(Diagnostic.Create(EmptyTag, Location.Create(context.Tree, span), match.Groups[1].Value));
            }
        }
    }
}
