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
        var nominal = value.Type.Nominal!;
        long cursor = 0;
        var types = new List<string>();
        var values = new List<string>();
        foreach (var field in nominal.Fields)
        {
            AddPadding(field.Offset - cursor);
            var item = value.Fields[field.Index];
            var (type, initializer) = item.Type.IsComposite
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

    private void Copy(string destination, string source, PrimitiveType type)
    {
        _needsCopy = true;
        Op($"call void @vyr.copy.value(ptr {destination}, ptr {source}, i32 {program.Types.Representation(type).Size})");
    }

    private void EmitAggregateHelpers()
    {
        foreach (var (constant, symbol) in _aggregateConstants)
        {
            var (type, value) = AggregateConstant(constant);
            Line($"{symbol} = private constant {type} {value}, align {Align(constant.Type)}");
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
