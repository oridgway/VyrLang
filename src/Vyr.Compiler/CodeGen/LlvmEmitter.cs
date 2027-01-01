// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Numerics;
using System.Text;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.CodeGen;

public static class LlvmEmission
{
    public static string Emit(LoweredProgram program, bool lto = false) => new LlvmEmitter(program, lto).Emit();
}

internal sealed partial class LlvmEmitter(LoweredProgram program, bool lto)
{
    private readonly StringBuilder _ir = new();
    private readonly List<byte[]> _messages = [];
    private readonly Dictionary<VariableSymbol, int> _slots = [];
    private readonly ConstantEvaluator _integers = new(program.Types);
    private int _scratch;
    private bool _failableMethod;
    private PrimitiveType _returnType = null!;
    private bool _needsCopy;
    private bool _needsClear;
    private readonly Dictionary<ConstantValue, string> _aggregateConstants = [];
    private bool _implicitPanic;
    private bool _explicitPanic;
    private readonly HashSet<int> _fmaWidths = [];
    private readonly HashSet<string> _externalAddresses = new(StringComparer.Ordinal);

    internal string Emit()
    {
        var target = program.Types.Target;
        Line($"target datalayout = \"{target.DataLayout}\"");
        Line($"target triple = \"{target.Triple}\"");
        Line("%vyr.panicinfo = type { i32, i32, i32, i32 }");
        Line();
        EmitNativeDeclarations();
        foreach (var owner in program.Classes.Where(owner => owner.HasHeader && !owner.IsAbstract && !owner.IsInterface))
        {
            int count = program.InterfaceSlotCount;
            bool hasInterfaces = owner.InterfaceDispatch.Count != 0;
            if (hasInterfaces)
            {
                var entries = Enumerable.Range(0, count).Select(index =>
                    owner.InterfaceDispatch.TryGetValue(index, out var method) ? DispatchAddress(method) : "i32 0");
                Line($"@{owner.InterfaceTableName} = private constant [{count} x i32] [{string.Join(", ", entries)}], section \".vyr.interface_tables\", align 4");
            }
            var anchor = hasInterfaces ? $"i32 ptrtoint (ptr @{owner.InterfaceTableName} to i32)" : "i32 0";
            var slots = owner.Dispatch.AsEnumerable().Reverse().Select(DispatchAddress).Append(anchor);
            Line($"@{owner.DescriptorName} = private constant [{owner.Dispatch.Count + 1} x i32] [{string.Join(", ", slots)}], section \".vyr.descriptors\", align 4");
        }
        foreach (var field in program.Fields)
        {
            if (field.IsSignalStorage)
            {
                Line($"{GlobalName(field.LinkName)} = private global {StorageType(field.Type)} zeroinitializer, align {Align(field)}");
                continue;
            }
            if (field.Uninitialized)
            {
                string section = QuoteName(field.Section ?? ".vyr.noinit");
                Line($"{GlobalName(field.LinkName)} = {Visibility(field.NativeName)}global {StorageType(field.Type)} zeroinitializer, section {section}, align {Align(field)}");
                continue;
            }
            var initializer = field.Initializer ?? throw new InvalidOperationException("Expected a static initializer.");
            const string storage = "global";
            var (type, value) = field.Type.IsAggregate ? AggregateConstant(initializer) : (StorageType(field.Type), Literal(initializer));
            string placement = field.Section is { } name ? $", section {QuoteName(name)}" : "";
            Line($"{GlobalName(field.LinkName)} = {Visibility(field.NativeName)}{storage} {type} {value}{placement}, align {Align(field)}");
        }
        foreach (var reservation in program.Methods.SelectMany(method => method.PersistentReservations))
            Line($"{Slot(reservation)} = {(reservation.NativeName is null ? "private " : "")}global {StorageType(reservation.Type)} zeroinitializer, section {QuoteName(reservation.Section ?? ".vyr.noinit")}, align {Align(reservation)}");
        foreach (var method in program.Methods)
            EmitMethod(method);
        if (_needsClrex)
            Line("declare void @llvm.arm.clrex()");
        EmitBoundaries();
        EmitMessages();
        EmitRetention();
        EmitAggregateHelpers();
        EmitCollectionHelpers();
        foreach (string symbol in _externalAddresses.Order(StringComparer.Ordinal))
            if (!_definedNativeSymbols.Contains(symbol))
                Line($"{QuotedGlobal(symbol)} = external global i8");
        foreach (var width in _fmaWidths.Order())
        {
            string type = width == 32 ? "float" : "double";
            Line($"declare {type} @llvm.fma.f{width}({type}, {type}, {type})");
        }
        return _ir.ToString();
    }

