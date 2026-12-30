// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.CodeGen;

internal sealed partial class LlvmEmitter
{
    private string AggregateAddress(ConstantValue value)
    {
        if (!_aggregateConstants.TryGetValue(value, out var symbol))
        {
            symbol = $"@.vyr.aggregate.{_aggregateConstants.Count}";
            _aggregateConstants.Add(value, symbol);
        }
        return symbol;
    }

    private (string Type, string Value) AggregateConstant(ConstantValue value)
    {
        if (value.Type.Kind == PrimitiveKind.Slice)
        {
            var relocation = value.Slice!;
            string address;
            if (relocation.MappedAddress is { } mapped)
                address = Literal(mapped);
            else
            {
                string storage = relocation.Storage is { } field ? $"{GlobalName(field.LinkName)}" : AggregateAddress(relocation.Text!.Value);
                address = $"ptrtoint (ptr getelementptr (i8, ptr {storage}, i32 {relocation.Offset}) to i32)";
            }
            return ("<{ i32, i32 }>", $"<{{ i32 {address}, i32 {value.Bits} }}>");
        }
        if (value.Type.Kind is PrimitiveKind.Array or PrimitiveKind.String)
            return CollectionConstant(value);
        if (value.Type.PresentType is not null && value.Fields.IsDefault)
            return (StorageType(value.Type), "zeroinitializer");
        var nominal = value.Type.Nominal!;
        long cursor = 0;
        var types = new List<string>();
        var values = new List<string>();
        foreach (var field in nominal.Fields)
        {
            AddPadding(field.Offset - cursor);
            var item = value.Fields[field.Index];
            var (type, initializer) = item.Type.IsAggregate
                ? AggregateConstant(item) : (StorageType(item.Type), Literal(item));
            types.Add(type);
            values.Add($"{type} {initializer}");
            cursor = field.Offset + program.Types.Representation(field.Type).Size;
        }
        AddPadding(program.Types.Representation(value.Type).Size - cursor);
        return ($"<{{ {string.Join(", ", types)} }}>", $"<{{ {string.Join(", ", values)} }}>");

        void AddPadding(long size)
        {
            if (size == 0)
                return;
            string type = $"[{size} x i8]";
            types.Add(type);
            values.Add($"{type} zeroinitializer");
        }
    }

    private (string Type, string Value) CollectionConstant(ConstantValue value)
    {
        var types = new List<string>();
        var values = new List<string>();
        if (value.Type.Kind == PrimitiveKind.String)
        {
            types.Add("i32");
            values.Add($"i32 {value.Bits}");
        }
        foreach (var item in value.Fields)
        {
            var (type, initializer) = item.Type.IsAggregate
                ? AggregateConstant(item) : (StorageType(item.Type), Literal(item));
            types.Add(type);
            values.Add($"{type} {initializer}");
        }
        if (value.Type.Kind == PrimitiveKind.String && value.Bits < value.Type.Extent)
        {
            string tail = $"[{value.Type.Extent - value.Bits} x i32]";
            types.Add(tail);
            values.Add($"{tail} zeroinitializer");
        }
        return ($"<{{ {string.Join(", ", types)} }}>", $"<{{ {string.Join(", ", values)} }}>");
    }

    private void Copy(string destination, string source, PrimitiveType type)
    {
        if (type.Kind == PrimitiveKind.Slice)
        {
            var sourceCount = Scratch();
            var destinationCount = Scratch();
            var address = Scratch();
            var count = Scratch();
            Op($"{sourceCount} = getelementptr i8, ptr {source}, i32 {program.Types.Target.PointerSize}");
            Op($"{destinationCount} = getelementptr i8, ptr {destination}, i32 {program.Types.Target.PointerSize}");
            Op($"{address} = load i32, ptr {source}, align 4");
            Op($"{count} = load i32, ptr {sourceCount}, align 4");
            Op($"store i32 {address}, ptr {destination}, align 4");
            Op($"store i32 {count}, ptr {destinationCount}, align 4");
            return;
        }
        _needsCopy = true;
        Op($"call void @vyr.copy.value(ptr {destination}, ptr {source}, i32 {program.Types.Representation(type).Size})");
    }

    private void EmitAggregateHelpers()
    {
        // Rendering a literal-backed descriptor may register its character storage.
        var pending = _aggregateConstants.Keys.ToList();
        for (int index = 0; index < pending.Count; index++)
        {
            var constant = pending[index];
            if (constant.Slice?.Text is { } text && !_aggregateConstants.ContainsKey(text))
            {
                AggregateAddress(text);
                pending.Add(text);
            }
            var (type, value) = AggregateConstant(constant);
            Line($"{_aggregateConstants[constant]} = private constant {type} {value}, align {Align(constant.Type)}");
        }

        // All callers stage distinct source/destination buffers. The byte accesses
        // preserve explicit padding, including bytes with no Vyr field value.
        // They also prevent LLVM from rewriting the helper into a hosted memcall.
        if (_needsCopy)
            Line("""
                define internal void @vyr.copy.value(ptr %destination, ptr %source, i32 %size) nounwind null_pointer_is_valid {
                start:
                  br label %test
                test:
                  %i = phi i32 [ 0, %start ], [ %next, %copy ]
                  %more = icmp ult i32 %i, %size
                  br i1 %more, label %copy, label %done
                copy:
                  %from = getelementptr i8, ptr %source, i32 %i
                  %to = getelementptr i8, ptr %destination, i32 %i
                  %byte = load volatile i8, ptr %from, align 1
                  store volatile i8 %byte, ptr %to, align 1
                  %next = add i32 %i, 1
                  br label %test
                done:
                  ret void
                }
                """);
        if (_needsClear)
            Line("""
                define internal void @vyr.clear.padding(ptr %destination, i32 %size) nounwind null_pointer_is_valid {
                start:
                  br label %test
                test:
                  %i = phi i32 [ 0, %start ], [ %next, %clear ]
                  %more = icmp ult i32 %i, %size
                  br i1 %more, label %clear, label %done
                clear:
                  %to = getelementptr i8, ptr %destination, i32 %i
                  store volatile i8 0, ptr %to, align 1
                  %next = add i32 %i, 1
                  br label %test
                done:
                  ret void
                }
                """);
    }
}
