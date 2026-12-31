// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    public static LoweredProgram Lower(SemanticResult semantic)
    {
        if (!semantic.Success)
            throw new InvalidOperationException("Cannot lower an invalid compilation.");
        var program = semantic.Program;
        return new(program.Types, [.. program.Methods.Select(method => new MethodLowerer(program.Types, method).Lower())],
            program.Entry, program.Panic) { Fields = program.Fields, Classes = program.Classes, InterfaceSlotCount = program.InterfaceSlotCount, NativeMethods = program.NativeMethods };
    }

    private sealed partial class MethodLowerer(PrimitiveTypes types, BoundMethod method)
    {
        private sealed class BlockBuilder(int id)
        {
            public int Id { get; } = id;
            public List<Instruction> Instructions { get; } = [];
            public Terminator? Exit { get; set; }
        }

        private readonly List<BlockBuilder> _blocks = [];
        private readonly List<VariableSymbol> _slots = [.. method.Symbol.AbiParameters];
        private BlockBuilder _current = null!;
        private int _temporary;
        private readonly List<Operand> _snapshots = [];
        private readonly Stack<(int Break, int Continue, int Cleanup)> _loopTargets = new();
        private readonly Stack<(int Target, int Cleanup)> _iterationNext = new();
        private readonly Dictionary<VariableSymbol, MemoryPlace> _iterationBindings = [];
        private readonly ConstantEvaluator _ranges = new(types);

        internal LoweredMethod Lower()
        {
            _current = NewBlock();
            BeginAspects();
            Statement(method.Body);
            if (_current.Exit is null)
                Complete(new Return(method.Body.Location, null));
            return new(method.Symbol, [.. _slots], [.. _blocks.Select(block =>
                new BasicBlock(block.Id, [.. block.Instructions], block.Exit ?? new Unreachable(method.Body.Location)))])
            { AggregateTemporaries = [.. _snapshots], PersistentReservations = [.. _persistentReservations] };
        }

        private BlockBuilder NewBlock()
        {
            var block = new BlockBuilder(_blocks.Count);
            _blocks.Add(block);
            return block;
        }

        private Operand Temp(PrimitiveType type, bool allocate = true)
        {
            var operand = new Operand(type, _temporary++, null);
            if (allocate && type.IsAggregate)
                _snapshots.Add(operand);
            return operand;
        }

        private void Add(Instruction instruction)
        {
            if (_current.Exit is null)
                _current.Instructions.Add(instruction);
        }
        private void End(Terminator terminator) => _current.Exit = terminator;

        private void Statement(BoundStatement statement)
        {
            if (_current.Exit is not null)
                return;

            switch (statement)
            {
                case BoundBlock block:
                    int scopeDepth = _cleanups.Count;
                    foreach (var child in block.Statements)
                        Statement(child);
                    if (_current.Exit is null)
                        EmitCleanup(block.Location, scopeDepth);
                    _cleanups.RemoveRange(scopeDepth, _cleanups.Count - scopeDepth);
                    break;
                case BoundInlineAssembly assembly:
                    LowerInlineAssembly(assembly);
                    break;
                case BoundDefer deferred:
                    CaptureDeferred(deferred.Action);
                    break;
                case BoundCompileTimeStatement:
                    break;
                case BoundLocal local:
                    if (local.Variable.Duration == StorageDuration.Persistent)
                        ReservePersistent(local.Variable);
                    else
                        _slots.Add(local.Variable);
                    if (local.Initializer is BoundCompositeLiteral or BoundArrayLiteral)
                        InitializeValue(local.Initializer, Place(local.Variable));
                    else if (local.Initializer is { } initializer)
                    {
                        var initialValue = Value(initializer);
                        if (local.Variable.IsVolatile)
                            Add(new WritePlace(local.Location, Place(local.Variable), initialValue));
                        else
                            Add(new Store(local.Location, local.Variable, initialValue));
                    }
                    break;
                case BoundAcquireLocal acquisition:
                    LowerAcquireLocal(acquisition);
                    break;
                case BoundRelease release:
                    LowerRelease(release);
                    break;
                case BoundFail failure:
                    var error = Value(failure.Error);
                    if (_current.Exit is null)
                    {
                        EmitCleanup(failure.Location, 0);
                        Complete(new FailureReturn(failure.Location, error));
                    }
                    break;
                case BoundYield yield:
                    LowerYield(yield);
                    break;
                case BoundAssign assign:
                    if (_allocatedLocals.TryGetValue(assign.Variable, out var acquired))
                        Add(new WritePlace(assign.Location, acquired, Value(assign.Value)));
                    else if (_iterationBindings.TryGetValue(assign.Variable, out var binding))
                        Add(new WritePlace(assign.Location, binding, Value(assign.Value)));
                    else if (assign.Variable.IsVolatile)
                        Add(new WritePlace(assign.Location, Place(assign.Variable), Value(assign.Value)));
                    else
                        Add(new Store(assign.Location, assign.Variable, Value(assign.Value)));
                    break;
                case BoundInitializeSignal initialization:
                    InitializeSignal(initialization);
                    break;
                case BoundInitialiseField fieldInitialiser:
                    InitializeValue(fieldInitialiser.Value, Place(fieldInitialiser.Destination));
                    break;
                case BoundBaseConstruction baseConstruction:
                    Expression(baseConstruction.Call);
                    break;
                case BoundConstructObject construct:
                    LowerEmbeddedConstruction(construct);
                    break;
                case BoundWriteStorage write:
                    var place = CollectionPlace(write.Target);
                    Add(new WritePlace(write.Location, place, Value(write.Value)));
                    break;
                case BoundAssignElement element:
                    var indexed = Place(element.Target);
                    Add(new WritePlace(element.Location, indexed, Value(element.Value)));
                    break;
                case BoundAssignField field:
                    var destination = Place(field.Target);
                    var replacement = Value(field.Value);
                    Add(new WritePlace(field.Location, destination, replacement));
                    break;
                case BoundReturn ret:
                    var value = ret.Value is null ? (Operand?)null : Expression(ret.Value);
                    if (_current.Exit is null)
                    {
                        EmitCleanup(ret.Location, 0);
                        Complete(new Return(ret.Location, value));
                    }
                    break;
                case BoundExpressionStatement expression:
                    Expression(expression.Expression);
                    break;
                case BoundIf branch:
                    LowerIf(branch);
                    break;
                case BoundWhile loop:
                    LowerLoop(loop, loop.Condition, loop.Body, update: null);
                    break;
                case BoundFor loop:
                    Statement(loop.Initializer);
                    if (_current.Exit is null)
                        LowerLoop(loop, loop.Condition, loop.Body, loop.Update);
                    break;
                case BoundLoopTransfer transfer:
                    var targets = _loopTargets.Peek();
                    EmitCleanup(transfer.Location, targets.Cleanup);
                    End(new Jump(transfer.Location, transfer.Continue ? targets.Continue : targets.Break));
                    break;
                case BoundIteration iteration:
                    LowerIteration(iteration);
                    break;
                case BoundNextElement next:
                    var advancement = _iterationNext.Peek();
                    EmitCleanup(next.Location, advancement.Cleanup);
                    End(new Jump(next.Location, advancement.Target));
                    break;
                case BoundSwitch selection:
                    LowerSwitch(selection);
                    break;
            }
        }

        private void LowerIf(BoundIf branch)
        {
            if (branch.Condition.Constant is { } known)
            {
                if (known.Boolean)
                    Statement(branch.Then);
                else if (branch.Else is { } alternative)
                    Statement(alternative);
                return;
            }

            var condition = Value(branch.Condition);
            var yes = NewBlock();
            var no = NewBlock();
            End(new Branch(branch.Location, condition, yes.Id, no.Id));
            _current = yes;
            Statement(branch.Then);
            var yesEnd = _current;
            _current = no;
            if (branch.Else is { } otherwise)
                Statement(otherwise);
            var noEnd = _current;

            if (yesEnd.Exit is not null && noEnd.Exit is not null)
                return;
            var join = NewBlock();
            yesEnd.Exit ??= new Jump(branch.Location, join.Id);
            noEnd.Exit ??= new Jump(branch.Location, join.Id);
            _current = join;
        }

        private void LowerLoop(BoundStatement loop, BoundExpression condition, BoundBlock body, BoundStatement? update)
        {
            if (condition.Constant is { Boolean: false })
                return;
            var test = NewBlock();
            var bodyBlock = NewBlock();
            var done = NewBlock();
            var next = update is null ? test : NewBlock();
            End(new Jump(loop.Location, test.Id));
            _current = test;
            if (condition.Constant is { Boolean: true })
                End(new Jump(loop.Location, bodyBlock.Id));
            else
                End(new Branch(loop.Location, Value(condition), bodyBlock.Id, done.Id));

            _current = bodyBlock;
            _loopTargets.Push((done.Id, next.Id, _cleanups.Count));
            Statement(body);
            _loopTargets.Pop();
            _current.Exit ??= new Jump(loop.Location, next.Id);
            if (update is not null)
            {
                _current = next;
                Statement(update);
                _current.Exit ??= new Jump(loop.Location, test.Id);
            }

            _current = done;
            if (!Binder.CanComplete(loop))
                End(new Unreachable(loop.Location));
        }

        private void LowerSwitch(BoundSwitch selection)
        {
            if (selection.KnownArm is { } known)
            {
                if (known >= 0)
                    Statement(selection.Arms[known].Body);
                return;
            }

            var value = Value(selection.Value);
            var done = NewBlock();
            var arms = selection.Arms.Select(_ => NewBlock()).ToArray();
            int fallback = done.Id;
            var cases = ImmutableArray.CreateBuilder<(ConstantValue Value, int Target)>();
            for (int i = 0; i < arms.Length; i++)
            {
                var arm = selection.Arms[i];
                if (arm.Default)
                    fallback = arms[i].Id;
                foreach (var label in arm.Values)
                    cases.Add((label, arms[i].Id));
            }
            End(new SwitchDispatch(selection.Location, value, fallback, cases.ToImmutable()));
            for (int i = 0; i < arms.Length; i++)
            {
                _current = arms[i];
                Statement(selection.Arms[i].Body);
                _current.Exit ??= new Jump(selection.Location, done.Id);
            }

            _current = done;
            if (!Binder.CanComplete(selection))
                End(new Unreachable(selection.Location));
        }

        private Operand Value(BoundExpression expression) =>
            Expression(expression) ?? throw new InvalidOperationException("Expected a bound value.");

        private Operand? Expression(BoundExpression expression)
        {
            if (expression.Constant is { } constant)
                return Operand.From(constant);

            switch (expression)
            {
                case BoundStringCopy copy:
                    return LowerStringCopy(copy);
                case BoundStringOperation operation:
                    return LowerStringOperation(operation);
                case BoundSlice slice:
                    return LowerSlice(slice);
                case BoundFixedProperty property:
                    _ = Expression(property.Receiver);
                    return Integer(property.Type, property.Value);
                case BoundSliceProperty property:
                    var (_, count) = CaptureCollection(property.Location, property.Receiver);
                    return property.ByteSize ? BinaryValue(property.Location, TokenKind.Star, count,
                        Integer(types["usize"], (ulong)types.Representation(property.Receiver.Type.Element!).Size), count.Type) : count;
                case BoundReference reference:
                    var referenceValue = Temp(reference.Type);
                    Add(new AddressOfPlace(reference.Location, referenceValue, CollectionPlace(reference.Target)));
                    return referenceValue;
                case BoundMappedReference mapping:
                    return ConvertInteger(mapping.Location, Value(mapping.Address), mapping.Type);
                case BoundDereference dereference:
                    return ReadAt(dereference.Location, CollectionPlace(dereference));
                case BoundMappedSlice mappedSlice:
                    return LowerMappedSlice(mappedSlice);
                case BoundCollectionAddress address:
                    var pointer = Temp(address.Type);
                    Add(new AddressOfPlace(address.Location, pointer, CollectionPlace(address.Receiver)));
                    return pointer;
                case BoundSliceAddress address:
                    return ReadAt(address.Location, CollectionPlace(address.Receiver) with { Type = types["address"] });
                case BoundFill fill:
                    LowerFill(fill);
                    return null;
                case BoundArrayLiteral array:
                    var arraySnapshot = Temp(array.Type);
                    InitializeValue(array, Place(arraySnapshot));
                    return arraySnapshot;
                case BoundCollectionIndex index:
                    var element = Place(index);
                    return index.Receiver is BoundObjectField { Embedded: true }
                        ? ObjectAddress(index.Location, element, index.Type) : ReadAt(index.Location, element);
                case BoundObjectField field:
                    var fieldPlace = Place(field);
                    return field.Embedded ? ObjectAddress(field.Location, fieldPlace, field.Type)
                        : ReadAt(field.Location, fieldPlace);
                case BoundNewObject creation:
                    return LowerNew(creation);
                case BoundAtomic atomic:
                    return LowerAtomic(atomic);
                case BoundSignal signal:
                    return LowerSignal(signal);
                case BoundHandledCall handled:
                    return LowerHandledCall(handled);
                case BoundHandledPresence handled:
                    var optional = Expression(handled.Source);
                    return _current.Exit is null ? ResolvePresence(handled.Location, optional, handled.Handler, handled.Type) : null;
                case BoundOptionalValue present:
                    return PackPresent(present.Location, present.Type, Value(present.Value));
                case BoundPresenceTest test:
                    var presentFlag = TestPresence(test.Location, Value(test.Source));
                    return test.Negated ? presentFlag : BinaryValue(test.Location, TokenKind.EqualsEquals,
                        presentFlag, Integer(types["boolean"], 0), types["boolean"]);
                case BoundErrorComparison comparison:
                    return CompareErrors(comparison);
                case BoundErrorValue error:
                    var errorStorage = Temp(error.Type);
                    var errorPlace = Place(errorStorage);
                    Add(new WritePlace(error.Location, errorPlace with { Type = error.Id.Type }, Value(error.Id)));
                    Add(new WritePlace(error.Location, errorPlace with { Type = error.Data.Type, Offset = 4 }, Value(error.Data)));
                    return errorStorage;
                case BoundRawCapacity capacity:
                    return _rawCapacities[capacity.Reservation];
                case BoundObjectCall call:
                    var objectReceiver = Value(call.Receiver);
                    var objectArguments = call.Arguments.Select(Value).ToImmutableArray();
                    Operand? callResult = call.Type == types["void"] || call.Type == types["never"] ? null : Temp(call.Type);
                    if (!call.Direct && (call.Method.DispatchSlot >= 0 || call.Method.InterfaceSlot >= 0))
                        Add(new DispatchCall(call.Location, callResult, call.Method, objectReceiver, objectArguments));
                    else
                        Add(new Call(call.Location, callResult, call.Method, [objectReceiver, .. objectArguments]));
                    if (call.Type == types["never"])
                        End(new Unreachable(call.Location));
                    return callResult;
                case BoundStringLength length:
                    return ReadAt(length.Location, CollectionPlace(length.Receiver) with { Type = length.Type });
                case BoundCompositeLiteral literal:
                    var snapshot = Temp(literal.Type);
                    Initialize(literal, Place(snapshot));
                    return snapshot;
                case BoundCompositeField field:
                    var place = Place(field);
                    var loaded = Temp(field.Type);
                    Add(new ReadPlace(field.Location, loaded, place));
                    return loaded;
                case BoundRead read:
                    if (_allocatedLocals.TryGetValue(read.Variable, out var allocatedPlace))
                        return ReadAt(read.Location, allocatedPlace);
                    if (_iterationBindings.TryGetValue(read.Variable, out var boundPlace))
                        return ReadAt(read.Location, boundPlace);
                    if (read.Variable.IsVolatile)
                        return ReadAt(read.Location, Place(read.Variable));
                    var readResult = Temp(read.Type);
                    Add(new Load(read.Location, readResult, read.Variable));
                    return readResult;
                case BoundPanicField field:
                    var receiver = Value(field.Receiver);
                    var fieldResult = Temp(field.Type);
                    Add(new ExtractField(field.Location, fieldResult, receiver, field.Index));
                    return fieldResult;
                case BoundUnary unary:
                    var operand = Value(unary.Operand);
                    var unaryResult = Temp(unary.Type);
                    Add(new Unary(unary.Location, unaryResult, unary.Operator, operand));
                    return unaryResult;
                case BoundBinary binary when binary.Operator is TokenKind.AmpersandAmpersand or TokenKind.PipePipe:
                    bool and = binary.Operator == TokenKind.AmpersandAmpersand;
                    var boolean = Operand.From(new(types["boolean"], and ? 0UL : 1UL));
                    return Choose(binary.Location, Value(binary.Left), binary.Type,
                        and ? () => Value(binary.Right) : () => boolean,
                        and ? () => boolean : () => Value(binary.Right));
                case BoundBinary binary:
                    var left = Value(binary.Left);
                    var right = Value(binary.Right);
                    if (left.Type.IsInteger && right.Immediate is null)
                    {
                        if (binary.Operator is TokenKind.Slash or TokenKind.Percent)
                            Check(binary.Location, CheckKind.Nonzero, right, left.Type, 2);
                        if (binary.Operator is TokenKind.ShiftLeft or TokenKind.ShiftRight)
                            Check(binary.Location, CheckKind.ShiftCount, right, left.Type, 3);
                    }
                    var binaryResult = Temp(binary.Type);
                    Add(new Binary(binary.Location, binaryResult, binary.Operator, left, right));
                    return binaryResult;
                case BoundConditional conditional:
                    return Choose(conditional.Location, Value(conditional.Condition), conditional.Type,
                        () => Value(conditional.WhenTrue), () => Value(conditional.WhenFalse));
                case BoundConversion conversion:
                    var source = Value(conversion.Operand);
                    CheckKind? kind = ConversionCheck(source.Type, conversion.Type, conversion.Conversion);
                    if (kind is { } check)
                        Check(conversion.Location, check, source, conversion.Type, 4);
                    var converted = Temp(conversion.Type);
                    Add(new ConvertValue(conversion.Location, converted, conversion.Conversion, source));
                    return converted;
                case BoundCanCast test:
                    var tested = Value(test.Operand);
                    CheckKind? validation = ConversionCheck(tested.Type, test.Destination, test.Conversion);
                    if (validation is null)
                        return Operand.From(new(types["boolean"], 1));
                    var testedResult = Temp(test.Type);
                    Add(new TestConversion(test.Location, testedResult, validation.Value, tested, test.Destination));
                    return testedResult;
                case BoundFma fma:
                    var fmaArgs = fma.Arguments.Select(Value).ToImmutableArray();
                    var fused = Temp(fma.Type);
                    Add(new FusedMultiplyAdd(fma.Location, fused, fmaArgs));
                    return fused;
                case BoundIndirectCall indirect:
                    var callee = Value(indirect.Callee);
                    var indirectArguments = indirect.Arguments.Select(Value).ToImmutableArray();
                    Operand? indirectResult = indirect.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never ? null : Temp(indirect.Type);
                    Add(new IndirectCall(indirect.Location, indirectResult, callee, indirectArguments));
                    if (indirect.Type.Kind == PrimitiveKind.Never)
                        End(new Unreachable(indirect.Location));
                    return indirectResult;
                case BoundCall call:
                    var arguments = call.Arguments.Select(Value).ToImmutableArray();
                    Operand? result = call.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never ? null : Temp(call.Type);
                    Add(new Call(call.Location, result, call.Method, arguments));
                    if (call.Type.Kind == PrimitiveKind.Never)
                        End(new Unreachable(call.Location));
                    return result;
                case BoundPanic panic:
                    End(new Panic(panic.Location, 1, panic.Message));
                    return null;
                default:
                    throw new InvalidOperationException("Unexpected bound expression in lowering.");
            }
        }

        private Operand Choose(SourceLocation location, Operand condition, PrimitiveType type, Func<Operand> yes, Func<Operand> no)
        {
            if (condition.Immediate is { } constant)
                return constant.Boolean ? yes() : no();
            var trueBlock = NewBlock();
            var falseBlock = NewBlock();
            End(new Branch(location, condition, trueBlock.Id, falseBlock.Id));
            _current = trueBlock;
            var first = yes();
            var firstEnd = _current;
            _current = falseBlock;
            var second = no();
            var secondEnd = _current;
            if (firstEnd.Exit is not null && secondEnd.Exit is not null)
                return second;
            var join = NewBlock();
            if (firstEnd.Exit is not null)
            {
                secondEnd.Exit = new Jump(location, join.Id);
                _current = join;
                return second;
            }
            if (secondEnd.Exit is not null)
            {
                firstEnd.Exit = new Jump(location, join.Id);
                _current = join;
                return first;
            }
            firstEnd.Exit = new Jump(location, join.Id);
            secondEnd.Exit = new Jump(location, join.Id);
            _current = join;
            var merged = Temp(type, allocate: false);
            Add(new Merge(location, merged, first, firstEnd.Id, second, secondEnd.Id));
            return merged;
        }

        private CheckKind? ConversionCheck(PrimitiveType from, PrimitiveType to, ConversionKind kind) => kind switch
        {
            ConversionKind.Integer when _ranges.Minimum(from) < _ranges.Minimum(to) ||
                _ranges.Maximum(from) > _ranges.Maximum(to) => CheckKind.IntegerConversion,
            ConversionKind.FloatToInt => CheckKind.FloatConversion,
            ConversionKind.ToChar => CheckKind.UnicodeScalar,
            ConversionKind.EnumFromInteger => CheckKind.EnumMembership,
            _ => null,
        };

        private MemoryPlace Place(VariableSymbol slot) =>
            new(slot, null, slot.Type, 0, Math.Max(slot.PlacementAlignment, types.Representation(slot.Type).Alignment),
                Volatile: slot.IsVolatile);

        private MemoryPlace Place(Operand snapshot) =>
            new(null, snapshot, snapshot.Type, 0, types.Representation(snapshot.Type).Alignment);

        private MemoryPlace Place(BoundCompositeField field)
        {
            return FieldPlace(CollectionPlace(field.Receiver), field.Field);
        }

        private MemoryPlace FieldPlace(MemoryPlace receiver, CompositeField field)
        {
            int alignment = receiver.Alignment;
            while (field.Offset % alignment != 0)
                alignment /= 2;
            return receiver with { Type = field.Type, Offset = receiver.Offset + field.Offset,
                Alignment = alignment, Volatile = receiver.Volatile || field.IsVolatile };
        }

        private void Initialize(BoundCompositeLiteral literal, MemoryPlace destination)
        {
            foreach (var item in literal.Initializers)
            {
                var field = FieldPlace(destination, item.Field);
                InitializeValue(item.Value, field);
            }

            foreach (var range in literal.Type.Nominal!.Padding)
                Add(new ClearPadding(literal.Location, destination with { Offset = destination.Offset + range.Offset }, range.Size));
        }

        private void Check(SourceLocation location, CheckKind kind, Operand value, PrimitiveType target, uint reason)
        {
            var valid = NewBlock();
            var invalid = NewBlock();
            End(new Guard(location, kind, value, target, valid.Id, invalid.Id));
            invalid.Exit = new Panic(location, reason);
            _current = valid;
        }
    }
}