    private static string DispatchAddress(MethodSymbol method) =>
        $"i32 ptrtoint (ptr {GlobalName(method.LinkName)} to i32)";

    private void EmitMethod(LoweredMethod method)
    {
        var symbol = method.Symbol;
        _returnType = symbol.Result;
        _failableMethod = symbol.FailureType is not null;
        var abiParameters = symbol.AbiParameters.ToArray();
        var parameters = abiParameters.Select((parameter, index) => $"{Type(parameter.Type)} {Extension(parameter.Type)}%p{index}");
        var arguments = string.Join(", ", symbol.Result.IsAggregate || _failableMethod ? parameters.Prepend("ptr %out") : parameters);
        string never = symbol.Result.Kind == PrimitiveKind.Never ? " noreturn" : "";
        string inline = symbol.Inline ? " alwaysinline" : symbol.NoInline ? " noinline" : "";
        string section = symbol.Section is { } name ? $" section {QuoteName(name)}" : "";
        string machine = lto
            ? """ "target-cpu"="cortex-m7" "target-features"="+fp-armv8d16,+fp64,+hwdiv,+thumb-mode" """
            : "";
        Line($"define {Visibility(symbol.NativeName)}{(_failableMethod ? "i1" : NativeResultType(symbol.Result))} {GlobalName(symbol.LinkName)}({arguments}) nounwind{never}{inline} null_pointer_is_valid{machine}{section} {{");
        var completions = method.Blocks.SelectMany(block => block.Instructions).OfType<InvokeFailable>()
            .ToDictionary(call => call.Outcome, call => call.ResultType);
        _slots.Clear();
        _scratch = 0;
        for (int index = 0; index < method.Slots.Length; index++)
            _slots.Add(method.Slots[index], index);
        foreach (var block in method.Blocks)
        {
            Line($"b{block.Id}:");
            if (block.Id == 0)
            {
                foreach (var temporary in method.AggregateTemporaries)
                {
                    if (completions.TryGetValue(temporary, out var success))
                    {
                        var size = program.Types.Representation(temporary.Type).Size;
                        var alignment = Align(temporary.Type);
                        if (success.Kind != PrimitiveKind.Void)
                        {
                            size = Math.Max(size, program.Types.Representation(success).Size);
                            alignment = Math.Max(alignment, Align(success));
                        }
                        Op($"{Value(temporary)} = alloca [{size} x i8], align {alignment}");
                    }
                    else
                        Op($"{Value(temporary)} = alloca {StorageType(temporary.Type)}, align {Align(temporary.Type)}");
                }
                foreach (var slot in method.Slots)
                    Op($"{Slot(slot)} = alloca {StorageType(slot.Type)}, align {Align(slot)}");
                for (int index = 0; index < abiParameters.Length; index++)
                    WriteSlot(abiParameters[index], $"%p{index}");
            }
            foreach (var instruction in block.Instructions)
                EmitInstruction(instruction);
            EmitTerminator(block.Exit);
        }
        Line("}");
        Line();
    }

