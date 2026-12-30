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
            string storage = relocation.Storage is { } field ? $"@{field.LinkName}" : AggregateAddress(relocation.Text!.Value);
            return ("<{ i32, i32 }>",
                $"<{{ i32 ptrtoint (ptr getelementptr (i8, ptr {storage}, i32 {relocation.Offset}) to i32), i32 {value.Bits} }}>");
        }
        if (value.Type.Kind is PrimitiveKind.Array or PrimitiveKind.String)
            return CollectionConstant(value);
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
                define internal void @vyr.copy.value(ptr %destination, ptr %source, i32 %size) nounwind {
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
                define internal void @vyr.clear.padding(ptr %destination, i32 %size) nounwind {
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
