// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Brightbits.BSH.Analyzers;

/// <summary>
/// Reports UI state such as <c>Enabled</c> or <c>IsBusy</c> that is changed before an await and only
/// changed back if the awaited work succeeds. After a failure, the window would stay locked.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RestoreStateInFinallyAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "BSH0015";

    private static readonly DiagnosticDescriptor RestoreInFinally = new(
        DiagnosticId,
        "Change temporary UI state back in a finally block",
        "'{0}' keeps its temporary value if the awaited work fails; change it back in a finally block",
        "Correctness",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(RestoreInFinally);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            if (startContext.Compilation.AssemblyName is not ("BSH.Main" or "BSH.MainApp"))
            {
                return;
            }

            startContext.RegisterOperationBlockStartAction(blockContext =>
            {
                var assignments = new ConcurrentBag<Assignment>();
                var awaits = new ConcurrentBag<IOperation>();
                blockContext.RegisterOperationAction(
                    operationContext =>
                    {
                        if (TryGetFlagAssignment((ISimpleAssignmentOperation)operationContext.Operation, out var assignment))
                        {
                            assignments.Add(assignment);
                        }
                    },
                    OperationKind.SimpleAssignment);
                blockContext.RegisterOperationAction(
                    operationContext => awaits.Add(operationContext.Operation),
                    OperationKind.Await);
                blockContext.RegisterOperationBlockEndAction(endContext => Report(endContext, assignments, awaits));
            });
        });
    }

    private static bool TryGetFlagAssignment(ISimpleAssignmentOperation operation, out Assignment assignment)
    {
        assignment = default;
        if (operation.Target is not IPropertyReferenceOperation { Property.IsStatic: false } target ||
            target.Property.Type.SpecialType != SpecialType.System_Boolean)
        {
            return false;
        }

        // "Enabled" and "this.Enabled" are the same property.
        var owner = target.Instance is IInstanceReferenceOperation or null ? "" : target.Instance.Syntax.ToString();
        assignment = new Assignment(operation, target.Property, owner, operation.Value.ConstantValue.Value as bool?);
        return true;
    }

    private static void Report(
        OperationBlockAnalysisContext context, IEnumerable<Assignment> assignments, IEnumerable<IOperation> awaits)
    {
        foreach (var group in assignments.GroupBy(x => (Function: GetFunction(x.Operation), x.Owner, x.Property.Name)))
        {
            var groupAwaits = awaits.Where(x => GetFunction(x) == group.Key.Function && !IsFailureHandled(x)).Select(x => x.Syntax.SpanStart).ToArray();
            var ordered = group.OrderBy(x => x.Position).ToArray();
            foreach (var restore in ordered.Where(x => x.Value != null))
            {
                // Assignments in branches that exclude each other do not belong together.
                var change = ordered.LastOrDefault(x =>
                    x.Position < restore.Position && x.Value == !restore.Value && IsInside(restore.Operation, GetBlock(x.Operation)));
                if (change.Operation == null ||
                    !groupAwaits.Any(position => position > change.Position && position < restore.Position) ||
                    ordered.Any(x => x.Position > change.Position && IsInFinally(x.Operation)))
                {
                    continue;
                }

                context.ReportDiagnostic(Diagnostic.Create(
                    RestoreInFinally, restore.Operation.Syntax.GetLocation(), restore.Property.Name));
                break;
            }
        }
    }

    private static IOperation GetFunction(IOperation operation) =>
        Ancestors(operation).FirstOrDefault(x => x is IAnonymousFunctionOperation or ILocalFunctionOperation);

    // The code after a try block can belong to the code inside it.
    private static IOperation GetBlock(IOperation operation) =>
        Ancestors(operation).FirstOrDefault(x => x is (IBlockOperation or ISwitchCaseOperation) && !IsTryBody(x));

    private static bool IsInside(IOperation operation, IOperation container) =>
        Ancestors(operation).Contains(container);

    private static bool IsInFinally(IOperation operation) =>
        Ancestors(operation).Any(x => x.Parent is ITryOperation tryOperation && tryOperation.Finally == x);

    /// <summary>
    /// The code after a catch-all also runs after a failure, so it can change the state back.
    /// </summary>
    private static bool IsFailureHandled(IOperation operation) =>
        Ancestors(operation).Any(x => IsTryBody(x) && ((ITryOperation)x.Parent).Catches.Any(IsCatchAll));

    private static bool IsTryBody(IOperation operation) =>
        operation.Parent is ITryOperation tryOperation && tryOperation.Body == operation;

    private static bool IsCatchAll(ICatchClauseOperation clause) =>
        clause.Filter == null &&
        clause.ExceptionType.ToDisplayString() is ("System.Exception" or "object") &&
        !clause.Handler.Descendants().Any(x => x is IThrowOperation);

    private static IEnumerable<IOperation> Ancestors(IOperation operation)
    {
        for (var parent = operation.Parent; parent != null; parent = parent.Parent)
        {
            yield return parent;
        }
    }

    private readonly struct Assignment(IOperation operation, IPropertySymbol property, string owner, bool? value)
    {
        public IOperation Operation { get; } = operation;
        public IPropertySymbol Property { get; } = property;
        public string Owner { get; } = owner;

        /// <summary>Null if the value is calculated.</summary>
        public bool? Value { get; } = value;

        public int Position => Operation.Syntax.SpanStart;
    }
}