    private void EmitInstruction(Instruction instruction)
    {
        switch (instruction)
        {
            case Load load:
                ReadStorage(load.Result, Slot(load.Slot), Align(load.Slot.Type));
                break;
            case Store store:
                WriteSlot(store.Slot, Value(store.Value));
                break;
            case MoveCharacters move:
                _needsCharacterMove = true;
                var destination = Address(move.Destination);
                var source = Address(move.Source);
                Op($"call void @vyr.move.characters(ptr {destination}, ptr {source}, {Typed(move.Count)})");
                break;
            case EqualCharacters equal:
                _needsCharacterCompare = true;
                var leftCharacters = Address(equal.Left);
                var rightCharacters = Address(equal.Right);
                Op($"{Value(equal.Result)} = call i1 @vyr.equal.characters(ptr {leftCharacters}, {Typed(equal.LeftCount)}, ptr {rightCharacters}, {Typed(equal.RightCount)})");
                break;
            case AddressOfPlace address:
                string location = Address(address.Place);
                Op($"{Value(address.Result)} = ptrtoint ptr {location} to {Type(address.Result.Type)}");
                break;
            case ReadPlace read:
                ReadStorage(read.Result, Address(read.Place), read.Place.Alignment, read.Place.Volatile);
                break;
            case WritePlace write:
                WriteStorage(write.Value.Type, Value(write.Value), Address(write.Place), write.Place.Alignment, write.Place.Volatile);
                break;
            case ClearPadding clear:
                var padding = Address(clear.Place);
                _needsClear = true;
                Op($"call void @vyr.clear.padding(ptr {padding}, i32 {clear.Count})");
                break;
            case Unary unary:
                string unaryType = Type(unary.Value.Type);
                string value = Value(unary.Value);
                string expression = unary.Operator switch
                {
                    TokenKind.Plus => $"select i1 true, {unaryType} {value}, {unaryType} {value}",
                    TokenKind.Minus when unary.Value.Type.Kind == PrimitiveKind.Float => $"fneg {unaryType} {value}",
                    TokenKind.Minus => $"sub {unaryType} 0, {value}",
                    TokenKind.Bang or TokenKind.Tilde => $"xor {unaryType} {value}, -1",
                    _ => throw new InvalidOperationException("Unexpected lowered unary operator."),
                };
                Op($"{Value(unary.Result)} = {expression}");
                break;
            case Binary binary:
                EmitBinary(binary);
                break;
            case ConvertValue conversion:
                EmitConversion(conversion);
                break;
            case InstallDescriptor install:
                var header = Address(install.Place);
                Op($"store i32 ptrtoint (ptr getelementptr (i32, ptr @{install.Class.DescriptorName}, i32 {install.Class.Dispatch.Count}) to i32), ptr {header}, align 4");
                break;
            case InlineAssembly assembly:
                EmitInlineAssembly(assembly);
                break;
            case NativeAtomic atomic:
                EmitAtomic(atomic);
                break;
            case CaptureImplementation capture:
                string implementation = capture.DispatchReceiver is { } dispatchReceiver
                    ? DispatchPointer(capture.Method, dispatchReceiver) : $"{GlobalName(capture.Method.LinkName)}";
                Op($"{Value(capture.Result)} = ptrtoint ptr {implementation} to {Type(capture.Result.Type)}");
                break;
            case DeliverSignal delivery:
                string callback = Scratch();
                Op($"{callback} = inttoptr {Typed(delivery.Implementation)} to ptr");
                var deliveryArguments = delivery.Receiver is { } subscriber
                    ? delivery.Arguments.Prepend(subscriber) : delivery.Arguments;
                Op($"call void {callback}({string.Join(", ", deliveryArguments.Select(CallArgument))})");
                break;
            case DispatchCall dispatch:
                EmitCall(dispatch.Method.Result, dispatch.Result, DispatchPointer(dispatch.Method, dispatch.Receiver),
                    dispatch.Arguments.Prepend(dispatch.Receiver));
                break;
            case InvokeFailable call:
                var arguments = call.Arguments.AsEnumerable();
                string callee;
                if (call.Receiver is { } receiver)
                {
                    callee = DispatchPointer(call.Method!, receiver);
                    arguments = arguments.Prepend(receiver);
                }
                else
                    callee = call.Callee is { } indirectCallee ? Value(indirectCallee) : $"{GlobalName(call.Method!.LinkName)}";
                var completionArguments = string.Join(", ", arguments.Select(CallArgument).Prepend($"ptr {Value(call.Outcome)}"));
                Op($"{Value(call.Success)} = call i1 {callee}({completionArguments})");
                break;
            case Call call:
                EmitCall(call.Method.Result, call.Result, $"{GlobalName(call.Method.LinkName)}", call.Arguments);
                break;
            case IndirectCall indirect:
                EmitCall(indirect.Callee.Type.Signature!.Result, indirect.Result, Value(indirect.Callee), indirect.Arguments);
                break;
            case FusedMultiplyAdd fused:
                int width = program.Types.Bits(fused.Result.Type);
                _fmaWidths.Add(width);
                var fmaArguments = fused.Arguments.Select(argument => $"{Type(argument.Type)} {FlushFloat(argument.Type, Value(argument))}");
                FinishFloat(fused.Result, $"call {Type(fused.Result.Type)} @llvm.fma.f{width}({string.Join(", ", fmaArguments)})");
                break;
            case TestConversion test:
                var valid = EmitCheck(test.Check, test.Value, test.Target);
                Op($"{Value(test.Result)} = or i1 {valid}, false");
                break;
            case ExtractField field:
                Op($"{Value(field.Result)} = extractvalue {Typed(field.Receiver)}, {field.Index}");
                break;
            case Merge merge:
                Op($"{Value(merge.Result)} = phi {Type(merge.Result.Type)} [ {Value(merge.First)}, %b{merge.FirstBlock} ], [ {Value(merge.Second)}, %b{merge.SecondBlock} ]");
                break;
        }
    }

