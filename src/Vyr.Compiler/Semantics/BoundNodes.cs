// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Modules;
using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

public sealed record SemanticResult(
    SyntaxTree Syntax, BoundProgram Program, ImmutableArray<SourceDiagnostic> Diagnostics)
{
    public ImmutableArray<SourceModule> Modules { get; init; } = [];
    public SemanticModel? Model { get; init; }
    public bool Success => Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
}

public sealed record BoundProgram(
    PrimitiveTypes Types, ImmutableArray<BoundMethod> Methods, ImmutableArray<ConstantSymbol> Constants,
    MethodSymbol? Entry, MethodSymbol? Panic)
{
    public ImmutableArray<StaticFieldSymbol> Fields { get; init; } = [];
    public ImmutableArray<ClassSymbol> Classes { get; init; } = [];
    public int InterfaceSlotCount { get; init; }
    public ImmutableArray<MethodSymbol> NativeMethods { get; init; } = [];
}

internal sealed record BoundAspect(MethodSymbol? Before, MethodSymbol? After);

public sealed record BoundMethod(MethodSymbol Symbol, BoundBlock Body);

public abstract record BoundExpression(SourceLocation Location, PrimitiveType Type)
{
    public ConstantValue? Constant { get; internal set; }
}

public sealed record BoundError(SourceLocation Location, PrimitiveType Type) : BoundExpression(Location, Type);
public sealed record BoundLiteral(SourceLocation Location, ConstantValue Value) : BoundExpression(Location, Value.Type);
public sealed record BoundConstant(SourceLocation Location, ConstantSymbol Symbol, PrimitiveType Type) : BoundExpression(Location, Type);
public sealed record BoundRead(SourceLocation Location, VariableSymbol Variable) : BoundExpression(Location, Variable.Type);
public sealed record BoundUnary(SourceLocation Location, PrimitiveType Type, TokenKind Operator, BoundExpression Operand) : BoundExpression(Location, Type);
public sealed record BoundBinary(SourceLocation Location, PrimitiveType Type, TokenKind Operator, BoundExpression Left, BoundExpression Right) : BoundExpression(Location, Type);
public sealed record BoundConditional(SourceLocation Location, PrimitiveType Type, BoundExpression Condition, BoundExpression WhenTrue, BoundExpression WhenFalse) : BoundExpression(Location, Type);
public sealed record BoundConversion(SourceLocation Location, PrimitiveType Type, BoundExpression Operand, ConversionKind Conversion) : BoundExpression(Location, Type);
public sealed record BoundCall(SourceLocation Location, MethodSymbol Method, ImmutableArray<BoundExpression> Arguments) : BoundExpression(Location, Method.Result);
public sealed record BoundPanic(SourceLocation Location, PrimitiveType Type, string Message) : BoundExpression(Location, Type);
public sealed record BoundPanicField(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver, int Index) : BoundExpression(Location, Type);

public enum ConversionKind { Identity, Integer, IntToFloat, FloatToInt, Float, ToChar, Reinterpret, Truncate, EnumFromInteger }

public abstract record BoundStatement(SourceLocation Location);
public sealed record BoundBlock(SourceLocation Location, ImmutableArray<BoundStatement> Statements) : BoundStatement(Location);
public sealed record BoundLocal(SourceLocation Location, VariableSymbol Variable, BoundExpression? Initializer) : BoundStatement(Location);
public sealed record BoundAssign(SourceLocation Location, VariableSymbol Variable, BoundExpression Value) : BoundStatement(Location);
public sealed record BoundReturn(SourceLocation Location, BoundExpression? Value) : BoundStatement(Location);
public sealed record BoundExpressionStatement(SourceLocation Location, BoundExpression Expression) : BoundStatement(Location);
public sealed record BoundIf(SourceLocation Location, BoundExpression Condition, BoundBlock Then, BoundStatement? Else) : BoundStatement(Location);
public sealed record BoundWhile(SourceLocation Location, BoundExpression Condition, BoundBlock Body) : BoundStatement(Location);
public sealed record BoundCompileTimeStatement(SourceLocation Location) : BoundStatement(Location);

public sealed record BoundIndirectCall(SourceLocation Location, PrimitiveType Type, BoundExpression Callee,
    ImmutableArray<BoundExpression> Arguments) : BoundExpression(Location, Type);
public sealed record BoundCanCast(SourceLocation Location, PrimitiveType Type, BoundExpression Operand,
    PrimitiveType Destination, ConversionKind Conversion) : BoundExpression(Location, Type);
