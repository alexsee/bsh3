// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SqlLiteralLikeAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0007";

    private static readonly Regex FileLikePattern = new(
        @"\b(?:[A-Za-z_]\w*\.)?(fileName|filePath)\s+LIKE\s+@([A-Za-z_]\w*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly DiagnosticDescriptor LiteralLikeOnFileColumn = new(
        DiagnosticId,
        "Use exact '=' instead of SQL LIKE for literal file lookups",
        "Use '=' instead of 'LIKE' when matching literal column '{0}' against '@{1}'; SQLite LIKE treats '%' and '_' in file names and paths as wildcards",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(LiteralLikeOnFileColumn);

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
        if (method.ContainingType?.Name != "DbClient" ||
            method.ContainingType.ContainingNamespace?.ToDisplayString() != "Brightbits.BSH.Engine.Database")
        {
            return;
        }

        IArgumentOperation commandTextArg = null;
        IArgumentOperation parametersArg = null;
        foreach (var arg in invocation.Arguments)
        {
            if (arg.Parameter?.Name == "commandText")
            {
                commandTextArg = arg;
            }
            else if (arg.Parameter?.Name == "parameters")
            {
                parametersArg = arg;
            }
        }

        if (commandTextArg?.Value.ConstantValue is not { HasValue: true, Value: string sql } ||
            sql.IndexOf("LIKE", StringComparison.OrdinalIgnoreCase) < 0 ||
            sql.IndexOf("ESCAPE", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return;
        }

        var matches = FileLikePattern.Matches(sql);
        if (matches.Count == 0)
        {
            return;
        }

        var hasFileNamePredicate = sql.IndexOf("fileName", StringComparison.OrdinalIgnoreCase) >= 0;
        var parameterBindings = ResolveParameterArray(parametersArg?.Value, invocation);

        foreach (Match match in matches)
        {
            var columnName = match.Groups[1].Value;
            var paramName = match.Groups[2].Value;

            if (IsWildcardParameter(parameterBindings, paramName))
            {
                continue;
            }

            var isFileName = string.Equals(columnName, "fileName", StringComparison.OrdinalIgnoreCase);
            var isLiteralFilePath = string.Equals(columnName, "filePath", StringComparison.OrdinalIgnoreCase) &&
                (hasFileNamePredicate || string.Equals(paramName, "filePath", StringComparison.OrdinalIgnoreCase));

            if (isFileName || isLiteralFilePath)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    LiteralLikeOnFileColumn,
                    commandTextArg.Syntax.GetLocation(),
                    columnName,
                    paramName));
            }
        }
    }

    private static IOperation ResolveParameterArray(IOperation operation, IInvocationOperation invocation)
    {
        if (operation == null)
        {
            return null;
        }

        operation = UnwrapConversions(operation);
        if (operation is IArrayCreationOperation or ICollectionExpressionOperation)
        {
            return operation;
        }

        if (operation is ILocalReferenceOperation localRef)
        {
            // Find the enclosing block/method operation and locate the local's initializer.
            for (var current = invocation.Parent; current != null; current = current.Parent)
            {
                if (current is IBlockOperation block)
                {
                    foreach (var descendant in block.Descendants())
                    {
                        if (descendant is IVariableDeclaratorOperation declarator &&
                            SymbolEqualityComparer.Default.Equals(declarator.Symbol, localRef.Local) &&
                            declarator.Initializer != null)
                        {
                            return UnwrapConversions(declarator.Initializer.Value);
                        }
                    }
                }
            }
        }

        return operation;
    }

    private static bool IsWildcardParameter(IOperation parameterCollection, string paramName)
    {
        if (parameterCollection == null)
        {
            return false;
        }

        var elements = parameterCollection switch
        {
            IArrayCreationOperation { Initializer: not null } array => array.Initializer.ElementValues,
            ICollectionExpressionOperation collection => collection.Elements,
            _ => ImmutableArray<IOperation>.Empty
        };

        foreach (var element in elements)
        {
            if (UnwrapConversions(element) is not ITupleOperation tuple || tuple.Elements.Length != 2)
            {
                continue;
            }

            if (tuple.Elements[0].ConstantValue is not { HasValue: true, Value: string key })
            {
                continue;
            }

            var normalizedKey = key.StartsWith("@", StringComparison.Ordinal) ? key.Substring(1) : key;
            if (!string.Equals(normalizedKey, paramName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return ContainsPercentLiteral(tuple.Elements[1]);
        }

        return false;
    }

    private static bool ContainsPercentLiteral(IOperation valueOperation)
    {
        foreach (var node in valueOperation.Syntax.DescendantNodesAndSelf())
        {
            if (node is LiteralExpressionSyntax literal &&
                literal.Token.ValueText.IndexOf('%') >= 0)
            {
                return true;
            }

            if (node is InterpolatedStringTextSyntax interpolated &&
                interpolated.TextToken.ValueText.IndexOf('%') >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static IOperation UnwrapConversions(IOperation operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }
}