    private void WriteSlot(VariableSymbol slot, string value) =>
        WriteStorage(slot.Type, value, Slot(slot), Align(slot.Type));

    private void ReadStorage(Operand result, string address, int align, bool volatility = false)
    {
        if (result.Type.IsAggregate)
        {
            Copy(Value(result), address, result.Type);
            return;
        }
        bool boolean = result.Type.Kind == PrimitiveKind.Boolean;
        string target = boolean ? Scratch() : Value(result);
        Op($"{target} = load {(volatility ? "volatile " : "")}{StorageType(result.Type)}, ptr {address}, align {(volatility ? program.Types.Representation(result.Type).Size : align)}");
        if (boolean)
            Op($"{Value(result)} = trunc i8 {target} to i1");
    }

    private void WriteStorage(PrimitiveType type, string value, string address, int align, bool volatility = false)
    {
        if (type.IsAggregate)
        {
            Copy(address, value, type);
            return;
        }
        if (type.Kind == PrimitiveKind.Boolean)
        {
            string widened = Scratch();
            Op($"{widened} = zext i1 {value} to i8");
            value = widened;
        }
        Op($"store {(volatility ? "volatile " : "")}{StorageType(type)} {value}, ptr {address}, align {(volatility ? program.Types.Representation(type).Size : align)}");
    }

    private string Address(MemoryPlace place)
    {
        string pointer;
        if (place.IndirectAddress is { } indirect)
        {
            pointer = Scratch();
            Op($"{pointer} = inttoptr {Typed(indirect)} to ptr");
        }
        else
            pointer = place.Slot is { } slot ? Slot(slot) : Value(place.Snapshot!.Value);
        if (place.DynamicOffset is { } offset)
        {
            string indexed = Scratch();
            Op($"{indexed} = getelementptr i8, ptr {pointer}, {Typed(offset)}");
            pointer = indexed;
        }
        if (place.Offset == 0)
            return pointer;
        string displaced = Scratch();
        Op($"{displaced} = getelementptr i8, ptr {pointer}, i32 {place.Offset}");
        return displaced;
    }

