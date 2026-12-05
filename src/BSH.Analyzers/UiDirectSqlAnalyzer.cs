// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UiDirectSqlAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0005";

    private static readonly ImmutableHashSet<string> UiAssemblies = ImmutableHashSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "BSH.Main",
        "BSH.MainApp",
        "BSH.Controls",
        "SmartPreview");

    private static readonly DiagnosticDescriptor DirectSqlInUi = new(
        DiagnosticId,
        "Do not execute SQL directly from UI shells",
        "Do not execute SQL directly from UI code ('{0}'); move database queries and mutations into BSH.Engine (QueryManager, BackupDatabaseImport, or Repo)",
        "Architecture",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DirectSqlInUi);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            if (startContext.Compilation.AssemblyName is not string assemblyName ||
                !UiAssemblies.Contains(assemblyName))
            {
                return;
            }

            startContext.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
            startContext.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        var containingType = method.ContainingType;
        if (containingType == null)
        {
            return;
        }

        var ns = containingType.ContainingNamespace?.ToDisplayString();
        var isForbidden =
            (ns == "Brightbits.BSH.Engine.Database" && containingType.Name == "DbClient") ||
            (ns == "Brightbits.BSH.Engine.Contracts.Database" && containingType.Name == "IDbClientFactory" &&
                (method.Name == "CreateDbClient" || method.Name == "ExecuteNonQueryAsync")) ||
            (ns == "Brightbits.BSH.Engine.Database" && containingType.Name == "DbClientFactory" &&
                (method.Name == "CreateDbClient" || method.Name == "ExecuteNonQueryAsync")) ||
            (ns == "System.Data.SQLite");

        if (isForbidden)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DirectSqlInUi,
                invocation.Syntax.GetLocation(),
                $"{containingType.Name}.{method.Name}"));
        }
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type is not INamedTypeSymbol createdType)
        {
            return;
        }

        var ns = createdType.ContainingNamespace?.ToDisplayString();
        var isForbidden =
            (ns == "Brightbits.BSH.Engine.Database" && createdType.Name == "DbClient") ||
            (ns == "System.Data.SQLite");

        if (isForbidden)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DirectSqlInUi,
                creation.Syntax.GetLocation(),
                $"new {createdType.Name}"));
        }
    }
}
