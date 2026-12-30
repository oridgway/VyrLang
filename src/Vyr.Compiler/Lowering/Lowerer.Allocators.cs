// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private sealed record CapturedProvider(BoundProvider Contract, Operand? Receiver)
        {
            internal ImmutableArray<Operand> Arguments(ImmutableArray<Operand> values) =>
                Receiver is { } receiver ? [receiver, .. values] : values;
        }

        private readonly List<VariableSymbol> _persistentReservations = [];
        private readonly Dictionary<VariableSymbol, MemoryPlace> _allocatedLocals = [];
        private readonly Dictionary<VariableSymbol, Operand> _rawCapacities = [];
        private readonly List<(CapturedProvider Provider, Operand Address)> _incomplete = [];
        private readonly Stack<(VariableSymbol? Result, int Join, int Cleanup)> _yieldTargets = new();

        private void ReservePersistent(VariableSymbol reservation)
        {
            reservation.PersistentName = $"{method.Symbol.LinkName}.storage.{_persistentReservations.Count}";
            _persistentReservations.Add(reservation);
        }

        private CapturedProvider Capture(BoundProvider provider) =>
            new(provider, provider.Receiver is { } expression ? Value(expression) : null);

        private void LowerRelease(BoundRelease release)
        {
            var location = release.Location;
            var address = release.AddressableReservation
                ? ObjectAddress(location, CollectionPlace(release.Target), types["address"])
                : ConvertInteger(location, Value(release.Target), types["address"]);
            Deallocate(location, Capture(release.Provider), address);
        }

        private void Deallocate(SourceLocation location, CapturedProvider provider, Operand address) =>
            Add(new Call(location, null, provider.Contract.Deallocate, provider.Arguments([address])));

        private void EmitAcquisitionCleanup(SourceLocation location, int targetDepth)
        {
            for (int index = _incomplete.Count - 1; index >= targetDepth; index--)
            {
                var (provider, address) = _incomplete[index];
                Deallocate(location, provider, address);
            }
        }

        private void LowerYield(BoundYield yield)
        {
            var (slot, join, depth) = _yieldTargets.Peek();
            var value = Value(yield.Value);
            if (_current.Exit is not null)
                return;
            Add(new Store(yield.Location, slot!, value));
            EmitAcquisitionCleanup(yield.Location, depth);
            End(new Jump(yield.Location, join));
        }

        private Operand LowerNew(BoundNewObject creation)
        {
            var owner = creation.Class;
            var location = creation.Location;
            ImmutableArray<Operand> Arguments() => [.. creation.Arguments.Select(Value)];
            if (creation.Acquisition is not { } acquisition)
            {
                if (!creation.Persistent)
                    return ConstructObject(location, owner, Place(Temp(owner.ObjectStorage!)), Arguments);
                var reservation = new VariableSymbol("", location, owner.ObjectStorage!, true) { Section = creation.Section };
                ReservePersistent(reservation);
                return ConstructObject(location, owner, Place(reservation), Arguments);
            }
            var representation = owner.ObjectRepresentation!.Value;
            var usize = types["usize"];
            var provider = Capture(acquisition.Provider);
            return LowerFailable(location, provider, [Integer(usize, (ulong)representation.Size),
                Integer(usize, (ulong)representation.Alignment)], acquisition.Handler, creation.Type, address =>
            {
                _incomplete.Add((provider, address));
                var place = new MemoryPlace(null, null, owner.ObjectStorage!, 0, representation.Alignment, IndirectAddress: address);
                var reference = ConstructObject(location, owner, place, Arguments);
                _incomplete.RemoveAt(_incomplete.Count - 1);
                return reference;
            });
        }

        private void LowerAcquireLocal(BoundAcquireLocal acquisition)
        {
            var location = acquisition.Location;
            var variable = acquisition.Variable;
            var representation = types.Representation(variable.Type);
            int alignment = Math.Max(representation.Alignment, variable.PlacementAlignment);
            var capacity = variable.RequestedCapacity is { } dynamicSize ? Value(dynamicSize)
                : Integer(types["usize"], (ulong)representation.Size);
            var provider = Capture(acquisition.Acquisition.Provider);
            var address = LowerFailable(location, provider, [capacity, Integer(types["usize"], (uint)alignment)],
                acquisition.Acquisition.Handler, types["address"], allocated =>
            {
                _incomplete.Add((provider, allocated));
                var place = new MemoryPlace(null, null, variable.Type, 0, alignment, IndirectAddress: allocated,
                    Volatile: variable.IsVolatile);
                if (acquisition.Initializer is { } initializer)
                    InitializeValue(initializer, place);
                _incomplete.RemoveAt(_incomplete.Count - 1);
                return allocated;
            });
            _allocatedLocals.Add(variable, new(null, null, variable.Type, 0, alignment, IndirectAddress: address,
                Volatile: variable.IsVolatile));
            if (variable.RequestedCapacity is not null)
                _rawCapacities.Add(variable, capacity);
        }

        private Operand CompareErrors(BoundErrorComparison comparison)
        {
            var lhs = Place(Value(comparison.Left));
            var rhs = Place(Value(comparison.Right));
            var location = comparison.Location;
            var operation = comparison.Negated ? TokenKind.BangEquals : TokenKind.EqualsEquals;
            var id = comparison.Left.Type.Nominal!.Fields[0].Type;
            var data = types["usize"];
            var ids = BinaryValue(location, operation,
                ReadAt(location, lhs with { Type = id }), ReadAt(location, rhs with { Type = id }), comparison.Type);
            var payloads = BinaryValue(location, operation,
                ReadAt(location, lhs with { Type = data, Offset = 4 }), ReadAt(location, rhs with { Type = data, Offset = 4 }), comparison.Type);
            return BinaryValue(location, comparison.Negated ? TokenKind.Pipe : TokenKind.Ampersand, ids, payloads, comparison.Type);
        }

        private Operand LowerHandledAllocation(BoundHandledAllocation handled)
        {
            var provider = Capture(handled.Provider);
            return LowerFailable(handled.Location, provider, [.. handled.Arguments.Select(Value)], handled.Handler,
                handled.Type, address => address);
        }

        private Operand LowerFailable(SourceLocation location, CapturedProvider provider, ImmutableArray<Operand> arguments,
            BoundFailureHandler handler, PrimitiveType result, Func<Operand, Operand> establish)
        {
            var outcome = Temp(provider.Contract.Allocate.FailureType!);
            var success = Temp(types["boolean"]);
            Add(new InvokeFailable(location, success, provider.Contract.Allocate, outcome, provider.Arguments(arguments)));
            var establishBlock = NewBlock();
            var failureBlock = NewBlock();
            var join = NewBlock();
            var slot = new VariableSymbol("", location, result, false);
            _slots.Add(slot);
            End(new Branch(location, success, establishBlock.Id, failureBlock.Id));

            _current = establishBlock;
            var baseAddress = ReadAt(location, Place(outcome) with { Type = types["address"] });
            var value = establish(baseAddress);
            if (_current.Exit is null)
            {
                Add(new Store(location, slot, value));
                End(new Jump(location, join.Id));
            }

            _current = failureBlock;
            if (handler.Error is { } error)
            {
                _slots.Add(error);
                Add(new Store(location, error, ReadAt(location, Place(outcome))));
            }
            _yieldTargets.Push((handler.YieldType is null ? null : slot, join.Id, _incomplete.Count));
            Statement(handler.Body);
            _yieldTargets.Pop();
            if (_current.Exit is null)
            {
                Add(new Store(location, slot, Integer(result, 0)));
                End(new Jump(location, join.Id));
            }

            _current = join;
            var resolved = Temp(result);
            Add(new Load(location, resolved, slot));
            return resolved;
        }
    }
}