    private string DispatchPointer(MethodSymbol method, Operand receiverValue)
    {
        string receiver = Scratch(), descriptorBits = Scratch(), descriptor = Scratch();
        string slot = Scratch(), methodAddress = Scratch(), methodPointer = Scratch();
        Op($"{receiver} = inttoptr {Typed(receiverValue)} to ptr");
        Op($"{descriptorBits} = load i32, ptr {receiver}, align 4");
        Op($"{descriptor} = inttoptr i32 {descriptorBits} to ptr");
        if (method.InterfaceSlot >= 0)
        {
            string tableBits = Scratch(), table = Scratch();
            Op($"{tableBits} = load i32, ptr {descriptor}, align 4");
            Op($"{table} = inttoptr i32 {tableBits} to ptr");
            Op($"{slot} = getelementptr i32, ptr {table}, i32 {method.InterfaceSlot}");
        }
        else
            Op($"{slot} = getelementptr i32, ptr {descriptor}, i32 {-method.DispatchSlot - 1}");
        Op($"{methodAddress} = load i32, ptr {slot}, align 4");
        Op($"{methodPointer} = inttoptr i32 {methodAddress} to ptr");
        return methodPointer;
    }

    private void EmitCall(PrimitiveType type, Operand? result, string callee, IEnumerable<Operand> arguments)
    {
        var typed = arguments.Select(CallArgument);
        string assignment = "";
        if (result is { } target)
        {
            if (type.IsAggregate)
                typed = typed.Prepend($"ptr {Value(target)}");
            else
                assignment = $"{Value(target)} = ";
        }
        var never = type.Kind == PrimitiveKind.Never ? " noreturn" : "";
        Op($"{assignment}call {NativeResultType(type)} {callee}({string.Join(", ", typed)}){never}");
    }

    private string ResultType(PrimitiveType type) => type.IsAggregate ? "void" : Type(type);

    private void EmitBinary(Binary binary)
    {
        var type = binary.Left.Type;
        string llvm = Type(type);
        string left = FlushFloat(type, Value(binary.Left)), right = FlushFloat(type, Value(binary.Right));
        if (type.IsSigned && binary.Operator is TokenKind.Slash or TokenKind.Percent)
        {
            // Signed minimum / -1 is defined by Vyr. On that one input pair a
            // divisor of 1 gives both specified results without an invalid LLVM op.
            string isMinimum = Scratch(), isMinusOne = Scratch(), overflow = Scratch(), safe = Scratch();
            Op($"{isMinimum} = icmp eq {llvm} {left}, {Number(_integers.Minimum(type))}");
            Op($"{isMinusOne} = icmp eq {llvm} {right}, -1");
            Op($"{overflow} = and i1 {isMinimum}, {isMinusOne}");
            Op($"{safe} = select i1 {overflow}, {llvm} 1, {llvm} {right}");
            right = safe;
        }

        string instruction = type.Kind == PrimitiveKind.Float
            ? binary.Operator switch
            {
                TokenKind.Plus => "fadd", TokenKind.Minus => "fsub", TokenKind.Star => "fmul", TokenKind.Slash => "fdiv",
                TokenKind.EqualsEquals => "fcmp oeq", TokenKind.BangEquals => "fcmp une",
                TokenKind.Less => "fcmp olt", TokenKind.LessEquals => "fcmp ole",
                TokenKind.Greater => "fcmp ogt", TokenKind.GreaterEquals => "fcmp oge",
                _ => throw new InvalidOperationException("Unexpected lowered float operator."),
            }
            : binary.Operator switch
            {
                TokenKind.Plus => "add", TokenKind.Minus => "sub", TokenKind.Star => "mul",
                TokenKind.Slash => type.IsSigned ? "sdiv" : "udiv",
                TokenKind.Percent => type.IsSigned ? "srem" : "urem",
                TokenKind.ShiftLeft => "shl", TokenKind.ShiftRight => type.IsSigned ? "ashr" : "lshr",
                TokenKind.Ampersand => "and", TokenKind.Pipe => "or", TokenKind.Caret => "xor",
                TokenKind.EqualsEquals => "icmp eq", TokenKind.BangEquals => "icmp ne",
                TokenKind.Less => type.IsSigned ? "icmp slt" : "icmp ult",
                TokenKind.LessEquals => type.IsSigned ? "icmp sle" : "icmp ule",
                TokenKind.Greater => type.IsSigned ? "icmp sgt" : "icmp ugt",
                TokenKind.GreaterEquals => type.IsSigned ? "icmp sge" : "icmp uge",
                _ => throw new InvalidOperationException("Unexpected lowered integer operator."),
            };
        if (type.Kind == PrimitiveKind.Float && binary.Result.Type.Kind == PrimitiveKind.Float)
        {
            if (program.Types.FloatingPoint.Contract)
                instruction += " contract";
            if (program.Types.FloatingPoint.Reassociate)
                instruction += " reassoc";
        }
        FinishFloat(binary.Result, $"{instruction} {llvm} {left}, {right}");
    }

