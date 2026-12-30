// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private readonly PrimitiveType _memoryOrder;

    private PrimitiveType CreateMemoryOrder()
    {
        var location = new SourceLocation(SourceText.Decode([]).Source!, default);
        var symbol = new NominalTypeSymbol("MemoryOrder", location, true, PrimitiveKind.Enum, false)
        {
            Underlying = _types["u8"],
        };
        string[] names = ["relaxed", "acquire", "release", "acqRel", "seqCst"];
        symbol.EnumValues = [.. names.Select((_, index) => new ConstantValue(symbol.Type, (uint)index))];
        for (int i = 0; i < names.Length; i++)
            symbol.Members.Add(names[i], new ConstantSymbol(names[i], location, true)
                { Value = symbol.EnumValues[i], ResolvedType = symbol.Type });
        _types.SetRepresentation(symbol.Type, _types.Representation(_types["u8"]));
        _enumsComplete.Add(symbol);
        return symbol.Type;
    }

    private BoundExpression BindAtomic(AtomicSyntax syntax)
    {
        string operation = Text(syntax.Operation);
        var type = syntax.Type is { } typeSyntax ? ResolveType(typeSyntax) : Void;
        if (type == Error)
            return new BoundError(syntax.Location, Error);
        bool fence = operation == "fence";
        if (!fence && !_types.Target.AtomicOperandWidths.ContainsKey(type.Name))
            return Fail(syntax, "The target does not support this atomic operand type.");

        string rmw = operation.StartsWith("fetch", StringComparison.Ordinal)
            ? operation[5..].ToLowerInvariant() : operation;
        if ((rmw is "add" or "sub") && !(type.IsInteger || type.Kind == PrimitiveKind.Float) ||
            (rmw is "and" or "or" or "xor") && !type.IsInteger)
            return Fail(syntax, "This atomic operation is not defined for the specified type.");

        int required = operation switch { "fence" => 0, "load" => 1, "compareExchange" => 3, _ => 2 };
        if (syntax.Arguments.Length < required || syntax.Arguments.Length > required + 1)
            return Fail(syntax, "Invalid atomic argument count.");

        BoundExpression? location = null;
        if (!fence)
        {
            location = BindExpression(syntax.Arguments[0], type, storagePath: true);
            if (location.Type == Error)
                return location;
            var path = GetStoragePath(location);
            if (!path.Addressable || path.Layout || path.Volatile || operation != "load" && path.Readonly)
                return Fail(syntax.Arguments[0], "An atomic location requires eligible nonvolatile storage and write permission for mutation.");
            if (KnownNumericLocation(location) is { } address)
            {
                int width = _types.Target.AtomicOperandWidths[type.Name] / 8;
                if (address % (uint)width != 0)
                    return Fail(syntax.Arguments[0], "Atomic location is statically misaligned.");
                if (address is >= 0x40000000 and < 0x60000000 or >= 0x60000000 and < 0x70000000 or >= 0xe0000000)
                    return Fail(syntax.Arguments[0], "The address is in a device or flash region that cannot support ordinary RAM atomics.");
            }
        }

        var operands = syntax.Arguments.Skip(fence ? 0 : 1).Take(fence ? 0 : required - 1)
            .Select(operand => BindExpression(operand, type)).ToImmutableArray();
        AtomicOrdering order = AtomicOrdering.SeqCst;
        if (syntax.Arguments.Length > required)
        {
            var supplied = BindExpression(syntax.Arguments[^1], _memoryOrder);
            if (supplied.Constant is not { Address: null, Bits: <= 4 } constant)
                return Fail(syntax.Arguments[^1], "An atomic order must be an immediately evaluable MemoryOrder constant.");
            order = (AtomicOrdering)constant.Bits;
        }
        if (fence && order == AtomicOrdering.Relaxed ||
            operation == "load" && order is AtomicOrdering.Release or AtomicOrdering.AcqRel ||
            operation == "store" && order is AtomicOrdering.Acquire or AtomicOrdering.AcqRel)
            return Fail(syntax, "This MemoryOrder is incompatible with the atomic operation.");

        var result = operation is "load" or "exchange" || operation.StartsWith("fetch", StringComparison.Ordinal) ? type
            : operation == "compareExchange" ? Boolean : Void;
        return new BoundAtomic(syntax.Location, result, operation, rmw, type, location, operands, order);
    }
}
