// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private readonly record struct Registration(Operand Receiver, Operand Implementation);

        private void InitializeSignal(BoundInitializeSignal initialization)
        {
            var place = Place(initialization.Storage);
            Add(new WritePlace(initialization.Location, place with { Type = types["usize"] }, Integer(types["usize"], 0)));
            Add(new WritePlace(initialization.Location, place with { Type = types["u8"], Offset = place.Offset + 4 },
                Integer(types["u8"], 0)));
        }

        private Operand? LowerSignal(BoundSignal signal, BoundHandledCall? handled = null)
        {
            var location = signal.Location;
            var usize = types["usize"];
            var boolean = types["boolean"];
            var byteType = types["u8"];
            var zero = Integer(usize, 0);
            var place = signal.Signal.StaticStorage is { } field ? Place(field) :
                Place(new BoundObjectField(location, signal.Receiver!, signal.Signal.Field!, false));
            var capacity = Integer(usize, signal.Signal.Capacity);
            if (signal.Operation == SignalOperation.Capacity)
                return capacity;

            Registration? subscriber = null;
            if (signal.Subscriber is { } binding)
            {
                var receiver = binding.Receiver is null ? zero : Value(binding.Receiver);
                var implementation = Temp(usize);
                Add(new CaptureImplementation(location, implementation, binding.Method,
                    binding.Receiver is not null && !binding.Direct &&
                    (binding.Method.DispatchSlot >= 0 || binding.Method.InterfaceSlot >= 0) ? receiver : null));
                subscriber = new(receiver, implementation);
            }

            ImmutableArray<Operand> arguments = [.. signal.Arguments.Select(Value)];
            if (_current.Exit is not null)
                return signal.Type.Kind == PrimitiveKind.Void ? null : Integer(signal.Type, 0);

            var countPlace = place with { Type = usize };
            var depthPlace = place with { Type = byteType, Offset = place.Offset + 4 };
            if (signal.Operation is SignalOperation.Add or SignalOperation.Remove or SignalOperation.RemoveAll or SignalOperation.Clear)
                Require(location, Compare(TokenKind.EqualsEquals, ReadAt(location, depthPlace), Integer(byteType, 0)), 9);

            if (signal.Operation == SignalOperation.Clear)
            {
                Add(new WritePlace(location, countPlace, zero));
                return null;
            }

            var count = ReadAt(location, countPlace);
            switch (signal.Operation)
            {
                case SignalOperation.Count:
                    return count;
                case SignalOperation.Emit:
                    When(Compare(TokenKind.BangEquals, count, zero), () =>
                    {
                        var depth = ReadAt(location, depthPlace);
                        Require(location, Compare(TokenKind.BangEquals, depth, Integer(byteType, 255)), 10);
                        Add(new WritePlace(location, depthPlace, Increment(depth)));
                        Loop(count, index =>
                        {
                            var entry = ReadRegistration(index);
                            var isStatic = Compare(TokenKind.EqualsEquals, entry.Receiver, zero);
                            When(isStatic, () => Add(new DeliverSignal(location, entry.Implementation, null, arguments)),
                                () => Add(new DeliverSignal(location, entry.Implementation, entry.Receiver, arguments)));
                        });
                        Add(new WritePlace(location, depthPlace, depth));
                    });
                    return null;
                case SignalOperation.Add:
                    var space = Compare(TokenKind.Less, count, capacity);
                    When(space, () =>
                    {
                        WriteRegistration(count, subscriber!.Value);
                        Add(new WritePlace(location, countPlace, Increment(count)));
                    });
                    return Finish(space, identifier: 0, capacity);
                case SignalOperation.Contains:
                case SignalOperation.Remove:
                    var missing = Integer(usize, uint.MaxValue);
                    var matching = Local(usize, missing);
                    Loop(count, index =>
                    {
                        var entry = ReadRegistration(index);
                        When(Matches(entry, subscriber!.Value), () => Add(new Store(location, matching, index)));
                    });
                    var match = ReadAt(location, Place(matching));
                    var found = Compare(TokenKind.BangEquals, match, missing);
                    if (signal.Operation == SignalOperation.Contains)
                        return found;
                    When(found, () =>
                    {
                        Loop(count, index => When(Compare(TokenKind.Greater, index, match),
                            () => WriteRegistration(Decrement(index), ReadRegistration(index))));
                        Add(new WritePlace(location, countPlace, Decrement(count)));
                    });
                    return Finish(found, identifier: 1, zero);
                case SignalOperation.RemoveAll:
                    var retained = Local(usize, zero);
                    Loop(count, index =>
                    {
                        var entry = ReadRegistration(index);
                        When(Compare(TokenKind.EqualsEquals, Matches(entry, subscriber!.Value), Integer(boolean, 0)), () =>
                        {
                            var target = ReadAt(location, Place(retained));
                            When(Compare(TokenKind.BangEquals, target, index), () => WriteRegistration(target, entry));
                            Add(new Store(location, retained, Increment(target)));
                        });
                    });
                    var newCount = ReadAt(location, Place(retained));
                    When(Compare(TokenKind.BangEquals, count, newCount), () => Add(new WritePlace(location, countPlace, newCount)));
                    return BinaryValue(location, TokenKind.Minus, count, newCount, usize);
                default:
                    throw new InvalidOperationException("Unexpected signal operation.");
            }

            Operand? Finish(Operand succeeded, uint identifier, Operand data)
            {
                var outcome = Temp(handled!.FailureType);
                var storage = Place(outcome);
                var idType = handled.FailureType.Nominal!.Fields[0].Type;
                Add(new WritePlace(location, storage with { Type = idType }, Integer(idType, identifier)));
                Add(new WritePlace(location, storage with { Type = usize, Offset = 4 }, data));
                return ResolveFailure(location, outcome, succeeded, handled.Handler, handled.Type,
                    value => handled.Absence is { } absence ? ResolvePresence(location, value, absence, handled.Type) : null,
                    signal.Type);
            }

            Operand Compare(TokenKind operation, Operand left, Operand right) =>
                BinaryValue(location, operation, left, right, boolean);
            Operand Increment(Operand value) =>
                BinaryValue(location, TokenKind.Plus, value, Integer(value.Type, 1), value.Type);
            Operand Decrement(Operand value) =>
                BinaryValue(location, TokenKind.Minus, value, Integer(value.Type, 1), value.Type);

            VariableSymbol Local(PrimitiveType type, Operand initial)
            {
                var slot = new VariableSymbol("", location, type, false);
                _slots.Add(slot);
                Add(new Store(location, slot, initial));
                return slot;
            }

            void Loop(Operand limit, Action<Operand> body) =>
                LowerCollectionLoop(location, new("", location, usize, false), limit, (index, _) => body(index));

            void When(Operand condition, Action yes, Action? no = null)
            {
                var selected = NewBlock();
                var other = no is null ? null : NewBlock();
                var join = NewBlock();
                End(new Branch(location, condition, selected.Id, other?.Id ?? join.Id));
                _current = selected;
                yes();
                if (_current.Exit is null)
                    End(new Jump(location, join.Id));
                if (other is not null)
                {
                    _current = other;
                    no!();
                    if (_current.Exit is null)
                        End(new Jump(location, join.Id));
                }
                _current = join;
            }

            MemoryPlace RegistrationWord(Operand index, int offset)
            {
                var bytes = BinaryValue(location, TokenKind.Star, index, Integer(usize, 8), usize);
                return place with { Type = usize, Offset = place.Offset + 8 + offset, DynamicOffset = bytes };
            }

            Registration ReadRegistration(Operand index) =>
                new(ReadAt(location, RegistrationWord(index, 0)), ReadAt(location, RegistrationWord(index, 4)));

            void WriteRegistration(Operand index, Registration entry)
            {
                Add(new WritePlace(location, RegistrationWord(index, 0), entry.Receiver));
                Add(new WritePlace(location, RegistrationWord(index, 4), entry.Implementation));
            }

            Operand Matches(Registration entry, Registration requested)
            {
                var sameReceiver = Compare(TokenKind.EqualsEquals, entry.Receiver, requested.Receiver);
                var sameMethod = Compare(TokenKind.EqualsEquals, entry.Implementation, requested.Implementation);
                return BinaryValue(location, TokenKind.Ampersand, sameReceiver, sameMethod, boolean);
            }
        }
    }
}