    private string FlushFloat(PrimitiveType type, string value)
    {
        if (!program.Types.FloatingPoint.FlushToZero || type.Kind != PrimitiveKind.Float)
            return value;
        int width = program.Types.Bits(type);
        ulong sign = 1UL << (width - 1);
        ulong normal = width == 32 ? 0x00800000UL : 0x0010000000000000UL;
        string integer = $"i{width}";
        string bits = Scratch(), magnitude = Scratch(), tiny = Scratch(), zero = Scratch(), selected = Scratch(), result = Scratch();
        Op($"{bits} = bitcast {Type(type)} {value} to {integer}");
        Op($"{magnitude} = and {integer} {bits}, {sign - 1}");
        Op($"{tiny} = icmp ult {integer} {magnitude}, {normal}");
        Op($"{zero} = and {integer} {bits}, {sign}");
        Op($"{selected} = select i1 {tiny}, {integer} {zero}, {integer} {bits}");
        Op($"{result} = bitcast {integer} {selected} to {Type(type)}");
        return result;
    }

    private void FinishFloat(Operand target, string operation)
    {
        if (program.Types.FloatingPoint.FlushToZero && target.Type.Kind == PrimitiveKind.Float)
        {
            string rounded = Scratch();
            Op($"{rounded} = {operation}");
            string flushed = FlushFloat(target.Type, rounded);
            Op($"{Value(target)} = select i1 true, {Type(target.Type)} {flushed}, {Type(target.Type)} {flushed}");
        }
        else
            Op($"{Value(target)} = {operation}");
    }

    private void EmitConversion(ConvertValue conversion)
    {
        var from = conversion.Value.Type;
        var to = conversion.Result.Type;
        string input = Type(from), output = Type(to), value = Value(conversion.Value);
        if (input == output)
        {
            Op($"{Value(conversion.Result)} = select i1 true, {input} {value}, {input} {value}");
            return;
        }
        string op = conversion.Conversion switch
        {
            ConversionKind.Integer or ConversionKind.Truncate or ConversionKind.ToChar or ConversionKind.EnumFromInteger =>
                program.Types.Bits(from) > program.Types.Bits(to) ? "trunc" : from.IsSigned ? "sext" : "zext",
            ConversionKind.IntToFloat => from.IsSigned ? "sitofp" : "uitofp",
            ConversionKind.FloatToInt => to.IsSigned ? "fptosi" : "fptoui",
            ConversionKind.Float => program.Types.Bits(from) > program.Types.Bits(to) ? "fptrunc" : "fpext",
            ConversionKind.Reinterpret => "bitcast",
            _ => throw new InvalidOperationException("Unexpected lowered conversion."),
        };
        if (conversion.Conversion is ConversionKind.Float or ConversionKind.FloatToInt or ConversionKind.IntToFloat)
            FinishFloat(conversion.Result, $"{op} {input} {FlushFloat(from, value)} to {output}");
        else
            Op($"{Value(conversion.Result)} = {op} {input} {value} to {output}");
    }

