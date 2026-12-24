// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EngineBoundaryAnalyzer : DiagnosticAnalyzer
{
    public const string JobSqlId = "BSH0010";
    public const string ConcreteStorageId = "BSH0011";

    private static readonly DiagnosticDescriptor SqlInJob = new(
        JobSqlId,
        "Do not execute SQL in job or runtime classes",
        "Do not execute SQL in '{0}'; add the statement to a repository in BSH.Engine/Repo (VersionQueryRepository, BackupMutationRepository, or ScheduleRepository) and pass it the DbClient",
        "Architecture",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ConcreteStorage = new(
        ConcreteStorageId,
        "Do not depend on a concrete storage adapter",
        "Do not create or test for '{0}'; get an IStorageProvider from IStorageFactory and put the difference behind an IStorageProvider member",
        "Architecture",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(SqlInJob, ConcreteStorage);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            var assemblyName = startContext.Compilation.AssemblyName;
            if (assemblyName == null || assemblyName.EndsWith(".Test", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (assemblyName == "BSH.Engine")
            {
                startContext.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);

                // The shells create an adapter to test a connection that is not saved yet.
                startContext.RegisterOperationAction(AnalyzeStorageType, OperationKind.ObjectCreation);
            }

            startContext.RegisterOperationAction(
                AnalyzeStorageType,
                OperationKind.IsType,
                OperationKind.Conversion,
                OperationKind.DeclarationPattern,
                OperationKind.TypePattern);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var method = ((IInvocationOperation)context.Operation).TargetMethod;
        if (!method.Name.StartsWith("Execute", StringComparison.Ordinal) ||
            method.ContainingType is not { Name: "DbClient" or "IDbClientFactory" or "DbClientFactory" } ||
            context.ContainingSymbol.ContainingNamespace?.ToDisplayString() is not
                ("Brightbits.BSH.Engine.Jobs" or "Brightbits.BSH.Engine.Runtime"))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            SqlInJob, context.Operation.Syntax.GetLocation(), context.ContainingSymbol.ContainingType?.Name));
    }

    private static void AnalyzeStorageType(OperationAnalysisContext context)
    {
        var type = context.Operation switch
        {
            IObjectCreationOperation creation => creation.Type,
            IIsTypeOperation isType => isType.TypeOperand,
            IConversionOperation { IsImplicit: false } conversion => conversion.Type,
            IDeclarationPatternOperation pattern => pattern.MatchedType,
            ITypePatternOperation pattern => pattern.MatchedType,
            _ => null
        };

        if (type is { Name: "FtpStorage" or "FileSystemStorage" } &&
            type.ContainingNamespace?.ToDisplayString() == "Brightbits.BSH.Engine.Storage" &&
            context.ContainingSymbol.ContainingType?.Name != "StorageFactory")
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ConcreteStorage, context.Operation.Syntax.GetLocation(), type.Name));
        }
    }
}
