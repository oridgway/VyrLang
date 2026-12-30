using System.Collections.Immutable;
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
    private enum Flow { None = 0, Next = 1, Return = 2, Break = 4, Continue = 8 }

    private void CheckReturns(MethodSymbol method, BoundBlock body)
    {
        var flow = AnalyzeFlow(body);
        if (method.Result.Kind == PrimitiveKind.Never && (flow & (Flow.Next | Flow.Return)) != 0)
            Report(method.Location, "A never method cannot return or fall through.");
        else if (method.Result.Kind is not (PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.Error) &&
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
            case BoundReturn { Value.Type.Kind: PrimitiveKind.Never }:
            case BoundExpressionStatement { Expression.Type.Kind: PrimitiveKind.Never }:
                return Flow.None;
            case BoundReturn:
                return Flow.Return;
            case BoundNextElement:
                return Flow.None;
            case BoundIteration { Receiver.Type.Kind: PrimitiveKind.Never }:
                return Flow.None;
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
                return AnalyzeFlow(branch.Then) | (branch.Else is { } alternate ? AnalyzeFlow(alternate) : Flow.Next);
            case BoundSwitch selection:
                if (selection.KnownArm is { } arm)
                    return arm < 0 ? Flow.Next : AnalyzeFlow(selection.Arms[arm].Body);
                var outcome = selection.Exhaustive ? Flow.None : Flow.Next;
                foreach (var candidate in selection.Arms)
                    if (!(selection.CoversDomain && candidate.Default))
                        outcome |= AnalyzeFlow(candidate.Body);
                return outcome;
            default:
                return Flow.Next;
        }
    }

    private static Flow LoopFlow(BoundExpression condition, BoundBlock body, Flow update)
    {
        if (condition.Constant is { Boolean: false })
            return Flow.Next;
        var flow = AnalyzeFlow(body);
        var result = flow & Flow.Return;
        if ((flow & (Flow.Next | Flow.Continue)) != 0)
            result |= update & Flow.Return;
        if (condition.Constant is not { Boolean: true } || (flow & Flow.Break) != 0)
            result |= Flow.Next;
        return result;
    }

    private void CheckInlineCycles(IEnumerable<BoundMethod> methods)
    {
        var graph = methods.ToDictionary(method => method.Symbol, method => DirectCalls(method.Body).ToArray());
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
                case BoundNewObject creation:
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
