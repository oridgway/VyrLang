// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private int _loops;

    private BoundBlock BindLoopBody(BlockSyntax body)
    {
        _loops++;
        try { return BindBlock(body); }
        finally { _loops--; }
    }

    private BoundFor BindFor(ForSyntax loop)
    {
        var previous = _scope;
        _scope = new(previous);
        try
        {
            var initializer = BindStatement(loop.Initializer);
            var condition = WithoutLocalConstruction(() => BindExpression(loop.Condition, Boolean));
            var update = WithoutLocalConstruction(() => BindStatement(loop.Update));
            var body = BindLoopBody(loop.Body);
            return new(loop.Location, initializer, condition, update, body);
        }
        finally { _scope = previous; }
    }

    private BoundSwitch BindSwitch(SwitchSyntax syntax)
    {
        var value = BindExpression(syntax.Value);
        bool domain = value.Type.IsInteger || value.Type.Kind is PrimitiveKind.Char or PrimitiveKind.Enum;
        if (!domain && value.Type != Error)
            Report(syntax.Value.Location, "Switch requires an integer or char operand, or a nominal enum.");
        if (value.Type.Kind == PrimitiveKind.Enum)
            EnsureEnumValues(value.Type.Nominal!, syntax.Location);
        var seen = new HashSet<ulong>();
        var arms = ImmutableArray.CreateBuilder<BoundSwitchArm>();
        int fallback = -1;
        int? selected = value.Constant is { Address: null } ? -1 : null;

        foreach (var arm in syntax.Arms)
        {
            var labels = ImmutableArray.CreateBuilder<ConstantValue>();
            bool isDefault = arm.Keyword.Kind == Lexing.TokenKind.DefaultKeyword;
            if (isDefault)
                fallback = arms.Count;
            foreach (var label in arm.Values)
            {
                var expression = BindExpression(label, value.Type);
                if (expression.Constant is not { Address: null } constant)
                {
                    if (expression.Type != Error)
                        Report(label.Location, "A case label must be a fully evaluable constant.");
                    continue;
                }
                if (!seen.Add(constant.Bits))
                    Report(label.Location, "Duplicate switch case value.");
                labels.Add(constant);
                if (value.Constant is { Address: null } discriminator && constant.Bits == discriminator.Bits)
                    selected = arms.Count;
            }
            arms.Add(new(arm.Location, labels.ToImmutable(), isDefault, BindBlock(arm.Body)));
        }

        bool coversDomain = domain && (value.Type.Kind switch
        {
            PrimitiveKind.Char => seen.Count == 0x110000 - 0x800,
            PrimitiveKind.Enum => seen.Count == value.Type.Nominal!.EnumValues.Length,
            _ => _types.Bits(value.Type) < 31 && seen.Count == 1 << _types.Bits(value.Type),
        });
        return new(syntax.Location, value, arms.ToImmutable(), coversDomain, selected == -1 ? fallback : selected);
    }

    [Flags]
    private enum Flow { None = 0, Next = 1, Return = 2, Break = 4, Continue = 8, Yield = 16 }

    private void CheckReturns(MethodSymbol method, BoundBlock body)
    {
        var flow = AnalyzeFlow(body);
        if (method.Result.Kind == PrimitiveKind.Never && (flow & (Flow.Next | Flow.Return)) != 0)
            Report(method.Location, "A never method cannot return or fall through.");
        else if (method.Result.PresentType is not null && (flow & Flow.Next) != 0)
            Report(method.Location, "A voidable method cannot fall through.");
        else if (method.Result.PresentType is null &&
                 method.Result.Kind is not (PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.Error) &&
                 ((flow & Flow.Next) != 0 || (flow & Flow.Return) == 0))
            Report(method.Location, "A value-returning method needs a reachable return and cannot fall through.");
    }

    internal static bool CanComplete(BoundStatement statement) => (AnalyzeFlow(statement) & Flow.Next) != 0;

    private static Flow AnalyzeFlow(BoundStatement statement)
    {
        switch (statement)
        {
            case BoundBlock block:
                Flow flow = Flow.Next;
                foreach (var child in block.Statements)
                {
                    if ((flow & Flow.Next) == 0)
                        break;
                    flow = (flow & ~Flow.Next) | AnalyzeFlow(child);
                }
                return flow;
            case BoundLocal local:
                return ExpressionFlow(local.Initializer);
            case BoundAcquireLocal acquisition:
                return Then(Evaluate([acquisition.Variable.RequestedCapacity, acquisition.Acquisition.Provider.Receiver]),
                    ExpressionFlow(acquisition.Initializer) | HandlerOutcome(acquisition.Acquisition.Handler));
            case BoundInlineAssembly assembly:
                return Evaluate(assembly.Operands.Select(operand => operand.Value));
            case BoundDefer deferred:
                return AnalyzeFlow(deferred.Action);
            case BoundRelease release:
                return Evaluate([release.Target, release.Provider.Receiver]);
            case BoundAssign assign:
                return ExpressionFlow(assign.Value);
            case BoundAssignField assign:
                return Evaluate([assign.Target, assign.Value]);
            case BoundAssignElement assign:
                return Evaluate([assign.Target, assign.Value]);
            case BoundWriteStorage write:
                return Evaluate([write.Target, write.Value]);
            case BoundInitialiseField initialise:
                return Evaluate([initialise.Destination, initialise.Value]);
            case BoundBaseConstruction construction:
                return ExpressionFlow(construction.Call);
            case BoundConstructObject construction:
                return Then(ExpressionFlow(construction.Destination), Evaluate(construction.Arguments));
            case BoundFail failure:
                return Then(ExpressionFlow(failure.Error), Flow.None);
            case BoundYield yield:
                return Then(ExpressionFlow(yield.Value), Flow.Yield);
            case BoundReturn ret:
                return Then(ExpressionFlow(ret.Value), Flow.Return);
            case BoundExpressionStatement expression:
                return ExpressionFlow(expression.Expression);
            case BoundNextElement:
                return Flow.None;
            case BoundIteration iteration:
                return ExpressionFlow(iteration.Receiver);
            case BoundLoopTransfer transfer:
                return transfer.Continue ? Flow.Continue : Flow.Break;
            case BoundWhile loop:
                return LoopFlow(loop.Condition, loop.Body, Flow.Next);
            case BoundFor loop:
                var initial = AnalyzeFlow(loop.Initializer);
                return (initial & Flow.Next) == 0 ? initial :
                    (initial & ~Flow.Next) | LoopFlow(loop.Condition, loop.Body, AnalyzeFlow(loop.Update));
            case BoundIf branch:
                if (branch.Condition.Constant is { } condition)
                    return condition.Boolean ? AnalyzeFlow(branch.Then) :
                        branch.Else is { } chosen ? AnalyzeFlow(chosen) : Flow.Next;
                return Then(ExpressionFlow(branch.Condition),
                    AnalyzeFlow(branch.Then) | (branch.Else is { } alternate ? AnalyzeFlow(alternate) : Flow.Next));
            case BoundSwitch selection:
                if (selection.KnownArm is { } arm)
                    return arm < 0 ? Flow.Next : AnalyzeFlow(selection.Arms[arm].Body);
                var outcome = selection.Exhaustive ? Flow.None : Flow.Next;
                foreach (var candidate in selection.Arms)
                    if (!(selection.CoversDomain && candidate.Default))
                        outcome |= AnalyzeFlow(candidate.Body);
                return Then(ExpressionFlow(selection.Value), outcome);
            default:
                return Flow.Next;
        }
    }

    private static Flow LoopFlow(BoundExpression condition, BoundBlock body, Flow update)
    {
        if (condition.Constant is { Boolean: false })
            return Flow.Next;
        var flow = AnalyzeFlow(body);
        var result = flow & (Flow.Return | Flow.Yield);
        if ((flow & (Flow.Next | Flow.Continue)) != 0)
            result |= update & ~Flow.Next;
        if (condition.Constant is not { Boolean: true } || (flow & Flow.Break) != 0)
            result |= Flow.Next;
        return Then(ExpressionFlow(condition), result);
    }

    private static Flow Then(Flow first, Flow continuation) =>
        (first & ~Flow.Next) | ((first & Flow.Next) != 0 ? continuation : Flow.None);

    private static Flow Evaluate(IEnumerable<BoundExpression?> expressions)
    {
        var flow = Flow.Next;
        foreach (var expression in expressions)
        {
            if ((flow & Flow.Next) == 0)
                break;
            flow = Then(flow, ExpressionFlow(expression));
        }
        return flow;
    }

    private static Flow HandlerOutcome(BoundFailureHandler handler)
    {
        var flow = AnalyzeFlow(handler.Body);
        return (flow & ~Flow.Yield) | ((flow & Flow.Yield) != 0 ? Flow.Next : Flow.None);
    }

    private static Flow ExpressionFlow(BoundExpression? expression)
    {
        Flow flow = expression switch
        {
            BoundNewObject { Acquisition: { } acquisition } creation => Then(
                ExpressionFlow(acquisition.Provider.Receiver), Evaluate(creation.Arguments) | HandlerOutcome(acquisition.Handler)),
            BoundNewObject creation => Evaluate(creation.Arguments),
            BoundAtomic atomic => Then(ExpressionFlow(atomic.Storage), Evaluate(atomic.Operands)),
            BoundSignal signal => Then(ExpressionFlow(signal.Receiver),
                Then(ExpressionFlow(signal.Subscriber?.Receiver), Evaluate(signal.Arguments))),
            BoundHandledCall handled => Then(ExpressionFlow(handled.Call), HandlerOutcome(handled.Handler) |
                (handled.Absence is { } absence ? HandlerOutcome(absence) : Flow.None) |
                (handled.Absence is not null && handled.Call.Type.Kind == PrimitiveKind.Void ? Flow.None : Flow.Next)),
            BoundHandledPresence handled => Then(ExpressionFlow(handled.Source), HandlerOutcome(handled.Handler) |
                (handled.Source.Type.Kind == PrimitiveKind.Void ? Flow.None : Flow.Next)),
            BoundOptionalValue optional => ExpressionFlow(optional.Value),
            BoundPresenceTest test => ExpressionFlow(test.Source),
            BoundConditional conditional => Then(ExpressionFlow(conditional.Condition),
                conditional.Condition.Constant is { } choice
                    ? ExpressionFlow(choice.Boolean ? conditional.WhenTrue : conditional.WhenFalse)
                    : ExpressionFlow(conditional.WhenTrue) | ExpressionFlow(conditional.WhenFalse)),
            BoundBinary { Operator: TokenKind.AmpersandAmpersand or TokenKind.PipePipe } logical => Then(
                ExpressionFlow(logical.Left), logical.Left.Constant is { } known
                    ? known.Boolean == (logical.Operator == TokenKind.AmpersandAmpersand)
                        ? ExpressionFlow(logical.Right) : Flow.Next
                    : Flow.Next | ExpressionFlow(logical.Right)),
            BoundBinary binary => Evaluate([binary.Left, binary.Right]),
            BoundCall call => Evaluate(call.Arguments),
            BoundObjectCall call => Then(ExpressionFlow(call.Receiver), Evaluate(call.Arguments)),
            BoundIndirectCall call => Then(ExpressionFlow(call.Callee), Evaluate(call.Arguments)),
            BoundCompositeLiteral literal => Evaluate(literal.Initializers.Select(item => item.Value)),
            BoundArrayLiteral literal => Evaluate(literal.Elements),
            BoundCollectionIndex index => Evaluate([index.Receiver, index.Index]),
            BoundCompositeField field => ExpressionFlow(field.Receiver),
            BoundObjectField field => ExpressionFlow(field.Receiver),
            BoundPanicField field => ExpressionFlow(field.Receiver),
            BoundReference reference => ExpressionFlow(reference.Target),
            BoundDereference access => ExpressionFlow(access.Reference),
            BoundCollectionAddress address => ExpressionFlow(address.Receiver),
            BoundMappedReference mapping => ExpressionFlow(mapping.Address),
            BoundMappedSlice mapping => Evaluate([mapping.Address, mapping.Count]),
            BoundSlice slice => Evaluate([slice.Source, slice.Start, slice.End]),
            BoundSliceAddress address => ExpressionFlow(address.Receiver),
            BoundSliceProperty property => ExpressionFlow(property.Receiver),
            BoundFill fill => Evaluate([fill.Receiver, fill.Value]),
            BoundStringLength length => ExpressionFlow(length.Receiver),
            BoundStringCopy copy => ExpressionFlow(copy.Source),
            BoundStringOperation operation => Evaluate([operation.Receiver, operation.Other]),
            BoundErrorValue error => Evaluate([error.Id, error.Data]),
            BoundErrorComparison comparison => Evaluate([comparison.Left, comparison.Right]),
            BoundUnary unary => ExpressionFlow(unary.Operand),
            BoundConversion conversion => ExpressionFlow(conversion.Operand),
            BoundCanCast conversion => ExpressionFlow(conversion.Operand),
            BoundFma fma => Evaluate(fma.Arguments),
            _ => Flow.Next,
        };
        return expression?.Type.Kind == PrimitiveKind.Never ? Then(flow, Flow.None) : flow;
    }

    private void CheckInlineCycles(IEnumerable<BoundMethod> methods)
    {
        var graph = methods.ToDictionary(method => method.Symbol, method => DirectCalls(method.Body)
            .Concat(method.Symbol.Aspects.SelectMany(aspect => new[] { aspect.Before, aspect.After }).OfType<MethodSymbol>())
            .ToArray());
        foreach (var (method, calls) in graph)
        {
            if (!method.Inline)
                continue;
            var remaining = new Stack<MethodSymbol>(calls);
            var seen = new HashSet<MethodSymbol>();
            while (remaining.TryPop(out var callee))
            {
                if (callee == method)
                {
                    Report(method.Location, "An inline method cannot participate in a statically selected recursive cycle.");
                    break;
                }
                if (seen.Add(callee) && graph.TryGetValue(callee, out var edges))
                    foreach (var edge in edges)
                        remaining.Push(edge);
            }
        }
    }

    private static IEnumerable<MethodSymbol> DirectCalls(BoundStatement root)
    {
        var pending = new Stack<object>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case BoundBlock block: foreach (var statement in block.Statements) pending.Push(statement); break;
                case BoundLocal { Initializer: { } value }: pending.Push(value); break;
                case BoundAssign assignment: pending.Push(assignment.Value); break;
                case BoundInitialiseField initialise: pending.Push(initialise.Value); break;
                case BoundBaseConstruction baseConstruction: pending.Push(baseConstruction.Call); break;
                case BoundConstructObject construct:
                    if (construct.Class.Constructor is { } embeddedConstructor)
                        yield return embeddedConstructor;
                    foreach (var argument in construct.Arguments) pending.Push(argument);
                    break;
                case BoundObjectField field: pending.Push(field.Receiver); break;
                case BoundObjectCall call:
                    if (call.Direct || call.Method.DispatchSlot < 0 && call.Method.InterfaceSlot < 0)
                        yield return call.Method;
                    pending.Push(call.Receiver);
                    foreach (var argument in call.Arguments) pending.Push(argument);
                    break;
                case BoundAcquireLocal allocation:
                    yield return allocation.Acquisition.Provider.Allocate;
                    if (allocation.Acquisition.Provider.Receiver is { } allocationProvider) pending.Push(allocationProvider);
                    if (allocation.Variable.RequestedCapacity is { } capacity) pending.Push(capacity);
                    pending.Push(allocation.Acquisition.Handler.Body);
                    if (allocation.Initializer is { } initial) pending.Push(initial);
                    break;
                case BoundAtomic atomic:
                    if (atomic.Storage is { } location) pending.Push(location);
                    foreach (var operand in atomic.Operands) pending.Push(operand);
                    break;
                case BoundSignal signal:
                    if (signal.Receiver is { } publisher) pending.Push(publisher);
                    if (signal.Subscriber?.Receiver is { } subscriber) pending.Push(subscriber);
                    foreach (var argument in signal.Arguments) pending.Push(argument);
                    break;
                case BoundHandledCall handled:
                    pending.Push(handled.Call);
                    pending.Push(handled.Handler.Body);
                    if (handled.Absence is { } absence) pending.Push(absence.Body);
                    break;
                case BoundHandledPresence handled:
                    pending.Push(handled.Source);
                    pending.Push(handled.Handler.Body);
                    break;
                case BoundOptionalValue optional: pending.Push(optional.Value); break;
                case BoundPresenceTest test: pending.Push(test.Source); break;
                case BoundInlineAssembly assembly:
                    foreach (var operand in assembly.Operands) pending.Push(operand.Value);
                    break;
                case BoundDefer deferred: pending.Push(deferred.Action); break;
                case BoundRelease release:
                    yield return release.Provider.Deallocate;
                    pending.Push(release.Target);
                    if (release.Provider.Receiver is { } releaseProvider) pending.Push(releaseProvider);
                    break;
                case BoundFail failure: pending.Push(failure.Error); break;
                case BoundYield yielded: pending.Push(yielded.Value); break;
                case BoundNewObject creation:
                    if (creation.Acquisition is { } acquired)
                    {
                        yield return acquired.Provider.Allocate;
                        if (acquired.Provider.Receiver is { } constructionProvider) pending.Push(constructionProvider);
                        pending.Push(acquired.Handler.Body);
                    }
                    if (creation.Class.Constructor is { } constructor)
                        yield return constructor;
                    foreach (var argument in creation.Arguments) pending.Push(argument);
                    break;
                case BoundWriteStorage storageWrite:
                    pending.Push(storageWrite.Target); pending.Push(storageWrite.Value); break;
                case BoundAssignElement elementAssignment:
                    pending.Push(elementAssignment.Target); pending.Push(elementAssignment.Value); break;
                case BoundAssignField fieldAssignment:
                    pending.Push(fieldAssignment.Target); pending.Push(fieldAssignment.Value); break;
                case BoundReturn { Value: { } value }: pending.Push(value); break;
                case BoundExpressionStatement expression: pending.Push(expression.Expression); break;
                case BoundIf branch:
                    pending.Push(branch.Condition); pending.Push(branch.Then);
                    if (branch.Else is { } alternative) pending.Push(alternative);
                    break;
                case BoundWhile loop: pending.Push(loop.Condition); pending.Push(loop.Body); break;
                case BoundFor loop:
                    pending.Push(loop.Initializer); pending.Push(loop.Condition); pending.Push(loop.Update); pending.Push(loop.Body);
                    break;
                case BoundSwitch selection:
                    pending.Push(selection.Value);
                    foreach (var arm in selection.Arms) pending.Push(arm.Body);
                    break;
                case BoundUnary unary: pending.Push(unary.Operand); break;
                case BoundBinary binary: pending.Push(binary.Left); pending.Push(binary.Right); break;
                case BoundConditional conditional:
                    pending.Push(conditional.Condition); pending.Push(conditional.WhenTrue); pending.Push(conditional.WhenFalse);
                    break;
                case BoundConversion conversion: pending.Push(conversion.Operand); break;
                case BoundCanCast test: pending.Push(test.Operand); break;
                case BoundPanicField field: pending.Push(field.Receiver); break;
                case BoundCollectionIndex index: pending.Push(index.Receiver); pending.Push(index.Index); break;
                case BoundStringLength length: pending.Push(length.Receiver); break;
                case BoundSlice slice:
                    pending.Push(slice.Source);
                    if (slice.Start is { } start) pending.Push(start);
                    if (slice.End is { } end) pending.Push(end);
                    break;
                case BoundSliceProperty property: pending.Push(property.Receiver); break;
                case BoundReference reference: pending.Push(reference.Target); break;
                case BoundDereference access: pending.Push(access.Reference); break;
                case BoundMappedReference mapping: pending.Push(mapping.Address); break;
                case BoundMappedSlice mapping: pending.Push(mapping.Address); pending.Push(mapping.Count); break;
                case BoundCollectionAddress address: pending.Push(address.Receiver); break;
                case BoundSliceAddress address: pending.Push(address.Receiver); break;
                case BoundStringCopy copy: pending.Push(copy.Source); break;
                case BoundStringOperation operation: pending.Push(operation.Receiver); pending.Push(operation.Other); break;
                case BoundFill fill: pending.Push(fill.Receiver); pending.Push(fill.Value); break;
                case BoundIteration iteration: pending.Push(iteration.Receiver); pending.Push(iteration.Body); break;
                case BoundArrayLiteral array:
                    foreach (var element in array.Elements) pending.Push(element);
                    break;
                case BoundCompositeField field: pending.Push(field.Receiver); break;
                case BoundCompositeLiteral literal:
                    foreach (var initializer in literal.Initializers) pending.Push(initializer.Value);
                    break;
                case BoundFma fma: foreach (var argument in fma.Arguments) pending.Push(argument); break;
                case BoundCall call:
                    yield return call.Method;
                    foreach (var argument in call.Arguments) pending.Push(argument);
                    break;
                case BoundIndirectCall indirect:
                    pending.Push(indirect.Callee);
                    foreach (var argument in indirect.Arguments) pending.Push(argument);
                    break;
            }
        }
    }
}
