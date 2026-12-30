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
        private MemoryPlace CollectionPlace(BoundExpression expression) => expression switch
        {
            BoundRead read when _allocatedLocals.TryGetValue(read.Variable, out var reservation) => reservation,
            BoundRead read when _iterationBindings.TryGetValue(read.Variable, out var alias) => alias,
            BoundRead read => Place(read.Variable),
            BoundDereference access => new(null, null, access.Type, 0,
                types.Representation(access.Type).Alignment, IndirectAddress: Value(access.Reference),
                Volatile: access.Reference.Type.VolatileAccess),
            BoundCompositeField field => Place(field),
            BoundObjectField field => Place(field),
            BoundCollectionIndex index => Place(index),
            _ => Place(Value(expression)),
        };

        private Operand ReadAt(SourceLocation location, MemoryPlace place)
        {
            var result = Temp(place.Type);
            Add(new ReadPlace(location, result, place));
            return result;
        }

        private void InitializeValue(BoundExpression value, MemoryPlace destination)
        {
            if (value is BoundCompositeLiteral composite)
                Initialize(composite, destination);
            else if (value is BoundArrayLiteral array)
            {
                var element = array.Type.Element!;
                var size = types.Representation(element).Size;
                for (int index = 0; index < array.Elements.Length; index++)
                    InitializeValue(array.Elements[index], destination with { Type = element, Offset = destination.Offset + size * index });
            }
            else
                Add(new WritePlace(value.Location, destination, Value(value)));
        }

        private void LowerIteration(BoundIteration iteration)
        {
            var (source, count) = CaptureCollection(iteration.Location, iteration.Receiver);
            if (!iteration.Binding)
                _slots.Add(iteration.Element);
            LowerCollectionLoop(iteration.Location, iteration.Index, count, (index, next) =>
            {
                bool embedded = iteration.Receiver is BoundObjectField { Embedded: true };
                var element = ElementPlace(iteration.Location, source,
                    embedded ? iteration.Element.Type.Class!.ObjectStorage! : iteration.Element.Type, index);
                if (iteration.Binding)
                    _iterationBindings.Add(iteration.Element, element);
                else
                    Add(new Store(iteration.Location, iteration.Element, embedded
                        ? ObjectAddress(iteration.Location, element, iteration.Element.Type) : ReadAt(iteration.Location, element)));
                _iterationNext.Push((next, _incomplete.Count));
                Statement(iteration.Body);
                _iterationNext.Pop();
                if (iteration.Binding)
                    _iterationBindings.Remove(iteration.Element);
            });
        }

        private void LowerFill(BoundFill fill)
        {
            var (source, extent) = CaptureCollection(fill.Location, fill.Receiver);
            var value = Value(fill.Value);
            var usize = types["usize"];
            var stride = types.Representation(fill.Receiver.Type.Element!).Size;
            var leafCount = (ulong)(stride / types.Representation(value.Type).Size);
            var count = leafCount == 1 ? extent : BinaryValue(fill.Location, TokenKind.Star, extent, Integer(usize, leafCount), usize);
            var slot = new VariableSymbol("", fill.Location, usize, false);
            LowerCollectionLoop(fill.Location, slot, count, (index, _) =>
                Add(new WritePlace(fill.Location, ElementPlace(fill.Location, source, value.Type, index), value)));
        }

        private void LowerCollectionLoop(SourceLocation location, VariableSymbol index, Operand count, Action<Operand, int> body)
        {
            _slots.Add(index);
            Add(new Store(location, index, Operand.From(new(index.Type, 0))));
            var test = NewBlock();
            var work = NewBlock();
            var advance = NewBlock();
            var done = NewBlock();
            End(new Jump(location, test.Id));
            _current = test;
            var current = Temp(index.Type);
            Add(new Load(location, current, index));
            var more = Temp(types["boolean"]);
            Add(new Binary(location, more, TokenKind.Less, current, count));
            End(new Branch(location, more, work.Id, done.Id));
            _current = work;
            body(current, advance.Id);
            if (_current.Exit is null)
                End(new Jump(location, advance.Id));
            _current = advance;
            var next = Temp(index.Type);
            Add(new Binary(location, next, TokenKind.Plus, current, Operand.From(new(index.Type, 1))));
            Add(new Store(location, index, next));
            End(new Jump(location, test.Id));
            _current = done;
        }

        private MemoryPlace ElementPlace(SourceLocation location, MemoryPlace source, PrimitiveType type, Operand index)
        {
            var element = types.Representation(type);
            var usize = types["usize"];
            var displacement = Temp(usize);
            Add(new Binary(location, displacement, TokenKind.Star, index, Operand.From(new(usize, (ulong)element.Size))));
            if (source.DynamicOffset is { } previous)
            {
                var combined = Temp(usize);
                Add(new Binary(location, combined, TokenKind.Plus, previous, displacement));
                displacement = combined;
            }
            return source with { Type = type, Alignment = Math.Min(source.Alignment, element.Alignment), DynamicOffset = displacement };
        }

        private Operand Integer(PrimitiveType type, ulong value) => Operand.From(new(type, value));

        private Operand BinaryValue(SourceLocation location, TokenKind operation, Operand left, Operand right, PrimitiveType resultType)
        {
            var result = Temp(resultType);
            Add(new Binary(location, result, operation, left, right));
            return result;
        }

        private Operand ConvertInteger(SourceLocation location, Operand value, PrimitiveType type)
        {
            if (value.Type == type)
                return value;
            var converted = Temp(type);
            Add(new ConvertValue(location, converted, ConversionKind.Integer, value));
            return converted;
        }

        private Operand CheckedIndex(SourceLocation location, Operand index, uint reason)
        {
            var usize = types["usize"];
            if (index.Type != usize)
                Check(location, CheckKind.IntegerConversion, index, usize, reason);
            return ConvertInteger(location, index, usize);
        }

        private void Require(SourceLocation location, Operand condition, uint reason)
        {
            var valid = NewBlock();
            var invalid = NewBlock();
            End(new Branch(location, condition, valid.Id, invalid.Id));
            invalid.Exit = new Panic(location, reason);
            _current = valid;
        }

        private (MemoryPlace Elements, Operand Count) CaptureCollection(SourceLocation location, BoundExpression receiver)
        {
            var source = CollectionPlace(receiver);
            return CaptureCollection(location, receiver.Type, source);
        }

        private (MemoryPlace Elements, Operand Count) CaptureCollection(SourceLocation location, PrimitiveType type, MemoryPlace source)
        {
            var usize = types["usize"];
            if (type.Kind == PrimitiveKind.Array)
                return (source, Integer(usize, type.Extent));
            int pointerSize = types.Target.PointerSize;
            if (type.Kind == PrimitiveKind.String)
                return (source with { Offset = source.Offset + pointerSize }, ReadAt(location, source with { Type = usize }));
            var address = ReadAt(location, source with { Type = types["address"] });
            var count = ReadAt(location, source with { Type = usize, Offset = source.Offset + pointerSize });
            // The descriptor holds no strengthened alignment guarantee.
            return (new(null, null, type, 0, 1, IndirectAddress: address, Volatile: type.VolatileAccess), count);
        }

        private Operand LowerStringCopy(BoundStringCopy copy)
        {
            var location = copy.Location;
            var (source, length) = CaptureCollection(location, copy.Source);
            var usize = types["usize"];
            Require(location, BinaryValue(location, TokenKind.LessEquals, length,
                Integer(usize, copy.Type.Extent), types["boolean"]), 8);
            var result = Temp(copy.Type);
            var destination = Place(result);
            Add(new ClearPadding(location, destination, types.Representation(copy.Type).Size));
            Add(new MoveCharacters(location, destination with { Offset = types.Target.PointerSize }, source, length));
            Add(new WritePlace(location, destination with { Type = usize }, length));
            return result;
        }

        private Operand? LowerStringOperation(BoundStringOperation operation)
        {
            var location = operation.Location;
            var receiver = operation.Append ? CollectionPlace(operation.Receiver) : Place(Value(operation.Receiver));
            var usize = types["usize"];
            var character = types["char"];
            (MemoryPlace Elements, Operand Count) other;
            if (operation.Other.Type == character)
            {
                var scalar = new VariableSymbol("", location, character, false);
                _slots.Add(scalar);
                Add(new Store(location, scalar, Value(operation.Other)));
                other = (Place(scalar), Integer(usize, 1));
            }
            else
                other = CaptureCollection(location, operation.Other);
            var (elements, count) = CaptureCollection(location, operation.Receiver.Type, receiver);
            if (!operation.Append)
            {
                var equal = Temp(types["boolean"]);
                Add(new EqualCharacters(location, equal, elements, count, other.Elements, other.Count));
                return equal;
            }

            var capacity = Integer(usize, operation.Receiver.Type.Extent);
            var room = BinaryValue(location, TokenKind.Minus, capacity, count, usize);
            Require(location, BinaryValue(location, TokenKind.LessEquals, other.Count, room, types["boolean"]), 8);
            var end = ElementPlace(location, elements, character, count);
            Add(new MoveCharacters(location, end, other.Elements, other.Count));
            Add(new WritePlace(location, receiver with { Type = usize },
                BinaryValue(location, TokenKind.Plus, count, other.Count, usize)));
            return null;
        }

        private Operand LowerMappedSlice(BoundMappedSlice mapping)
        {
            var location = mapping.Location;
            var address = Value(mapping.Address);
            var count = CheckedIndex(location, Value(mapping.Count), 7);
            var usize = types["usize"];
            var wide = types["u64"];
            var boolean = types["boolean"];
            var element = types.Representation(mapping.Type.Element!);
            var byteCount = BinaryValue(location, TokenKind.Star, ConvertInteger(location, count, wide),
                Integer(wide, (ulong)element.Size), wide);
            var exclusive = BinaryValue(location, TokenKind.Plus, ConvertInteger(location, address, wide), byteCount, wide);
            Require(location, BinaryValue(location, TokenKind.LessEquals, exclusive, Integer(wide, uint.MaxValue), boolean), 7);
            if (element.Alignment > 1)
            {
                var mask = BinaryValue(location, TokenKind.Ampersand, address,
                    Integer(address.Type, (uint)element.Alignment - 1), address.Type);
                var aligned = BinaryValue(location, TokenKind.EqualsEquals, mask, Integer(address.Type, 0), boolean);
                var empty = BinaryValue(location, TokenKind.EqualsEquals, count, Integer(usize, 0), boolean);
                Require(location, BinaryValue(location, TokenKind.Pipe, empty, aligned, boolean), 7);
            }
            var result = Temp(mapping.Type);
            var place = Place(result);
            Add(new WritePlace(location, place with { Type = address.Type }, address));
            Add(new WritePlace(location, place with { Type = usize, Offset = types.Target.PointerSize }, count));
            return result;
        }

        private Operand LowerSlice(BoundSlice slice)
        {
            var location = slice.Location;
            var source = CollectionPlace(slice.Source);
            var type = slice.Source.Type;
            var captured = type.Kind == PrimitiveKind.String ? default : CaptureCollection(location, type, source);
            var startOperand = slice.Start is null ? (Operand?)null : Value(slice.Start);
            var endOperand = slice.End is null ? (Operand?)null : Value(slice.End);
            if (type.Kind == PrimitiveKind.String)
                captured = CaptureCollection(location, type, source);
            var usize = types["usize"];
            var wide = types["u64"];
            var boolean = types["boolean"];
            var start = startOperand is { } first ? CheckedIndex(location, first, 6) : Integer(usize, 0);
            var end = endOperand is { } last ? CheckedIndex(location, last, 6) : captured.Count;
            Require(location, BinaryValue(location, TokenKind.LessEquals, start, end, boolean), 6);
            Require(location, BinaryValue(location, TokenKind.LessEquals, end, captured.Count, boolean), 6);

            var address = Temp(types["address"]);
            Add(new AddressOfPlace(location, address, captured.Elements));
            var baseAddress = ConvertInteger(location, address, wide);
            var stride = Integer(wide, (ulong)types.Representation(slice.Type.Element!).Size);
            var endOffset = BinaryValue(location, TokenKind.Star, ConvertInteger(location, end, wide), stride, wide);
            // End offset is a product of two u32 values, so adding a u32 base cannot overflow u64.
            var endAddress = BinaryValue(location, TokenKind.Plus, baseAddress, endOffset, wide);
            Require(location, BinaryValue(location, TokenKind.LessEquals, endAddress, Integer(wide, uint.MaxValue), boolean), 7);
            var startOffset = BinaryValue(location, TokenKind.Star, ConvertInteger(location, start, wide), stride, wide);
            var startAddress = BinaryValue(location, TokenKind.Plus, baseAddress, startOffset, wide);
            var result = Temp(slice.Type);
            var place = Place(result);
            Add(new WritePlace(location, place with { Type = types["address"] }, ConvertInteger(location, startAddress, types["address"])));
            Add(new WritePlace(location, place with { Type = usize, Offset = types.Target.PointerSize },
                BinaryValue(location, TokenKind.Minus, end, start, usize)));
            return result;
        }

        private MemoryPlace Place(BoundCollectionIndex access)
        {
            var source = CollectionPlace(access.Receiver);
            var type = access.Receiver.Type;
            var captured = type.Kind == PrimitiveKind.String ? default : CaptureCollection(access.Location, type, source);
            var index = Value(access.Index);
            if (type.Kind == PrimitiveKind.String)
                captured = CaptureCollection(access.Location, type, source);
            index = CheckedIndex(access.Location, index, 5);
            Require(access.Location, BinaryValue(access.Location, TokenKind.Less, index, captured.Count, types["boolean"]), 5);
            return ElementPlace(access.Location, captured.Elements,
                access.Receiver is BoundObjectField { Embedded: true } ? access.Type.Class!.ObjectStorage! : access.Type, index);
        }
    }
}
