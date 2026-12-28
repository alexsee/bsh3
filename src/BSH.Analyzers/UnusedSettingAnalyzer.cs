// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

/// <summary>
/// Reports an application setting that the user can switch on and off, although no code acts on it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnusedSettingAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0017";

    private static readonly DiagnosticDescriptor UnusedSetting = new(
        DiagnosticId,
        "Use every setting that the user can change",
        "The setting '{0}' is saved, but only shown as a check mark; use it or remove it",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UnusedSetting);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            var settingsBase = startContext.Compilation.GetTypeByMetadataName("System.Configuration.ApplicationSettingsBase");
            if (settingsBase == null)
            {
                return;
            }

            var saved = new ConcurrentDictionary<IPropertySymbol, Location>(SymbolEqualityComparer.Default);
            var used = new ConcurrentDictionary<IPropertySymbol, bool>(SymbolEqualityComparer.Default);
            startContext.RegisterOperationAction(
                operationContext =>
                {
                    var reference = (IPropertyReferenceOperation)operationContext.Operation;
                    if (!SymbolEqualityComparer.Default.Equals(reference.Property.ContainingType.BaseType, settingsBase))
                    {
                        return;
                    }

                    if (reference.Parent is ISimpleAssignmentOperation assignment && assignment.Target == reference)
                    {
                        saved.TryAdd(reference.Property, reference.Syntax.GetLocation());
                    }
                    else if (!IsShownAsCheckMark(reference))
                    {
                        used.TryAdd(reference.Property, true);
                    }
                },
                OperationKind.PropertyReference);
            startContext.RegisterCompilationEndAction(endContext =>
            {
                foreach (var setting in saved.Where(x => !used.ContainsKey(x.Key)))
                {
                    endContext.ReportDiagnostic(Diagnostic.Create(UnusedSetting, setting.Value, setting.Key.Name));
                }
            });
        });
    }

    private static bool IsShownAsCheckMark(IPropertyReferenceOperation reference) =>
        reference.Parent is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.Name: "Checked" } };
}