public sealed record BoundFma(SourceLocation Location, PrimitiveType Type,
    ImmutableArray<BoundExpression> Arguments) : BoundExpression(Location, Type);
public sealed record BoundFor(SourceLocation Location, BoundStatement Initializer, BoundExpression Condition,
    BoundStatement Update, BoundBlock Body) : BoundStatement(Location);
public sealed record BoundLoopTransfer(SourceLocation Location, bool Continue) : BoundStatement(Location);
public sealed record BoundSwitchArm(SourceLocation Location, ImmutableArray<ConstantValue> Values, bool Default, BoundBlock Body);
public sealed record BoundSwitch(SourceLocation Location, BoundExpression Value, ImmutableArray<BoundSwitchArm> Arms,
    bool CoversDomain, int? KnownArm) : BoundStatement(Location)
{
    public bool Exhaustive => CoversDomain || Arms.Any(arm => arm.Default);
}

public sealed record BoundCompositeField(SourceLocation Location, BoundExpression Receiver,
    CompositeField Field, bool LayoutPath, bool Addressable, bool ReadonlyPath, bool VolatilePath)
    : BoundExpression(Location, Field.Type);

public sealed record BoundFieldInitializer(CompositeField Field, BoundExpression Value);

public sealed record BoundCompositeLiteral(SourceLocation Location, PrimitiveType Type,
    ImmutableArray<BoundFieldInitializer> Initializers) : BoundExpression(Location, Type);

public sealed record BoundAssignField(SourceLocation Location, BoundCompositeField Target,
    BoundExpression Value) : BoundStatement(Location);

public sealed record BoundArrayLiteral(SourceLocation Location, PrimitiveType Type,
    ImmutableArray<BoundExpression> Elements) : BoundExpression(Location, Type);
public sealed record BoundCollectionIndex(SourceLocation Location, PrimitiveType Type,
    BoundExpression Receiver, BoundExpression Index) : BoundExpression(Location, Type);
public sealed record BoundStringLength(SourceLocation Location, PrimitiveType Type,
    BoundExpression Receiver) : BoundExpression(Location, Type);
public sealed record BoundAssignElement(SourceLocation Location, BoundCollectionIndex Target,
    BoundExpression Value) : BoundStatement(Location);
public sealed record BoundFill(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver,
    BoundExpression Value) : BoundExpression(Location, Type);
public sealed record BoundIteration(SourceLocation Location, BoundExpression Receiver, VariableSymbol Index,
    VariableSymbol Element, BoundBlock Body, bool Binding) : BoundStatement(Location);
public sealed record BoundNextElement(SourceLocation Location) : BoundStatement(Location);
public sealed record BoundSlice(SourceLocation Location, PrimitiveType Type, BoundExpression Source,
    BoundExpression? Start, BoundExpression? End) : BoundExpression(Location, Type);
public sealed record BoundSliceProperty(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver,
    bool ByteSize) : BoundExpression(Location, Type);
public sealed record BoundFixedProperty(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver,
    ulong Value) : BoundExpression(Location, Type);
public sealed record BoundSliceAddress(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver)
    : BoundExpression(Location, Type);

public sealed record BoundStringCopy(SourceLocation Location, PrimitiveType Type, BoundExpression Source)
    : BoundExpression(Location, Type);
public sealed record BoundStringOperation(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver,
    BoundExpression Other, bool Append) : BoundExpression(Location, Type);

public sealed record BoundCollectionAddress(SourceLocation Location, PrimitiveType Type, BoundExpression Receiver)
    : BoundExpression(Location, Type);

public sealed record BoundReference(SourceLocation Location, PrimitiveType Type, BoundExpression Target)
    : BoundExpression(Location, Type);
public sealed record BoundMappedReference(SourceLocation Location, PrimitiveType Type, BoundExpression Address)
    : BoundExpression(Location, Type);
public sealed record BoundDereference(SourceLocation Location, PrimitiveType Type, BoundExpression Reference)
    : BoundExpression(Location, Type);
public sealed record BoundMappedSlice(SourceLocation Location, PrimitiveType Type, BoundExpression Address,
    BoundExpression Count) : BoundExpression(Location, Type);
public sealed record BoundWriteStorage(SourceLocation Location, BoundExpression Target, BoundExpression Value)
    : BoundStatement(Location);

public sealed record BoundObjectField(SourceLocation Location, BoundExpression Receiver, CompositeField Field,
    bool Embedded) : BoundExpression(Location, Field.Type)
{
    public ClassSymbol? DeclaringClass { get; init; }
}
public sealed record BoundObjectCall(SourceLocation Location, MethodSymbol Method, BoundExpression Receiver,
    ImmutableArray<BoundExpression> Arguments, bool Direct = false) : BoundExpression(Location, Method.Result);
