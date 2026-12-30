// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lexing;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private Operand PackPresent(SourceLocation location, PrimitiveType type, Operand value)
        {
            if (type.Kind == PrimitiveKind.ObjectReference)
                return ConvertInteger(location, value, type);
            var result = Temp(type);
            var place = Place(result);
            Add(new WritePlace(location, place with { Type = types["boolean"] }, Integer(types["boolean"], 1)));
            Add(new WritePlace(location, place with { Type = value.Type, Offset = type.Nominal!.Fields[1].Offset }, value));
            return result;
        }

        private Operand TestPresence(SourceLocation location, Operand source)
        {
            if (source.Type.Kind == PrimitiveKind.ObjectReference)
                return BinaryValue(location, TokenKind.BangEquals, source, Integer(source.Type, 0), types["boolean"]);
            return ReadAt(location, Place(source) with { Type = types["boolean"] });
        }

        private Operand UnpackPresent(SourceLocation location, Operand source)
        {
            var type = source.Type.PresentType!;
            if (type.Kind == PrimitiveKind.ObjectReference)
                return ConvertInteger(location, source, type);
            return ReadAt(location, Place(source) with { Type = type, Offset = source.Type.Nominal!.Fields[1].Offset });
        }

        private Operand? ResolvePresence(SourceLocation location, Operand? source,
            BoundFailureHandler handler, PrimitiveType result)
        {
            if (source is not { } optional)
            {
                Statement(handler.Body);
                return null;
            }

            var present = NewBlock();
            var absent = NewBlock();
            var join = NewBlock();
            VariableSymbol? slot = null;
            if (handler.YieldType is not null)
            {
                slot = new VariableSymbol("", location, result, false);
                _slots.Add(slot);
            }
            End(new Branch(location, TestPresence(location, optional), present.Id, absent.Id));
            _current = present;
            if (slot is not null)
                Add(new Store(location, slot, UnpackPresent(location, optional)));
            End(new Jump(location, join.Id));

            _current = absent;
            _yieldTargets.Push((slot, join.Id, _cleanups.Count));
            Statement(handler.Body);
            _yieldTargets.Pop();
            if (_current.Exit is null)
                End(new Jump(location, join.Id));

            _current = join;
            if (slot is null)
                return null;
            var resolved = Temp(result);
            Add(new Load(location, resolved, slot));
            return resolved;
        }
    }
}
