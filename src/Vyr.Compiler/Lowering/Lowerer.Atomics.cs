// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private Operand? LowerAtomic(BoundAtomic atomic)
        {
            var location = atomic.Location;
            var type = atomic.OperandType;
            MemoryPlace? storage = atomic.Storage is { } designation ? CollectionPlace(designation) : null;
            var operands = atomic.Operands.Select(Value).ToImmutableArray();
            if (_current.Exit is not null)
                return atomic.Type.Kind == PrimitiveKind.Void ? null : Integer(atomic.Type, 0);
            if (type.Kind == PrimitiveKind.Float && types.FloatingPoint.FlushToZero && atomic.Rmw is "add" or "sub")
            {
                // The software FTZ policy must run on every candidate from
                // the exclusive loop without changing the captured operand.
                var retry = NewBlock();
                var done = NewBlock();
                End(new Jump(location, retry.Id));
                _current = retry;
                var observed = Temp(type);
                Add(new NativeAtomic(location, observed, "load", "load", type, storage, [], AtomicOrdering.Relaxed));
                var replacement = BinaryValue(location, atomic.Rmw == "add" ? TokenKind.Plus : TokenKind.Minus,
                    observed, operands[0], type);
                var success = Temp(types["boolean"]);
                Add(new NativeAtomic(location, success, "compareExchange", "compareExchange", type, storage,
                    [observed, replacement], atomic.Ordering));
                End(new Branch(location, success, done.Id, retry.Id));
                _current = done;
                return atomic.Type.Kind == PrimitiveKind.Void ? null : observed;
            }
            Operand? result = atomic.Type.Kind == PrimitiveKind.Void ? null : Temp(atomic.Type);
            Add(new NativeAtomic(location, result, atomic.Operation, atomic.Rmw, type, storage, operands, atomic.Ordering));
            return result;
        }
    }
}
