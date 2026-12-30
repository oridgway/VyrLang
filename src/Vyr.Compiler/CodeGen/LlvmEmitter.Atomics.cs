// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.CodeGen;

internal sealed partial class LlvmEmitter
{
    private bool _needsClrex;

    private static string Ordering(AtomicOrdering order) => order switch
    {
        AtomicOrdering.Relaxed => "monotonic",
        AtomicOrdering.Acquire => "acquire",
        AtomicOrdering.Release => "release",
        AtomicOrdering.AcqRel => "acq_rel",
        AtomicOrdering.SeqCst => "seq_cst",
        _ => throw new InvalidOperationException("Invalid atomic order."),
    };

    private void EmitAtomic(NativeAtomic atomic)
    {
        var order = Ordering(atomic.Ordering);
        if (atomic.Operation == "fence")
        {
            Op($"fence {order}");
            return;
        }
        var type = atomic.OperandType;
        bool boolean = type.Kind == PrimitiveKind.Boolean;
        bool floating = type.Kind == PrimitiveKind.Float;
        bool arithmetic = atomic.Rmw is "add" or "sub";
        bool bits = floating && !arithmetic;
        string storageType = bits ? "i32" : StorageType(type);
        string address = Address(atomic.Storage!.Value);
        int alignment = Align(type);

        string OperandBits(Operand value)
        {
            if (!boolean && !bits)
                return Value(value);
            string converted = Scratch();
            Op($"{converted} = {(boolean ? "zext" : "bitcast")} {Typed(value)} to {storageType}");
            return converted;
        }

        if (atomic.Operation == "compareExchange")
        {
            string first = OperandBits(atomic.Operands[0]), second = OperandBits(atomic.Operands[1]);
            string failure = Ordering(atomic.Ordering switch
            {
                AtomicOrdering.Release => AtomicOrdering.Relaxed,
                AtomicOrdering.AcqRel => AtomicOrdering.Acquire,
                _ => atomic.Ordering,
            });
            string pair = Scratch();
            Op($"{pair} = cmpxchg volatile ptr {address}, {storageType} {first}, {storageType} {second} {order} {failure}, align {alignment}");
            // A strong LLVM cmpxchg handles interference. Clear any local
            // reservation left on the mismatch edge by ARM instruction selection.
            _needsClrex = true;
            Op("call void @llvm.arm.clrex()");
            Op($"{Value(atomic.Result!.Value)} = extractvalue {{ {storageType}, i1 }} {pair}, 1");
            return;
        }

        if (atomic.Operation == "store")
        {
            string value = OperandBits(atomic.Operands[0]);
            Op($"store atomic volatile {storageType} {value}, ptr {address} {order}, align {alignment}");
            return;
        }

        string result = atomic.Result is { } returned && !boolean && !bits ? Value(returned) : Scratch();
        if (atomic.Operation == "load")
            Op($"{result} = load atomic volatile {storageType}, ptr {address} {order}, align {alignment}");
        else
        {
            string operation = atomic.Operation == "exchange" ? "xchg" : floating ? $"f{atomic.Rmw}" : atomic.Rmw;
            string value = OperandBits(atomic.Operands[0]);
            Op($"{result} = atomicrmw volatile {operation} ptr {address}, {storageType} {value} {order}, align {alignment}");
        }
        if (atomic.Result is { } target && (boolean || bits))
            Op($"{Value(target)} = {(boolean ? "trunc" : "bitcast")} {storageType} {result} to {Type(target.Type)}");
    }
}