public sealed record BoundNewObject(SourceLocation Location, ClassSymbol Class,
    ImmutableArray<BoundExpression> Arguments) : BoundExpression(Location, Class.ReferenceType!)
{
    public bool Persistent { get; init; }
    public string? Section { get; init; }
    public BoundAcquisition? Acquisition { get; init; }
}
public sealed record BoundConstructObject(SourceLocation Location, BoundObjectField Destination, ClassSymbol Class,
    ImmutableArray<BoundExpression> Arguments) : BoundStatement(Location);
public sealed record BoundInitialiseField(SourceLocation Location, BoundObjectField Destination, BoundExpression Value)
    : BoundStatement(Location);

public sealed record BoundBaseConstruction(SourceLocation Location, BoundObjectCall Call) : BoundStatement(Location);

public sealed record BoundProvider(MethodSymbol Allocate, MethodSymbol Deallocate, BoundExpression? Receiver);
public sealed record BoundFailureHandler(VariableSymbol? Error, BoundBlock Body, PrimitiveType? YieldType);
public sealed record BoundAcquisition(BoundProvider Provider, BoundFailureHandler Handler);
public sealed record BoundAcquireLocal(SourceLocation Location, VariableSymbol Variable, BoundExpression? Initializer,
    BoundAcquisition Acquisition) : BoundStatement(Location);
public sealed record BoundRelease(SourceLocation Location, BoundExpression Target, bool AddressableReservation,
    BoundProvider Provider) : BoundStatement(Location);
public sealed record BoundDefer(SourceLocation Location, BoundStatement Action) : BoundStatement(Location);
public sealed record BoundFail(SourceLocation Location, BoundExpression Error) : BoundStatement(Location);
public sealed record BoundYield(SourceLocation Location, BoundExpression Value) : BoundStatement(Location);
public sealed record BoundHandledCall(SourceLocation Location, BoundExpression Call, PrimitiveType FailureType,
    BoundFailureHandler Handler, BoundFailureHandler? Absence, PrimitiveType Type) : BoundExpression(Location, Type);
public sealed record BoundHandledPresence(SourceLocation Location, BoundExpression Source, BoundFailureHandler Handler,
    PrimitiveType Type) : BoundExpression(Location, Type);
public sealed record BoundOptionalValue(SourceLocation Location, PrimitiveType Type, BoundExpression Value)
    : BoundExpression(Location, Type);
public sealed record BoundPresenceTest(SourceLocation Location, PrimitiveType Type, BoundExpression Source, bool Negated)
    : BoundExpression(Location, Type);
public sealed record BoundErrorValue(SourceLocation Location, PrimitiveType Type, BoundExpression Id, BoundExpression Data)
    : BoundExpression(Location, Type);
public sealed record BoundRawCapacity(SourceLocation Location, PrimitiveType Type, VariableSymbol Reservation)
    : BoundExpression(Location, Type);

public sealed record BoundErrorComparison(SourceLocation Location, PrimitiveType Type, BoundExpression Left,
    BoundExpression Right, bool Negated) : BoundExpression(Location, Type);

public enum SignalOperation { Capacity, Count, Add, Remove, RemoveAll, Contains, Clear, Emit }
public sealed record BoundSubscriber(MethodSymbol Method, BoundExpression? Receiver, bool Direct);
public sealed record BoundSignal(SourceLocation Location, PrimitiveType Type, SignalSymbol Signal,
    BoundExpression? Receiver, SignalOperation Operation, ImmutableArray<BoundExpression> Arguments,
    BoundSubscriber? Subscriber) : BoundExpression(Location, Type);
public sealed record BoundInitializeSignal(SourceLocation Location, BoundObjectField Storage) : BoundStatement(Location);

public enum AtomicOrdering { Relaxed, Acquire, Release, AcqRel, SeqCst }
public sealed record BoundAtomic(SourceLocation Location, PrimitiveType Type, string Operation, string Rmw,
    PrimitiveType OperandType, BoundExpression? Storage, ImmutableArray<BoundExpression> Operands, AtomicOrdering Ordering)
    : BoundExpression(Location, Type);

public sealed record BoundAssemblyOperand(string Mode, BoundExpression Value, string Register);
public sealed record BoundInlineAssembly(SourceLocation Location, string Template,
    ImmutableArray<BoundAssemblyOperand> Operands, ImmutableArray<string> Clobbers) : BoundStatement(Location);
