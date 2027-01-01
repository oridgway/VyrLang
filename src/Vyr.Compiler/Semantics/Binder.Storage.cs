// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private static PrimitiveType ValueType(PrimitiveType type) =>
        type.Kind == PrimitiveKind.Binding ? type.Element! : type;

    private static BoundExpression ReadVariable(SourceLocation location, VariableSymbol variable)
    {
        var slot = new BoundRead(location, variable);
        return variable.Type.Kind == PrimitiveKind.Binding
            ? new BoundDereference(location, variable.Type.Element!, slot) : slot;
    }

    private static bool IsBindingTarget(PrimitiveType type) => type.PresentType is null && type.Kind is not
        (PrimitiveKind.Error or PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo or
         PrimitiveKind.Binding or PrimitiveKind.Slice or PrimitiveKind.Callable or PrimitiveKind.ObjectReference or PrimitiveKind.RawStorage);

    private static bool IsVolatileStorage(PrimitiveType type) => ArrayLeaf(type).Kind is
        PrimitiveKind.Signed or PrimitiveKind.Unsigned or PrimitiveKind.Float or PrimitiveKind.Address or
        PrimitiveKind.Boolean or PrimitiveKind.Char or PrimitiveKind.Enum or PrimitiveKind.PanicReason ||
        type.Kind == PrimitiveKind.ObjectReference;

    private BoundExpression BindAccess(UnarySyntax syntax, PrimitiveType? expected)
    {
        var operand = Unwrap(syntax.Operand);
        if (expected?.Kind == PrimitiveKind.Slice || operand is SelectionSyntax { Index: RangeSyntax } ||
            Probe(operand)?.Kind == PrimitiveKind.Slice || operand is LiteralSyntax)
            return BindSlice(syntax, expected);
        var target = BindExpression(operand, storagePath: true);
        var path = GetStoragePath(target);
        bool writable = syntax.Operator.Kind == TokenKind.WritableKeyword;
        if (!IsBindingTarget(target.Type) || !path.Addressable || path.Layout || writable && path.Readonly)
            return Fail(syntax, "Storage binding is outside the eligible addressable storage and permission rules.");
        var type = _types.Binding(target.Type, writable, path.Volatile);
        return new BoundReference(syntax.Location, type, target)
        {
            Constant = RelocatedStorage(target, type),
        };
    }

    private BoundExpression BindAddress(UnarySyntax syntax)
    {
        var address = _types["address"];
        if (AddressableMethod(syntax.Operand) is { } method)
            return Literal(syntax.Location, new(address, 0, Address: new(method.LinkName, true, 0)));
        var target = BindExpression(syntax.Operand, storagePath: true);
        if (target.Type.PresentType is not null)
            return Fail(syntax, "addr requires resolving a potentially absent value.");
        if (target.Type.Kind == PrimitiveKind.Slice)
            return new BoundSliceAddress(syntax.Location, address, target);
        if (target.Type.Kind == PrimitiveKind.ObjectReference)
            return new BoundConversion(syntax.Location, address, target, ConversionKind.Identity);
        if (target is BoundObjectField { Embedded: true, Type.Kind: PrimitiveKind.Array })
            return new BoundCollectionAddress(syntax.Location, address, target);
        if (!GetStoragePath(target).Addressable)
            return Fail(syntax, "addr requires addressable storage.");
        return new BoundCollectionAddress(syntax.Location, address, target)
        {
            Constant = RelocatedStorage(target, address),
        };
    }

    private BoundExpression BindMapping(MappingSyntax syntax)
    {
        var address = BindExpression(syntax.Address, _types["address"]);
        bool writable = syntax.Mode.Kind == TokenKind.WritableKeyword;
        bool volatility = syntax.Volatile is not null;
        if (syntax.Type is CollectionTypeSyntax slice && Text(slice.Name) == "Slice")
        {
            var type = ResolveCollection(slice, new(syntax.Location, syntax.Mode, syntax.Volatile, slice));
            if (type == Error || syntax.Count is not { } countSyntax)
                return Fail(syntax, "A slice mapping requires a qualified slice and a count.");
            if (!EnsureStoredRepresentation(type, syntax.Location))
                return new BoundError(syntax.Location, Error);
            var count = BindEndpoint(countSyntax)!;
            ConstantValue? constant = null;
            if (RangeConstant(count, null) is { } length)
            {
                var representation = _types.Representation(type.Element!);
                if (length < 0 || length > uint.MaxValue || length * representation.Size > uint.MaxValue ||
                    length != 0 && address.Constant is { Address: null } known &&
                    (known.Bits % (uint)representation.Alignment != 0 || known.Bits + length * representation.Size > uint.MaxValue))
                    return Fail(syntax, "Slice mapping has a statically invalid representation.");
                if (length != 0)
                    ValidateKnownMapping(syntax, address, type.Element!, writable, volatility, (uint)length);
                if (_bindingStaticInitializer && address.Constant is { } mapped &&
                    (mapped.Address is null || length == 0 ||
                     mapped.Address.Storage is not null && KnownAddressOrigin(address) is { } origin &&
                     origin.Storage is BoundRead { Variable: StaticFieldSymbol storage } &&
                     OffsetAlignment(Math.Max(storage.PlacementAlignment, _types.Representation(storage.Type).Alignment),
                         origin.Offset) >= representation.Alignment))
                    constant = new(type, (uint)length, Slice: new(null, null, 0, mapped));
            }
            else
                ValidateKnownMapping(syntax, address, type.Element!, writable, volatility, null);
            return new BoundMappedSlice(syntax.Location, type, address, count) { Constant = constant };
        }

        var target = ResolveType(syntax.Type);
        if (!IsBindingTarget(target) || ArrayLeaf(target).Kind is PrimitiveKind.Callable or PrimitiveKind.ObjectReference ||
            volatility && !IsVolatileStorage(target) || syntax.Count is not null)
            return Fail(syntax, "Invalid ordinary mapped storage type or qualification.");
        if (!EnsureStoredRepresentation(target, syntax.Location))
            return new BoundError(syntax.Location, Error);
        int alignment = _types.Representation(target).Alignment;
        if (address.Constant is { Address: null } value && value.Bits % (uint)alignment != 0)
            return Fail(syntax, "Mapped address is statically misaligned.");
        ValidateKnownMapping(syntax, address, target, writable, volatility, 1);
        var binding = _types.Binding(target, writable, volatility);
        return new BoundMappedReference(syntax.Location, binding, address)
        {
            Constant = address.Constant is { } valueAddress ? valueAddress with { Type = binding } : null,
        };
    }

    private ConstantValue? RelocatedStorage(BoundExpression target, PrimitiveType type) =>
        StaticCollectionStorage(target) is { } storage
            ? new(type, 0, Address: new(storage.Field.LinkName, false, storage.Offset, storage.Field)) : null;

    private ConstantValue? FoldAddressBinary(TokenKind operation, PrimitiveType result, ConstantValue left, ConstantValue right)
    {
        if (left.Address is null && right.Address is null)
            return _constants.Binary(operation, result, left, right);
        if (left.Address is { } origin && right.Address is null && right.Type.IsInteger &&
            _constants.MathematicalInteger(right) is var distance && distance >= long.MinValue && distance <= long.MaxValue &&
            operation is TokenKind.Plus or TokenKind.Minus)
        {
            long offset = operation == TokenKind.Plus ? (long)distance : unchecked(-(long)distance);
            return new(result, 0, Address: origin with { Offset = unchecked((int)(origin.Offset + offset)) });
        }
        if (left.Address is { } a && right.Address is { } b &&
            (a.Storage is not null && b.Storage is not null
                ? ReferenceEquals(a.Storage, b.Storage)
                : a.External == b.External && a.EffectiveSymbol == b.EffectiveSymbol))
        {
            bool same = unchecked((uint)a.Offset) == unchecked((uint)b.Offset);
            return operation switch
            {
                TokenKind.Minus => new(result, unchecked((uint)(a.Offset - b.Offset))),
                TokenKind.EqualsEquals => new(result, same ? 1UL : 0UL),
                TokenKind.BangEquals => new(result, same ? 0UL : 1UL),
                TokenKind.LessEquals or TokenKind.GreaterEquals when same => new(result, 1),
                TokenKind.Less or TokenKind.Greater when same => new(result, 0),
                _ => null,
            };
        }
        return null;
    }

    private void ApplyPlacement(VariableSymbol variable, DefinitionListSyntax? parameters)
    {
        if (parameters is null)
            return;
        foreach (var parameter in parameters.Items)
        {
            if (Text(parameter.Name) == "voidable" && variable.Type.PresentType is not null ||
                Text(parameter.Name) == "static" && variable is StaticFieldSymbol { Owner.ReferenceType: not null } ||
                Text(parameter.Name) == "replace" && variable is not StaticFieldSymbol &&
                variable.Type.Kind is PrimitiveKind.Binding or PrimitiveKind.Slice)
                continue;
            if (Text(parameter.Name) == "native" && parameter.Value is LiteralSyntax { Token.DecodedText: { } native } &&
                IsBoundaryName(native) && (variable is StaticFieldSymbol || variable.Duration == StorageDuration.Persistent) &&
                variable.Type.Kind is not (PrimitiveKind.ObjectReference or PrimitiveKind.Binding or PrimitiveKind.Slice or PrimitiveKind.Callable) &&
                variable.Type.PresentType is null)
            {
                variable.NativeName = native;
                if (variable is not StaticFieldSymbol)
                    _nativeReservations.Add(variable);
            }
            else if (Text(parameter.Name) == "alignment" && parameter.Value is ExpressionSyntax expression &&
                variable.Type.Kind is not (PrimitiveKind.Error or PrimitiveKind.Binding or PrimitiveKind.Slice or
                    PrimitiveKind.ObjectReference or PrimitiveKind.Callable))
            {
                var alignment = BindExpression(expression, Probe(expression) ?? _types["usize"]);
                if (alignment.Constant is { Address: null } value && value.Type.IsInteger &&
                    _constants.MathematicalInteger(value) is var number && number > 0 && number <= 1 << 29 &&
                    (number & (number - 1)) == 0 && number >= _types.Representation(variable.Type).Alignment)
                    variable.PlacementAlignment = (int)number;
                else
                    Report(parameter.Location, "Placement alignment requires a supported power of two at least as strong as natural alignment.");
            }
            else if (Text(parameter.Name) == "section" &&
                parameter.Value is LiteralSyntax { Token.DecodedText: { } name } && IsBoundaryName(name))
                variable.Section = name;
            else
                Unsupported(parameter, "This storage placement");
        }
    }

    private static bool IsBoundaryName(string name) => name.Length != 0 && name.All(character => character is >= '!' and <= '~');

    // Remember exact direct mappings only within straight-line binding. Unknown
    // aliases and control transfers are left to the source lifetime contract.
    private readonly Dictionary<(VariableSymbol Reservation, long Offset), (PrimitiveType Type, uint Count)> _rawMappings = [];

    private void ValidateKnownMapping(MappingSyntax syntax, BoundExpression address, PrimitiveType target,
        bool writable, bool volatility, uint? count)
    {
        if (count is null || KnownAddressOrigin(address) is not { } origin)
        {
            _rawMappings.Clear();
            return;
        }
        var path = GetStoragePath(origin.Storage);
        if (origin.Storage.Type.Kind == PrimitiveKind.RawStorage)
        {
            if (origin.Offset < 0 || origin.Storage is not BoundRead { Variable.RequestedCapacity: not null } &&
                (ulong)origin.Offset + (ulong)_types.Representation(target).Size * count.Value > origin.Storage.Type.Extent)
                Report(syntax.Location, "Mapping exceeds the known raw reservation.");
            if (origin.Storage is BoundRead { Variable: not StaticFieldSymbol } raw &&
                raw.Variable.Duration != StorageDuration.Persistent)
            {
                var key = (raw.Variable, origin.Offset);
                if (_rawMappings.TryGetValue(key, out var previous))
                {
                    long oldStride = _types.Representation(previous.Type).Size;
                    long newSize = _types.Representation(target).Size * count.Value;
                    if (ReferenceEquals(_replacement, syntax))
                    {
                        if (newSize < oldStride * previous.Count && newSize % oldStride != 0 &&
                            !CoversReplacement(previous.Type, 0, newSize))
                            Report(syntax.Location, "Replacement only partially covers the known raw-backed contents.");
                        _rawMappings.Remove(key);
                    }
                    else if (previous.Type != target && !(count == 1 && Match(previous.Type, 0, false, false)))
                        Report(syntax.Location, "Mapping conflicts with the known raw-backed typed contents. Use an eligible replacement.");
                }
                _rawMappings.TryAdd(key, (target, count.Value));
            }
            return;
        }
        if (ReferenceEquals(_replacement, syntax))
        {
            _rawMappings.Clear();
            if (!writable || path.Readonly ||
                !CoversReplacement(origin.Storage.Type, origin.Offset, _types.Representation(target).Size * count.Value))
                Report(syntax.Location, "Replacement must fully cover eligible mutable passive contents.");
            return;
        }
        if (!Match(origin.Storage.Type, origin.Offset, path.Readonly, path.Volatile))
            Report(syntax.Location, "Mapping conflicts with the known typed storage or its access qualifications.");

        bool Match(PrimitiveType storage, long offset, bool readOnly, bool isVolatile)
        {
            if (offset < 0 || offset >= _types.Representation(storage).Size)
                return false;
            if (offset == 0 && storage == target && count == 1)
                return (!writable || !readOnly) && volatility == isVolatile;
            if (storage.Kind == PrimitiveKind.Array)
            {
                long stride = _types.Representation(storage.Element!).Size;
                if (storage.Element == target && offset % stride == 0 && offset / stride + count.Value <= storage.Extent)
                    return (!writable || !readOnly) && volatility == isVolatile;
                if (count == 1)
                    return Match(storage.Element!, offset % stride, readOnly, isVolatile);
            }
            if (storage.Nominal is { Type.IsComposite: true } nominal)
            {
                foreach (var field in nominal.Fields)
                    if (offset >= field.Offset && offset - field.Offset < _types.Representation(field.Type).Size)
                        return Match(field.Type, offset - field.Offset, readOnly || field.IsReadonly, isVolatile || field.IsVolatile);
            }
            return false;
        }
    }

    private bool CoversReplacement(PrimitiveType type, long offset, long size)
    {
        if (offset < 0 || size <= 0)
            return false;
        long extent = _types.Representation(type).Size;
        if (offset == 0 && size == extent)
            return !type.ContainsReadonly && ArrayLeaf(type).Kind is not
                (PrimitiveKind.ObjectReference or PrimitiveKind.Callable or PrimitiveKind.Binding or PrimitiveKind.Slice);
        if (type.Kind == PrimitiveKind.Array)
        {
            long stride = _types.Representation(type.Element!).Size;
            if (offset < extent && offset % stride == 0 && size % stride == 0 && size <= extent - offset)
                return !type.ContainsReadonly && ArrayLeaf(type).Kind is not (PrimitiveKind.ObjectReference or PrimitiveKind.Callable);
        }
        if (type.Nominal is { Type.IsComposite: true } nominal)
            foreach (var field in nominal.Fields)
                if (!field.IsReadonly && offset >= field.Offset && offset - field.Offset < _types.Representation(field.Type).Size)
                    return CoversReplacement(field.Type, offset - field.Offset, size);
        return false;
    }

    private (BoundExpression Storage, long Offset)? KnownAddressOrigin(BoundExpression address)
    {
        if (address.Constant?.Address is { Storage: { } field, Offset: var offset })
            return (new BoundRead(address.Location, field), offset);
        if (address is BoundCollectionAddress extraction)
            return StorageOrigin(extraction.Receiver);
        if (address is BoundConversion { Conversion: ConversionKind.Identity } conversion)
            return KnownAddressOrigin(conversion.Operand);
        if (address is BoundBinary binary && binary.Operator is TokenKind.Plus or TokenKind.Minus &&
            binary.Right.Constant is { Address: null } displacement && displacement.Type.IsInteger &&
            KnownAddressOrigin(binary.Left) is { } origin)
        {
            var value = _constants.MathematicalInteger(displacement);
            if (value >= long.MinValue && value <= long.MaxValue)
                return (origin.Storage, unchecked((int)(origin.Offset + (binary.Operator == TokenKind.Plus ? (long)value : -(long)value))));
        }
        return null;
    }

    private (BoundExpression Storage, long Offset) StorageOrigin(BoundExpression expression)
    {
        if (expression is BoundCompositeField field)
        {
            var parent = StorageOrigin(field.Receiver);
            return (parent.Storage, parent.Offset + field.Field.Offset);
        }
        if (expression is BoundCollectionIndex index && index.Receiver.Type.Kind == PrimitiveKind.Array &&
            index.Index.Constant is { Address: null } element)
        {
            var parent = StorageOrigin(index.Receiver);
            return (parent.Storage, parent.Offset + (long)element.Bits * _types.Representation(index.Type).Size);
        }
        return (expression, 0);
    }

    private void ValidatePlacedVolatility(VariableSymbol slot)
    {
        if (!_types.HasRepresentation(slot.Type))
            return;
        int alignment = Math.Max(slot.PlacementAlignment, _types.Representation(slot.Type).Alignment);
        Check(slot.Type, slot.IsVolatile, alignment);

        void Check(PrimitiveType type, bool volatility, int guaranteedAlignment)
        {
            if (type.Kind == PrimitiveKind.Array)
            {
                var element = _types.Representation(type.Element!);
                Check(type.Element!, volatility, type.Extent == 1 ? guaranteedAlignment : OffsetAlignment(guaranteedAlignment, element.Size));
            }
            else if (type.Nominal is { Type.IsComposite: true } nominal)
            {
                foreach (var field in nominal.Fields)
                    Check(field.Type, field.IsVolatile, OffsetAlignment(guaranteedAlignment, field.Offset));
            }
            else if (volatility && _types.Representation(type).Size is 2 or 4 &&
                guaranteedAlignment < _types.Representation(type).Size)
                Report(slot.Location, "Storage placement cannot guarantee required volatile alignment.");
        }
    }

    private static int OffsetAlignment(int alignment, long offset)
    {
        while (offset % alignment != 0)
            alignment /= 2;
        return alignment;
    }

    private void ValidateFreshInitializer(BoundExpression initializer, bool volatility)
    {
        switch (initializer)
        {
            case BoundArrayLiteral array:
                foreach (var element in array.Elements)
                    ValidateFreshInitializer(element, volatility);
                break;
            case BoundCompositeLiteral composite:
                foreach (var field in composite.Initializers)
                    ValidateFreshInitializer(field.Value, field.Field.IsVolatile);
                break;
            default:
                if (volatility && _types.HasRepresentation(initializer.Type) &&
                    _types.Representation(initializer.Type).Size is not (1 or 2 or 4))
                    Report(initializer.Location, "The target does not support this volatile initialisation width.");
                break;
        }
    }

    private ulong? KnownNumericLocation(BoundExpression value) => value switch
    {
        BoundDereference { Reference: BoundMappedReference { Address.Constant: { Address: null } address } } => address.Bits,
        BoundMappedSlice { Address.Constant: { Address: null } address } => address.Bits,
        BoundCompositeField field when KnownNumericLocation(field.Receiver) is { } parent =>
            unchecked((uint)(parent + (ulong)field.Field.Offset)),
        BoundCollectionIndex index when KnownNumericLocation(index.Receiver) is { } parent &&
            index.Index.Constant is { Address: null } element =>
            unchecked((uint)(parent + element.Bits * (ulong)_types.Representation(index.Type).Size)),
        _ => null,
    };

    private void ValidateStorageOperation(BoundExpression expression)
    {
        var path = GetStoragePath(expression);
        if (expression.Type.ContainsVolatile || path.Volatile && expression.Type.IsAggregate)
            Report(expression.Location, "A whole-value operation cannot copy volatile storage.");
        else if (path.Volatile && _types.HasRepresentation(expression.Type))
        {
            long width = _types.Representation(expression.Type).Size;
            if (width is not (1 or 2 or 4))
                Report(expression.Location, "The target does not support this volatile access width.");
            else if (KnownNumericLocation(expression) is { } address && address % (ulong)width != 0)
                Report(expression.Location, "Volatile access is statically misaligned.");
        }
    }

    private BoundStatement BindSlotAssignment(AssignmentSyntax syntax, VariableSymbol slot)
    {
        if (slot.Type.Kind == PrimitiveKind.RawStorage)
        {
            Report(syntax.Target.Location, "A raw reservation cannot be assigned.");
            return new BoundCompileTimeStatement(syntax.Location);
        }
        if (slot.Type.Kind == PrimitiveKind.Binding &&
            Unwrap(syntax.Value) is not (MappingSyntax or UnarySyntax { Operator.Kind: TokenKind.ViewKeyword or TokenKind.WritableKeyword }))
            return BindStorageWrite(syntax, ReadVariable(syntax.Target.Location, slot));
        if (!slot.IsMutable || slot.Type.ContainsReadonly)
            Report(syntax.Target.Location, slot is StaticFieldSymbol
                ? "Assignment requires a mutable static field without readonly constituents."
                : "Assignment requires a mutable local variable without readonly constituents.");
        RequireExplicitSliceAccess(syntax.Value, slot.Type);
        if (slot.Type.Kind != PrimitiveKind.Binding)
            ValidateStorageOperation(new BoundRead(syntax.Target.Location, slot));
        return new BoundAssign(syntax.Location, slot, BindExpression(syntax.Value, slot.Type));
    }

    private BoundStatement BindStorageWrite(AssignmentSyntax syntax, BoundExpression target)
    {
        var path = GetStoragePath(target);
        if (target.Type.Kind == PrimitiveKind.RawStorage || !path.Addressable ||
            (path.Readonly || target.Type.ContainsReadonly) && !HasConstructorAuthority(target))
            Report(target.Location, "Assignment requires mutable addressable storage without readonly constituents.");
        ValidateStorageOperation(target);
        return new BoundWriteStorage(syntax.Location, target, BindExpression(syntax.Value, target.Type));
    }
}