    private void EmitTerminator(Terminator terminator)
    {
        switch (terminator)
        {
            case Jump jump:
                Op($"br label %b{jump.Target}");
                break;
            case Branch branch:
                Op($"br {Typed(branch.Condition)}, label %b{branch.WhenTrue}, label %b{branch.WhenFalse}");
                break;
            case Guard guard:
                string valid = EmitCheck(guard.Check, guard.Value, guard.Target);
                Op($"br i1 {valid}, label %b{guard.Valid}, label %b{guard.Invalid}");
                break;
            case SwitchDispatch selection:
                Op($"switch {Typed(selection.Value)}, label %b{selection.Default} [");
                foreach (var item in selection.Cases)
                    Op($"  {Type(item.Value.Type)} {Literal(item.Value)}, label %b{item.Target}");
                Op("]");
                break;
            case FailureReturn failure:
                Copy("%out", Value(failure.Error), failure.Error.Type);
                Op("ret i1 false");
                break;
            case Return ret when _failableMethod:
                if (ret.Value is { } success)
                    WriteStorage(success.Type, Value(success), "%out", Align(success.Type));
                Op("ret i1 true");
                break;
            case Return ret:
                if (ret.Value is { } aggregate && _returnType.IsAggregate)
                {
                    Copy("%out", Value(aggregate), _returnType);
                    Op("ret void");
                }
                else
                    Op(ret.Value is { } value ? $"ret {Typed(value)}" : "ret void");
                break;
            case Unreachable:
                Op("unreachable");
                break;
            case Panic panic:
                if (panic.Message is { } message)
                {
                    _explicitPanic = true;
                    var bytes = Encoding.UTF8.GetBytes(message);
                    int index = _messages.Count;
                    _messages.Add(bytes);
                    Op($"call void @__vyr_raise(i32 ptrtoint (ptr @.vyr.message.{index} to i32), i32 {bytes.Length})");
                }
                else
                {
                    _implicitPanic = true;
                    Op($"call void @__vyr_panic(i32 {panic.Reason}, i32 0)");
                }
                Op("unreachable");
                break;
        }
    }

    private string EmitCheck(CheckKind check, Operand value, PrimitiveType target)
    {
        string typed = Typed(value);
        var source = value.Type;

        string Test(string comparison)
        {
            string temporary = Scratch();
            Op($"{temporary} = {comparison}");
            return temporary;
        }

        string And(string left, string right) => left == "true" ? right : right == "true" ? left : Test($"and i1 {left}, {right}");

        switch (check)
        {
            case CheckKind.Nonzero:
                return Test($"icmp ne {typed}, 0");
            case CheckKind.ShiftCount:
                return Test($"icmp ult {typed}, {program.Types.Bits(target)}");
            case CheckKind.IntegerConversion:
                var minimum = _integers.Minimum(target);
                var maximum = _integers.Maximum(target);
                string signed = source.IsSigned ? "s" : "u";
                string lower = minimum > _integers.Minimum(source) ? Test($"icmp {signed}ge {typed}, {Number(minimum)}") : "true";
                string upper = maximum < _integers.Maximum(source) ? Test($"icmp {signed}le {typed}, {Number(maximum)}") : "true";
                return And(lower, upper);
            case CheckKind.UnicodeScalar:
                // Unsigned range checking rejects negative signed values too.
                int width = program.Types.Bits(source);
                if (width < 16)
                    return source.IsSigned ? Test($"icmp sge {typed}, 0") : "true";
                string above = width > 16 ? Test($"icmp ule {typed}, 1114111") : "true";
                string belowSurrogates = Test($"icmp ult {typed}, 55296");
                string aboveSurrogates = Test($"icmp ugt {typed}, 57343");
                string nonnegative = source.IsSigned ? Test($"icmp sge {typed}, 0") : "true";
                return And(And(above, nonnegative), Test($"or i1 {belowSurrogates}, {aboveSurrogates}"));
            case CheckKind.FloatConversion:
                typed = $"{Type(source)} {FlushFloat(source, Value(value))}";
                double min = (double)_integers.Minimum(target);
                double exclusiveLower = min - 1;
                double exclusiveUpper = Math.ScaleB(1, program.Types.Bits(target) - (target.IsSigned ? 1 : 0));
                if (program.Types.Bits(source) == 32)
                    exclusiveLower = (float)exclusiveLower;
                // If min-1 rounded to min, there is no source value between the
                // mathematical cutoff and min. Test inclusion of min instead.
                string predicate = exclusiveLower == min ? "oge" : "ogt";
                var lo = Test($"fcmp {predicate} {typed}, {FloatConstant(source, exclusiveLower)}");
                var hi = Test($"fcmp olt {typed}, {FloatConstant(source, exclusiveUpper)}");
                return And(lo, hi);
            case CheckKind.EnumMembership:
                // Compare at the source width before converting. Members that
                // cannot be represented in that source domain cannot match.
                string membership = "false";
                foreach (var member in target.Nominal!.EnumValues)
                {
                    var mathematical = _integers.MathematicalInteger(member);
                    if (!_integers.Fits(source, mathematical))
                        continue;
                    string equal = Test($"icmp eq {typed}, {Number(mathematical)}");
                    membership = membership == "false" ? equal : Test($"or i1 {membership}, {equal}");
                }
                return membership;
            default:
                throw new InvalidOperationException("Unexpected check.");
        }
    }

