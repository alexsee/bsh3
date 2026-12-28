// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

/// <summary>
/// The storage type, the folder, and the FTP server only make sense together. A shell that sets one of them
/// can leave the others pointing to the old target.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BackupTargetAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0016";

    private const string ConfigurationInterface = "Brightbits.BSH.Engine.Contracts.IConfigurationManager";

    private static readonly DiagnosticDescriptor UseMediaTargetApplier = new(
        DiagnosticId,
        "Change the backup target through MediaTargetApplier",
        "Do not set '{0}' alone, because the other target settings can still belong to the old target; use a method of MediaTargetApplier",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    // The credentials of a network folder can change without changing the target.
    private static readonly ImmutableHashSet<string> TargetProperties = ImmutableHashSet.Create(
        "MediumType",
        "BackupFolder",
        "MediaVolumeSerial",
        "FtpHost",
        "FtpPort",
        "FtpUser",
        "FtpPass",
        "FtpFolder",
        "FtpCoding",
        "FtpEncryptionMode",
        "FtpAllowUntrustedCertificate");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UseMediaTargetApplier);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            if (startContext.Compilation.AssemblyName is "BSH.Main" or "BSH.MainApp")
            {
                startContext.RegisterOperationAction(
                    AnalyzeAssignment, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment);
            }
        });
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context)
    {
        if (((IAssignmentOperation)context.Operation).Target is IPropertyReferenceOperation { Property: var property } &&
            TargetProperties.Contains(property.Name) &&
            IsConfiguration(property.ContainingType))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                UseMediaTargetApplier, context.Operation.Syntax.GetLocation(), property.Name));
        }
    }

    private static bool IsConfiguration(INamedTypeSymbol type) =>
        type.ToDisplayString() == ConfigurationInterface ||
        type.AllInterfaces.Any(x => x.ToDisplayString() == ConfigurationInterface);
}
