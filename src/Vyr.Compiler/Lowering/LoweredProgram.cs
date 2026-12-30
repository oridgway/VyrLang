// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public sealed record LoweredProgram(
    PrimitiveTypes Types, ImmutableArray<LoweredMethod> Methods, MethodSymbol? Entry, MethodSymbol? Panic)
{
    public ImmutableArray<StaticFieldSymbol> Fields { get; init; } = [];
    public ImmutableArray<ClassSymbol> Classes { get; init; } = [];
    public int InterfaceSlotCount { get; init; }
    public ImmutableArray<MethodSymbol> NativeMethods { get; init; } = [];
}

public sealed record LoweredMethod(
    MethodSymbol Symbol, ImmutableArray<VariableSymbol> Slots, ImmutableArray<BasicBlock> Blocks)
{
    public ImmutableArray<Operand> AggregateTemporaries { get; init; } = [];
    public ImmutableArray<VariableSymbol> PersistentReservations { get; init; } = [];
}

public sealed record BasicBlock(int Id, ImmutableArray<Instruction> Instructions, Terminator Exit);

public readonly record struct Operand(PrimitiveType Type, int Temporary, ConstantValue? Immediate)
{
    internal static Operand From(ConstantValue value) => new(value.Type, -1, value);
}

public abstract record Instruction(SourceLocation Location);
public sealed record Load(SourceLocation Location, Operand Result, VariableSymbol Slot) : Instruction(Location);
public sealed record Store(SourceLocation Location, VariableSymbol Slot, Operand Value) : Instruction(Location);
public sealed record Unary(SourceLocation Location, Operand Result, TokenKind Operator, Operand Value) : Instruction(Location);
public sealed record Binary(SourceLocation Location, Operand Result, TokenKind Operator, Operand Left, Operand Right) : Instruction(Location);
public sealed record ConvertValue(SourceLocation Location, Operand Result, ConversionKind Conversion, Operand Value) : Instruction(Location);
public sealed record Call(SourceLocation Location, Operand? Result, MethodSymbol Method, ImmutableArray<Operand> Arguments) : Instruction(Location);
public sealed record ExtractField(SourceLocation Location, Operand Result, Operand Receiver, int Index) : Instruction(Location);
public sealed record Merge(SourceLocation Location, Operand Result, Operand First, int FirstBlock, Operand Second, int SecondBlock) : Instruction(Location);

public abstract record Terminator(SourceLocation Location);
public sealed record Jump(SourceLocation Location, int Target) : Terminator(Location);
public sealed record Branch(SourceLocation Location, Operand Condition, int WhenTrue, int WhenFalse) : Terminator(Location);
public sealed record Return(SourceLocation Location, Operand? Value) : Terminator(Location);
public sealed record Unreachable(SourceLocation Location) : Terminator(Location);
public sealed record Panic(SourceLocation Location, uint Reason, string? Message = null) : Terminator(Location);
public enum CheckKind { Nonzero, ShiftCount, IntegerConversion, FloatConversion, UnicodeScalar, EnumMembership }
public sealed record Guard(
    SourceLocation Location, CheckKind Check, Operand Value, PrimitiveType Target, int Valid, int Invalid) : Terminator(Location);

public sealed record IndirectCall(SourceLocation Location, Operand? Result, Operand Callee,
    ImmutableArray<Operand> Arguments) : Instruction(Location);
public sealed record FusedMultiplyAdd(SourceLocation Location, Operand Result,
    ImmutableArray<Operand> Arguments) : Instruction(Location);
public sealed record TestConversion(SourceLocation Location, Operand Result, CheckKind Check,
    Operand Value, PrimitiveType Target) : Instruction(Location);
public sealed record SwitchDispatch(SourceLocation Location, Operand Value, int Default,
    ImmutableArray<(ConstantValue Value, int Target)> Cases) : Terminator(Location);

// Either a declared slot or a captured snapshot is the base of a fixed field path.
public readonly record struct MemoryPlace(VariableSymbol? Slot, Operand? Snapshot,
    PrimitiveType Type, long Offset, int Alignment, Operand? DynamicOffset = null, Operand? IndirectAddress = null, bool Volatile = false);
public sealed record ReadPlace(SourceLocation Location, Operand Result, MemoryPlace Place) : Instruction(Location);
public sealed record WritePlace(SourceLocation Location, MemoryPlace Place, Operand Value) : Instruction(Location);
public sealed record ClearPadding(SourceLocation Location, MemoryPlace Place, long Count) : Instruction(Location);

public sealed record AddressOfPlace(SourceLocation Location, Operand Result, MemoryPlace Place) : Instruction(Location);

public sealed record MoveCharacters(SourceLocation Location, MemoryPlace Destination, MemoryPlace Source,
    Operand Count) : Instruction(Location);
public sealed record EqualCharacters(SourceLocation Location, Operand Result, MemoryPlace Left, Operand LeftCount,
    MemoryPlace Right, Operand RightCount) : Instruction(Location);

public sealed record InstallDescriptor(SourceLocation Location, MemoryPlace Place, ClassSymbol Class) : Instruction(Location);
public sealed record DispatchCall(SourceLocation Location, Operand? Result, MethodSymbol Method, Operand Receiver,
    ImmutableArray<Operand> Arguments) : Instruction(Location);

public sealed record InvokeFailable(SourceLocation Location, Operand Success, MethodSymbol? Method, Operand Outcome,
    ImmutableArray<Operand> Arguments, PrimitiveType ResultType, Operand? Callee = null, Operand? Receiver = null) : Instruction(Location);
public sealed record FailureReturn(SourceLocation Location, Operand Error) : Terminator(Location);

public sealed record CaptureImplementation(SourceLocation Location, Operand Result, MethodSymbol Method,
    Operand? DispatchReceiver) : Instruction(Location);
public sealed record DeliverSignal(SourceLocation Location, Operand Implementation, Operand? Receiver,
    ImmutableArray<Operand> Arguments) : Instruction(Location);

public sealed record NativeAtomic(SourceLocation Location, Operand? Result, string Operation, string Rmw,
    PrimitiveType OperandType, MemoryPlace? Storage, ImmutableArray<Operand> Operands, AtomicOrdering Ordering)
    : Instruction(Location);

public sealed record AssemblyOperand(string Mode, string Register, Operand? Input, Operand? Result);
public sealed record InlineAssembly(SourceLocation Location, string Template, ImmutableArray<AssemblyOperand> Operands,
    ImmutableArray<string> Clobbers) : Instruction(Location);
