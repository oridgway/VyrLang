// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text;
using Vyr.Compiler.Source;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private bool _collectionRepresentationsReady;
    private int _iterations;

    private BoundExpression BindFill(InvocationSyntax syntax, MemberSyntax member)
    {
        var receiver = BindExpression(member.Receiver, storagePath: true);
        var path = GetStoragePath(receiver);
        if (receiver.Type.Kind is not (PrimitiveKind.Array or PrimitiveKind.Slice) ||
            (receiver.Type.Kind == PrimitiveKind.Slice ? !receiver.Type.WritableAccess : !path.Addressable || path.Readonly) ||
            path.Volatile || receiver.Type.VolatileAccess || receiver.Type.ContainsReadonly || receiver.Type.ContainsVolatile ||
            receiver.Type.Element!.ContainsReadonly || receiver.Type.Element.ContainsVolatile)
            return Fail(syntax, "fill requires mutable non-volatile array storage.");
        if (syntax.Arguments is not [var argument])
            return Fail(syntax, "fill requires exactly one value.");
        var leaf = ArrayLeaf(receiver.Type.Element!);
        return new BoundFill(syntax.Location, _types["void"], receiver, BindExpression(argument, leaf));
    }

    private BoundStatement BindIteration(IterationSyntax syntax)
    {
        var receiver = BindExpression(syntax.Receiver, storagePath: true);
        bool binding = syntax.Mode is not null;
        bool writable = syntax.Mode?.Kind == TokenKind.WritableKeyword;
        var path = GetStoragePath(receiver);
        if (binding && (path.Layout || receiver.Type.Kind != PrimitiveKind.Slice && !path.Addressable ||
            writable && (receiver.Type.Kind == PrimitiveKind.Slice ? !receiver.Type.WritableAccess : path.Readonly)) ||
            receiver.Type.Kind is not (PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice) ||
            receiver.Type.ContainsVolatile ||
            binding && receiver.Type.Element!.Kind is PrimitiveKind.Callable or PrimitiveKind.ObjectReference)
        {
            Unsupported(syntax, "This forEach receiver or binding mode");
            return new BoundCompileTimeStatement(syntax.Location);
        }

        var previous = _scope;
        int loops = _loops;
        var previousYield = _failureYieldType;
        _failureYieldType = null;
        _scope = new(previous);
        _loops = 0;
        _iterations++;
        try
        {
            var index = new VariableSymbol(syntax.Index is { } name ? Text(name) : "", syntax.Location, _types["usize"], false);
            if (syntax.Index is not null)
                DeclareLocal(index);
            bool volatility = path.Volatile || receiver.Type.VolatileAccess;
            var element = new VariableSymbol(Text(syntax.Element), syntax.Location, receiver.Type.Element!, !binding || writable)
            {
                IsVolatile = binding && volatility,
            };
            if (!binding && volatility && (element.Type.IsAggregate || _types.Representation(element.Type).Size is not (1 or 2 or 4)))
                Report(syntax.Location, "Value iteration requires an eligible volatile access width.");

            DeclareLocal(element);
            return new BoundIteration(syntax.Location, receiver, index, element, BindBlock(syntax.Body), binding);
        }
        finally
        {
            _iterations--;
            _loops = loops;
            _failureYieldType = previousYield;
            _scope = previous;
        }
    }

    private PrimitiveType ResolveCollection(CollectionTypeSyntax syntax, QualifiedTypeSyntax? qualifier)
    {
        string name = Text(syntax.Name);
        if (name == "Storage")
            return syntax.Extents is [var capacity] && CollectionExtent(capacity) is { } bytes
                ? _types.Collection(PrimitiveKind.RawStorage, _types["u8"], bytes) : Error;
        if (name == "String")
        {
            if (syntax.Extents is not [var capacity] || CollectionExtent(capacity) is not { } count)
                return Error;
            if (count > (uint.MaxValue - _types.Target.PointerSize) / 4)
            {
                Report(syntax.Location, "String representation exceeds the target usize size.");
                return Error;
            }
            return _types.Collection(PrimitiveKind.String, _types["char"], count);
        }
        if (name is not ("Array" or "Slice") || syntax.Element is not { } elementSyntax)
        {
            Unsupported(syntax, "This collection type");
            return Error;
        }
        var element = ResolveType(elementSyntax.Type);
        if (element == Error)
            return Error;
        if (elementSyntax.Voidable is not null && element.Kind != PrimitiveKind.ObjectReference || elementSyntax.Type is QualifiedTypeSyntax ||
            element.Kind is PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo or PrimitiveKind.Slice or PrimitiveKind.Binding or PrimitiveKind.RawStorage)
        {
            Report(syntax.Location, "Collection element type is not eligible.");
            return Error;
        }
        if (elementSyntax.Voidable is not null)
            element = _types.Voidable(element, elementSyntax.Location);
        if (name == "Slice")
        {
            if (qualifier is null || qualifier.Volatile is not null && (!IsVolatileStorage(element) || element.Kind == PrimitiveKind.ObjectReference))
            {
                Report(syntax.Location, "A slice requires explicit access and an eligible element for its volatility.");
                return Error;
            }
            return _types.Collection(PrimitiveKind.Slice, element, 0, Text(qualifier.Mode) == "writable", qualifier.Volatile is not null);
        }

        foreach (var extent in syntax.Extents.Reverse())
        {
            if (CollectionExtent(extent) is not { } length)
                return Error;
            element = _types.Collection(PrimitiveKind.Array, element, length);
        }
        return !_collectionRepresentationsReady || _embeddedFieldType || EnsureStoredRepresentation(element, syntax.Location) ? element : Error;
    }

    private bool _embeddedFieldType;

    private void RequireExplicitSliceAccess(ExpressionSyntax syntax, PrimitiveType? type)
    {
        if (type?.Kind is PrimitiveKind.Slice or PrimitiveKind.Binding &&
            Unwrap(syntax) is not (UnarySyntax { Operator.Kind: TokenKind.ViewKeyword or TokenKind.WritableKeyword } or MappingSyntax))
            Report(syntax.Location, "Qualified access requires an explicit view or writable expression.");
    }

    private BoundExpression BindSlice(UnarySyntax syntax, PrimitiveType? expected)
    {
        bool writable = syntax.Operator.Kind == TokenKind.WritableKeyword;
        var operand = Unwrap(syntax.Operand);
        if (operand is LiteralSyntax { Token.Kind: TokenKind.TextLiteral } literal)
        {
            if (writable || expected is not { Kind: PrimitiveKind.Slice, WritableAccess: false } || expected.Element != _types["char"])
                return Fail(syntax, "A literal-backed slice requires view Slice<char> context.");
            var count = (uint)literal.Token.DecodedText!.EnumerateRunes().Count();
            var text = BindStringLiteral(literal, _types.Collection(PrimitiveKind.String, _types["char"], Math.Max(count, 1)));
            return new BoundSlice(syntax.Location, expected, text, null, null)
            {
                Constant = text.Constant is { } contents
                    ? new(expected, count, Slice: new(null, contents, _types.Target.PointerSize)) : null,
            };
        }
        RangeSyntax? range = null;
        if (operand is SelectionSyntax { Index: RangeSyntax selection } indexed)
        {
            operand = indexed.Receiver;
            range = selection;
        }
        var source = BindExpression(operand, storagePath: true);
        var type = source.Type;
        var path = GetStoragePath(source);
        if (type.Kind is not (PrimitiveKind.Array or PrimitiveKind.Slice or PrimitiveKind.String))
            return UnsupportedExpression(syntax);
        if (range is null && type.Kind == PrimitiveKind.Array && expected?.Kind != PrimitiveKind.Slice)
            return UnsupportedExpression(syntax);
        if (type.Kind != PrimitiveKind.Slice && (!path.Addressable || type.Kind == PrimitiveKind.String && range is null) ||
            path.Layout || type.ContainsVolatile ||
            writable && (type.Kind == PrimitiveKind.Slice ? !type.WritableAccess : path.Readonly))
            return Fail(syntax, "Slice creation requires eligible non-volatile storage and compatible permissions.");
        var element = type.Element!;
        if (!EnsureStoredRepresentation(element, syntax.Location))
            return new BoundError(syntax.Location, Error);
        var start = BindEndpoint(range?.Start);
        var end = BindEndpoint(range?.End);
        var first = RangeConstant(start, 0);
        var limit = type.Kind == PrimitiveKind.Slice ? (uint?)null : type.Extent;
        var last = RangeConstant(end, type.Kind == PrimitiveKind.Array ? limit : null);
        if (first < 0 || last < 0 || first > uint.MaxValue || last > uint.MaxValue ||
            first > last || limit.HasValue && (first > limit.Value || last > limit.Value))
            return Fail(syntax, "Slice range is statically invalid.");
        bool volatility = type.Kind == PrimitiveKind.Slice ? type.VolatileAccess : path.Volatile;
        var result = _types.Collection(PrimitiveKind.Slice, element, 0, writable, volatility);
        var slice = new BoundSlice(syntax.Location, result, source, start, end);
        if (_bindingStaticInitializer && type.Kind == PrimitiveKind.Array && first is { } lo && last is { } hi &&
            StaticCollectionStorage(source) is { } storage)
        {
            long offset = storage.Offset + (long)lo * _types.Representation(element).Size;
            slice.Constant = new(result, (uint)(hi - lo), Slice: new(storage.Field, null, offset));
        }
        return slice;
    }

    private bool _bindingStaticInitializer;

    private (StaticFieldSymbol Field, long Offset)? StaticCollectionStorage(BoundExpression source) => source switch
    {
        BoundRead { Variable: StaticFieldSymbol field } => (field, 0),
        BoundCompositeField member when StaticCollectionStorage(member.Receiver) is { } storage =>
            (storage.Field, storage.Offset + member.Field.Offset),
        BoundCollectionIndex index when index.Receiver.Type.Kind == PrimitiveKind.Array &&
            index.Index.Constant is { Address: null } number && StaticCollectionStorage(index.Receiver) is { } storage =>
            (storage.Field, storage.Offset + (long)_constants.MathematicalInteger(number) * _types.Representation(index.Type).Size),
        _ => null,
    };

    private System.Numerics.BigInteger? RangeConstant(BoundExpression? expression, uint? fallback) =>
        expression is null ? fallback.HasValue ? new System.Numerics.BigInteger(fallback.Value) : null
            : expression.Constant is { Address: null } value && expression.Type.IsInteger ? _constants.MathematicalInteger(value) : null;

    private BoundExpression? BindEndpoint(ExpressionSyntax? syntax)
    {
        if (syntax is null)
            return null;
        var value = BindExpression(syntax, Probe(syntax) ?? _types["usize"]);
        return value.Type.IsInteger ? value : Fail(syntax, "A range endpoint must be an integer.");
    }

    private uint? CollectionExtent(ExpressionSyntax syntax)
    {
        var expression = BindExpression(syntax, Probe(syntax) ?? _types["usize"]);
        if (expression.Constant is { Address: null } value && expression.Type.IsInteger)
        {
            var count = _constants.MathematicalInteger(value);
            if (count > 0 && count <= uint.MaxValue)
                return (uint)count;
        }
        Report(syntax.Location, "A collection extent or capacity must be a positive compile-time integer fitting usize.");
        return null;
    }

    private bool EnsureStoredRepresentation(PrimitiveType type, SourceLocation location)
    {
        if (type.Kind == PrimitiveKind.Slice)
            return EnsureStoredRepresentation(type.Element!, location);
        if (_types.HasRepresentation(type))
            return true;
        if (type.Nominal is { } nominal)
            return EnsureRepresentation(nominal, location);
        if (type.Kind != PrimitiveKind.Array || !EnsureStoredRepresentation(type.Element!, location))
            return false;
        // Inner resolution can encounter another route to this array type.
        if (_types.HasRepresentation(type))
            return true;
        var element = _types.Representation(type.Element!);
        if (type.Extent > uint.MaxValue / element.Size)
        {
            Report(location, "Array representation exceeds the target usize size.");
            return false;
        }
        _types.SetRepresentation(type, new(element.Size * type.Extent, element.Alignment, 0));
        return true;
    }

    private static PrimitiveType ArrayLeaf(PrimitiveType type)
    {
        while (type.Kind == PrimitiveKind.Array)
            type = type.Element!;
        return type;
    }

    private static bool ContainsLayoutIneligibleValue(PrimitiveType type) => type.Kind switch
    {
        PrimitiveKind.Array => ContainsLayoutIneligibleValue(type.Element!),
        PrimitiveKind.String => true,
        PrimitiveKind.Composite => !type.Nominal!.ExactLayout,
        _ => false,
    };

    private BoundExpression BindArrayLiteral(ArrayLiteralSyntax syntax, PrimitiveType? expected)
    {
        if (expected?.Kind != PrimitiveKind.Array)
            return Fail(syntax, "An array literal requires an explicit array type context.");
        if (syntax.Elements.Length != expected.Extent)
            return Fail(syntax, $"An array literal requires exactly {expected.Extent} elements.");
        var elements = syntax.Elements.Select(element => BindExpression(element, expected.Element)).ToImmutableArray();
        return new BoundArrayLiteral(syntax.Location, expected, elements)
        {
            Constant = elements.All(element => element.Constant.HasValue)
                ? new(expected, 0, Fields: [.. elements.Select(element => element.Constant!.Value)]) : null,
        };
    }

    private bool IsCharacterSequence(PrimitiveType type) => type.Kind == PrimitiveKind.String ||
        type.Kind is PrimitiveKind.Array or PrimitiveKind.Slice && type.Element == _types["char"];

    private BoundExpression BindStringCopy(ExpressionSyntax syntax, BoundExpression source, PrimitiveType target)
    {
        if (source.Type.ContainsVolatile || source.Type.VolatileAccess || GetStoragePath(source).Volatile)
            return Fail(syntax, "A string copy requires a non-volatile character sequence.");
        if (source.Constant is { } constant)
        {
            if (constant.Fields.Length > target.Extent)
                return Fail(syntax, "String constant exceeds destination capacity.");
            return Literal(syntax.Location, new(target, (ulong)constant.Fields.Length, Fields: constant.Fields));
        }
        if (source.Type.Kind == PrimitiveKind.Array && source.Type.Extent > target.Extent)
            return Fail(syntax, "Character array exceeds destination string capacity.");
        return new BoundStringCopy(syntax.Location, target, source);
    }

    private BoundExpression BindStringOperation(InvocationSyntax syntax, MemberSyntax member, bool append)
    {
        var receiver = BindExpression(member.Receiver, storagePath: true);
        var path = GetStoragePath(receiver);
        if (receiver.Type.Kind != PrimitiveKind.String || path.Volatile ||
            append && (!path.Addressable || path.Readonly))
            return Fail(syntax, append ? "append requires mutable non-volatile string storage."
                : "equals requires a non-volatile string receiver.");
        if (syntax.Arguments is not [var argument])
            return Fail(syntax, "A string operation requires exactly one argument.");
        var other = Unwrap(argument) is LiteralSyntax { Token.Kind: TokenKind.TextLiteral } literal
            ? BindStringLiteral(literal, _types.Collection(PrimitiveKind.String, _types["char"],
                Math.Max(1u, (uint)literal.Token.DecodedText!.EnumerateRunes().Count())))
            : BindExpression(argument, storagePath: true);
        if ((!IsCharacterSequence(other.Type) && !(append && other.Type == _types["char"])) ||
            other.Type.ContainsVolatile || other.Type.VolatileAccess || GetStoragePath(other).Volatile)
            return Fail(argument, "This string operation requires a non-volatile character sequence.");
        if (append && (other.Type.Kind == PrimitiveKind.Char ? 1L :
            other.Constant is { } known ? known.Fields.Length :
            other.Type.Kind == PrimitiveKind.Array ? other.Type.Extent : 0L) > receiver.Type.Extent)
            return Fail(argument, "Append argument exceeds the receiver capacity.");

        if (!append && receiver.Constant is { } left && other.Constant is { } right)
            return Literal(syntax.Location, new(Boolean, left.Fields.SequenceEqual(right.Fields) ? 1UL : 0UL));
        return new BoundStringOperation(syntax.Location, append ? _types["void"] : Boolean, receiver, other, append);
    }

    private BoundExpression BindStringLiteral(LiteralSyntax syntax, PrimitiveType expected)
    {
        ImmutableArray<ConstantValue> characters = [.. syntax.Token.DecodedText!.EnumerateRunes()
            .Select(rune => new ConstantValue(_types["char"], (uint)rune.Value))];
        if (characters.Length > expected.Extent)
            return Fail(syntax, "Text literal exceeds string capacity.");
        return Literal(syntax.Location, new(expected, (ulong)characters.Length, Fields: characters));
    }

    private BoundExpression? BindCollectionProperty(MemberSyntax syntax, PrimitiveType type, string member, BoundExpression? receiver)
    {
        if (type.Kind is not (PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice))
            return null;
        if (!EnsureStoredRepresentation(type, syntax.Location))
            return new BoundError(syntax.Location, Error);
        ulong? fixedValue = member switch
        {
            "SIZE" when type.Kind != PrimitiveKind.Slice || receiver is null => (ulong)_types.Representation(type).Size,
            "ALIGNMENT" when type.Kind != PrimitiveKind.Slice || receiver is null => (ulong)_types.Representation(type).Alignment,
            "LENGTH" when type.Kind == PrimitiveKind.Array => type.Extent,
            "CAPACITY" when type.Kind == PrimitiveKind.String => type.Extent,
            _ => null,
        };
        if (fixedValue is { } number)
        {
            if (receiver is not null && RequiresReceiverEvaluation(receiver))
                return new BoundFixedProperty(syntax.Location, _types["usize"], receiver, number);
            return Literal(syntax.Location, new(_types["usize"], number));
        }
        if (type.Kind == PrimitiveKind.Slice && receiver is not null && member is "LENGTH" or "SIZE")
            return new BoundSliceProperty(syntax.Location, _types["usize"], receiver, member == "SIZE");
        if (type.Kind == PrimitiveKind.String && member == "LENGTH" && receiver is not null)
        {
            if (receiver.Constant is { } value)
                return Literal(syntax.Location, new(_types["usize"], value.Bits));
            return new BoundStringLength(syntax.Location, _types["usize"], receiver);
        }
        return null;
    }

    private BoundExpression BindIndex(SelectionSyntax syntax)
    {
        var receiver = BindExpression(syntax.Receiver, storagePath: true);
        if (receiver.Type.Kind is not (PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice))
            return Fail(syntax, "Indexing requires a supported collection.");
        if (syntax.Index is RangeSyntax)
            return Fail(syntax, "A range requires explicit slice access.");
        var index = BindExpression(syntax.Index, Probe(syntax.Index) ?? _types["usize"]);
        if (!index.Type.IsInteger)
            return Fail(syntax, "A collection index must be an integer.");
        uint limit = receiver.Type.Kind == PrimitiveKind.String && receiver.Constant is { } text
            ? (uint)text.Bits : receiver.Type.Kind == PrimitiveKind.Slice ? uint.MaxValue : receiver.Type.Extent;
        ConstantValue? constant = null;
        if (index.Constant is { Address: null } value)
        {
            var number = _constants.MathematicalInteger(value);
            if (number < 0 || number >= limit)
                return Fail(syntax.Index, "Collection index is statically out of bounds.");
            if (receiver.Constant is { } collection)
                constant = collection.Fields[(int)number];
        }
        return new BoundCollectionIndex(syntax.Location, receiver.Type.Element!, receiver, index) { Constant = constant };
    }

    private static bool RequiresReceiverEvaluation(BoundExpression expression) => expression.Constant is null && expression switch
    {
        BoundRead or BoundLiteral or BoundError => false,
        BoundCompositeField field => RequiresReceiverEvaluation(field.Receiver),
        BoundObjectField field => RequiresReceiverEvaluation(field.Receiver),
        BoundCollectionIndex index => RequiresReceiverEvaluation(index.Receiver) || RequiresReceiverEvaluation(index.Index),
        BoundDereference access => RequiresReceiverEvaluation(access.Reference),
        _ => true,
    };

    private static (bool Addressable, bool Readonly, bool Layout, bool Volatile) GetStoragePath(BoundExpression value) => value switch
    {
        BoundObjectField field => (!field.Embedded, field.Field.IsReadonly || field.Embedded, false, field.Field.IsVolatile),
        BoundRead read => (true, !read.Variable.IsMutable, false, read.Variable.IsVolatile),
        BoundDereference access => (true, !access.Reference.Type.WritableAccess, false, access.Reference.Type.VolatileAccess),
        BoundCompositeField field => (field.Addressable, field.ReadonlyPath, field.LayoutPath, field.VolatilePath),
        BoundCollectionIndex { Receiver.Type.Kind: PrimitiveKind.Slice } index =>
            (true, !index.Receiver.Type.WritableAccess, false, index.Receiver.Type.VolatileAccess),
        BoundCollectionIndex index => GetStoragePath(index.Receiver),
        _ => default,
    };
}