    private string FloatConstant(PrimitiveType type, double value) =>
        Literal(new(type, program.Types.Bits(type) == 32
            ? BitConverter.SingleToUInt32Bits((float)value) : BitConverter.DoubleToUInt64Bits(value)));

    private string Literal(ConstantValue value)
    {
        if (value.Type.IsAggregate)
            return AggregateAddress(value);
        if (value.Address is { } relocation)
        {
            string symbol = relocation.EffectiveSymbol;
            if (relocation.External)
                _externalAddresses.Add(symbol);
            return $"ptrtoint (ptr getelementptr (i8, ptr {QuotedGlobal(symbol)}, i32 {relocation.Offset}) to i32)";
        }
        if (value.Reference is { } reference)
            return $"{GlobalName(reference.LinkName)}";
        string bits = value.Bits.ToString(CultureInfo.InvariantCulture);
        return value.Type.Kind == PrimitiveKind.Float
            ? $"bitcast (i{program.Types.Bits(value.Type)} {bits} to {Type(value.Type)})" : bits;
    }

    private string Type(PrimitiveType type) => type.Kind switch
    {
        PrimitiveKind.Void or PrimitiveKind.Never => "void",
        PrimitiveKind.Float => program.Types.Bits(type) == 32 ? "float" : "double",
        PrimitiveKind.Callable or PrimitiveKind.Composite or PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice => "ptr",
        PrimitiveKind.PanicInfo => "%vyr.panicinfo",
        _ => $"i{program.Types.Bits(type)}",
    };

    private string StorageType(PrimitiveType type) => type.Kind switch
    {
        PrimitiveKind.Boolean => "i8",
        PrimitiveKind.Composite or PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice or PrimitiveKind.ObjectStorage or PrimitiveKind.RawStorage => $"[{program.Types.Representation(type).Size} x i8]",
        _ => Type(type),
    };
    private int Align(VariableSymbol slot) => Math.Max(slot.PlacementAlignment, Align(slot.Type));
    private static string QuoteName(string name) => "\"" + name.Replace("\\", "\\5C", StringComparison.Ordinal)
        .Replace("\"", "\\22", StringComparison.Ordinal) + "\"";
    private int Align(PrimitiveType type) => program.Types.Representation(type).Alignment;
    private string Value(Operand value) => value.Immediate is { } literal ? Literal(literal) : $"%t{value.Temporary}";
    private string Typed(Operand value) => $"{Type(value.Type)} {Value(value)}";
    private string Slot(VariableSymbol value) => value is StaticFieldSymbol field ? $"{GlobalName(field.LinkName)}" : value.PersistentName is { } name ? $"{GlobalName(name)}" : $"%s{_slots[value]}";
    private string Scratch() => $"%x{_scratch++}";
    private static string Number(BigInteger value) => value.ToString(CultureInfo.InvariantCulture);
    private void Op(string text) => Line($"  {text}");
    private void Line(string text = "") => _ir.Append(text).Append('\n');
}
