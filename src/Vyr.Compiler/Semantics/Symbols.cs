// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lexing;
using System.Collections.Immutable;
using Vyr.Compiler.Source;
using Vyr.Compiler.Targets;

namespace Vyr.Compiler.Semantics;

public enum PrimitiveKind { Error, Void, Never, Signed, Unsigned, Float, Boolean, Char, Address, PanicReason, PanicInfo, Callable, Composite, Enum, Array, Slice, String, Binding, ObjectReference, ObjectStorage, RawStorage }

public sealed class PrimitiveType
{
    internal PrimitiveType(string name, PrimitiveKind kind) { Name = name; Kind = kind; }
    public string Name { get; }
    public ClassSymbol? Class { get; internal init; }
    public NominalTypeSymbol? Nominal { get; internal init; }
    public CallableSignature? Signature { get; internal init; }
    public PrimitiveKind Kind { get; }
    public bool IsInteger => Kind is PrimitiveKind.Signed or PrimitiveKind.Unsigned;
    public bool IsNumeric => IsInteger || Kind == PrimitiveKind.Float;
    public bool IsSigned => Kind == PrimitiveKind.Signed || (Kind == PrimitiveKind.Enum && Nominal?.Underlying?.IsSigned == true);
    public bool IsComposite => Kind == PrimitiveKind.Composite;
    public bool IsAggregate => Kind is PrimitiveKind.Composite or PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice or PrimitiveKind.ObjectStorage;
    internal PrimitiveType? PresentType { get; set; }
    public PrimitiveType? Element { get; internal init; }
    public uint Extent { get; internal init; }
    public bool WritableAccess { get; internal init; }
    public bool VolatileAccess { get; internal init; }
    public bool ContainsReadonly => Nominal?.ContainsReadonly == true || Kind == PrimitiveKind.Array && Element!.ContainsReadonly;
    public bool ContainsVolatile => Nominal?.ContainsVolatile == true || Kind == PrimitiveKind.Array && Element!.ContainsVolatile;
    public override string ToString() => Name;
}

public sealed record CallableSignature(PrimitiveType Result, ImmutableArray<PrimitiveType> Parameters, PrimitiveType? FailureType);

public readonly record struct TypeRepresentation(long Size, int Alignment, int ValueBits)
{
    public long StorageBits => Size * 8;
}

public sealed class PrimitiveTypes
{
    private readonly Dictionary<string, PrimitiveType> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<PrimitiveType, TypeRepresentation> _representations = [];

    public PrimitiveTypes(TargetProfile target)
    {
        Target = target;
        foreach (int size in new[] { 1, 2, 4, 8 })
        {
            Add($"i{size * 8}", PrimitiveKind.Signed, size);
            Add($"u{size * 8}", PrimitiveKind.Unsigned, size);
        }
        Add("isize", PrimitiveKind.Signed, target.PointerSize);
        Add("usize", PrimitiveKind.Unsigned, target.PointerSize);
        Add("address", PrimitiveKind.Address, target.PointerSize);
        Add("char", PrimitiveKind.Char, 4);
        Add("boolean", PrimitiveKind.Boolean, 1, valueBits: 1);
        Add("f32", PrimitiveKind.Float, 4);
        Add("f64", PrimitiveKind.Float, 8);
        Add("PanicReason", PrimitiveKind.PanicReason, 4);
        Add("PanicInfo", PrimitiveKind.PanicInfo, 16, alignment: 4);
        Add("void", PrimitiveKind.Void, 0);
        Add("never", PrimitiveKind.Never, 0);
        Error = new("<error>", PrimitiveKind.Error);
    }

    private readonly List<PrimitiveType> _callables = [];
    private readonly Dictionary<PrimitiveType, PrimitiveType> _voidables = [];

    internal PrimitiveType Voidable(PrimitiveType value, SourceLocation location)
    {
        if (_voidables.TryGetValue(value, out var existing))
            return existing;
        var representation = Representation(value);
        PrimitiveType type;
        if (value.Kind == PrimitiveKind.ObjectReference)
        {
            type = new($"voidable {value}", PrimitiveKind.ObjectReference);
            SetRepresentation(type, representation);
        }
        else
        {
            var storage = new NominalTypeSymbol($"voidable {value}", location, false, PrimitiveKind.Composite, false);
            storage.Fields =
            [
                new("present", location, this["boolean"], 0, true, false),
                new("value", location, value, 1, true, false) { Offset = representation.Alignment },
            ];
            type = storage.Type;
            SetRepresentation(type, new(representation.Size + representation.Alignment, representation.Alignment, 0));
        }
        type.PresentType = value;
        _voidables.Add(value, type);
        return type;
    }

    internal PrimitiveType Callable(PrimitiveType result, ImmutableArray<PrimitiveType> parameters, PrimitiveType? failure = null)
    {
        foreach (var candidate in _callables)
            if (candidate.Signature!.Result == result && candidate.Signature.FailureType == failure && candidate.Signature.Parameters.SequenceEqual(parameters))
                return candidate;
        var flags = (result.PresentType is not null, failure) switch
        {
            (true, null) => "[voidable]",
            (true, { } error) => $"[voidable, failable: {error}]",
            (false, { } error) => $"[failable: {error}]",
            _ => "",
        };
        var type = new PrimitiveType($"function{flags}({string.Join(", ", parameters)}): {result.PresentType ?? result}", PrimitiveKind.Callable)
        {
            Signature = new(result, parameters, failure),
        };
        _callables.Add(type);
        _representations.Add(type, new(Target.PointerSize, Target.PointerSize, Target.PointerSize * 8));
        return type;
    }

    private readonly Dictionary<(PrimitiveKind, PrimitiveType, uint, bool, bool), PrimitiveType> _collections = [];

    internal PrimitiveType Collection(PrimitiveKind kind, PrimitiveType element, uint extent, bool writable = false, bool volatility = false)
    {
        var key = (kind, element, extent, writable, volatility);
        if (_collections.TryGetValue(key, out var existing))
            return existing;
        string name = kind switch
        {
            PrimitiveKind.Array => $"Array<{element}>[{extent}]",
            PrimitiveKind.String => $"String[{extent}]",
            PrimitiveKind.RawStorage => $"Storage[{extent}]",
            _ => $"{(writable ? "writable" : "view")} {(volatility ? "volatile " : "")}Slice<{element}>",
        };
        var type = new PrimitiveType(name, kind) { Element = element, Extent = extent, WritableAccess = writable, VolatileAccess = volatility };
        _collections.Add(key, type);
        if (kind == PrimitiveKind.RawStorage)
            SetRepresentation(type, new(extent, 1, 0));
        if (kind == PrimitiveKind.String)
            SetRepresentation(type, new(Target.PointerSize + 4L * extent, 4, 0));
        if (kind == PrimitiveKind.Slice)
            SetRepresentation(type, new(Target.PointerSize * 2, Target.PointerSize, 0));
        return type;
    }

    private readonly Dictionary<(PrimitiveType, bool, bool), PrimitiveType> _bindings = [];

    internal PrimitiveType Binding(PrimitiveType target, bool writable, bool volatileAccess)
    {
        var key = (target, writable, volatileAccess);
        if (_bindings.TryGetValue(key, out var existing))
            return existing;
        var type = new PrimitiveType($"{(writable ? "writable" : "view")} {(volatileAccess ? "volatile " : "")}{target}", PrimitiveKind.Binding)
        {
            Element = target, WritableAccess = writable, VolatileAccess = volatileAccess,
        };
        SetRepresentation(type, new(Target.PointerSize, Target.PointerSize, Target.PointerSize * 8));
        _bindings.Add(key, type);
        return type;
    }

    public TargetProfile Target { get; }
    internal FloatingPointOptions FloatingPoint { get; init; } = new();
    public PrimitiveType Error { get; }
    public PrimitiveType this[string name] => _names[name];
    public PrimitiveType? Find(string name) => _names.GetValueOrDefault(name);
    public TypeRepresentation Representation(PrimitiveType type) => _representations[type];
    public int Bits(PrimitiveType type) => Representation(type).ValueBits;

    internal bool HasRepresentation(PrimitiveType type) => _representations.ContainsKey(type);

    internal void SetRepresentation(PrimitiveType type, TypeRepresentation representation) =>
        _representations.Add(type, representation);

    private void Add(string name, PrimitiveKind kind, int size, int? valueBits = null, int? alignment = null)
    {
        var type = new PrimitiveType(name, kind);
        _names.Add(name, type);
        _representations.Add(type, new(size, alignment ?? size, valueBits ?? size * 8));
    }
}

public abstract class Symbol(string name, SourceLocation location)
{
    public string Name { get; } = name;
    public SourceLocation Location { get; } = location;
}

public sealed class ClassSymbol(string name, SourceLocation location) : Symbol(name, location)
{
    internal string LinkPrefix { get; set; } = "vyr";
    public PrimitiveType? ReferenceType { get; internal set; }
    public PrimitiveType? ObjectStorage { get; internal set; }
    public bool IsFinal { get; internal set; }
    public bool IsAbstract { get; internal set; }
    public bool IsAllocator { get; internal set; }
    public MethodSymbol? Allocate { get; internal set; }
    public MethodSymbol? Deallocate { get; internal set; }
    public bool IsInterface { get; internal set; }
    public ClassSymbol? Base { get; internal set; }
    internal bool HasHeader => !IsAllocator && (!IsFinal || Base is not null || DirectInterfaces.Count != 0);
    internal List<ClassSymbol> DirectInterfaces { get; } = [];
    internal HashSet<ClassSymbol> Interfaces { get; } = [];
    internal Dictionary<string, Symbol> EffectiveMembers { get; } = new(StringComparer.Ordinal);
    internal Dictionary<int, MethodSymbol> InterfaceDispatch { get; } = [];
    internal string InterfaceTableName => $"{LinkPrefix}.{Name}.interfaces";
    public TypeRepresentation? ObjectRepresentation { get; internal set; }
    internal List<InstanceFieldSymbol> InstanceFields { get; } = [];
    internal MethodSymbol? Constructor { get; set; }
    internal List<MethodSymbol> Dispatch { get; } = [];
    internal string DescriptorName => $"{LinkPrefix}.{Name}.descriptor";
    internal Dictionary<string, Symbol> Members { get; } = new(StringComparer.Ordinal);
}

public sealed class MethodSymbol(
    string name, SourceLocation location, ClassSymbol owner, PrimitiveType result,
    ImmutableArray<VariableSymbol> parameters, bool isPublic, bool isEntry, bool isPanic, bool inline, bool noInline, string? accessor) : Symbol(name, location)
{
    public ClassSymbol Owner { get; } = owner;
    public PrimitiveType Result { get; } = result;
    public ImmutableArray<VariableSymbol> Parameters { get; } = parameters;
    public VariableSymbol? Receiver { get; internal set; }
    public bool IsConstructor { get; internal set; }
    internal ImmutableArray<BoundAspect> Aspects { get; set; } = [];
    public PrimitiveType? FailureType { get; internal set; }
    internal int DispatchSlot { get; set; } = -1;
    internal int InterfaceSlot { get; set; } = -1;
    internal TokenKind Accessibility { get; set; }
    internal bool IsAbstract { get; set; }
    internal bool IsOverride { get; set; }
    internal bool IsFinal { get; set; }
    internal IEnumerable<VariableSymbol> AbiParameters => Receiver is null ? Parameters : Parameters.Prepend(Receiver);
    public bool IsPublic { get; } = isPublic;
    public bool IsEntry { get; } = isEntry;
    public bool IsPanic { get; } = isPanic;
    public bool Inline { get; } = inline;
    public bool NoInline { get; } = noInline;
    public string? Accessor { get; } = accessor;
    internal string? NativeName { get; set; }
    internal string? Section { get; set; }
    internal string? Assembly { get; set; }
    internal bool IsExternal { get; set; }
    internal bool IsNativeBoundary => NativeName is not null || IsExternal || Assembly is not null;
    internal string LinkName => NativeName ?? (Accessor is null ? $"{Owner.LinkPrefix}.{Owner.Name}.{Name}" : $"{Owner.LinkPrefix}.{Owner.Name}.{Name}.{Accessor}");
}

public enum StorageDuration { Local, Persistent, Allocator }

public class VariableSymbol(
    string name, SourceLocation location, PrimitiveType type, bool isMutable) : Symbol(name, location)
{
    public PrimitiveType Type { get; } = type;
    public bool IsMutable { get; } = isMutable;
    public bool IsVolatile { get; internal set; }
    public int PlacementAlignment { get; internal set; }
    public StorageDuration Duration { get; internal set; }
    public BoundExpression? RequestedCapacity { get; internal set; }
    public string? Section { get; internal set; }
    internal string? PersistentName { get; set; }
    internal string? NativeName { get; set; }
}

public sealed class ConstantSymbol(string name, SourceLocation location, bool isPublic) : Symbol(name, location)
{
    public bool IsPublic { get; } = isPublic;
    internal bool IsProtected { get; set; }
    public ConstantValue? Value { get; internal set; }
    internal PrimitiveType? ResolvedType { get; set; }
}

public sealed class StaticFieldSymbol(string name, SourceLocation location, PrimitiveType type,
    bool mutable, ClassSymbol owner, bool isPublic) : VariableSymbol(name, location, type, mutable)
{
    public ClassSymbol Owner { get; } = owner;
    internal bool IsProtected { get; set; }
    public bool IsPublic { get; } = isPublic;
    public ConstantValue? Initializer { get; internal set; }
    public bool Uninitialized { get; internal set; }
    internal bool IsSignalStorage { get; set; }
    internal string LinkName => NativeName ?? $"{Owner.LinkPrefix}.{Owner.Name}.{Name}";
}

internal sealed class PropertySymbol(string name, SourceLocation location) : Symbol(name, location)
{
    internal MethodSymbol? Getter { get; set; }
    internal MethodSymbol? Setter { get; set; }
}

public sealed class NominalTypeSymbol : Symbol
{
    internal NominalTypeSymbol(string name, SourceLocation location, bool exported, PrimitiveKind kind, bool exactLayout)
        : base(name, location)
    {
        Exported = exported;
        ExactLayout = exactLayout;
        Type = new(name, kind) { Nominal = this };
    }

    public PrimitiveType Type { get; }
    public bool Exported { get; }
    public bool ExactLayout { get; }
    public PrimitiveType? Underlying { get; internal set; }
    public ImmutableArray<CompositeField> Fields { get; internal set; } = [];
    public ImmutableArray<PaddingRange> Padding { get; internal set; } = [];
    public ImmutableArray<ConstantValue> EnumValues { get; internal set; } = [];
    internal NominalTypeSymbol? ErrorIdentifier { get; set; }
    internal bool IsErrorIdentifier { get; set; }
    public bool ContainsReadonly { get; internal set; }
    public bool ContainsVolatile { get; internal set; }
    internal Dictionary<string, Symbol> Members { get; } = new(StringComparer.Ordinal);
}

public readonly record struct PaddingRange(long Offset, long Size);

public sealed class CompositeField(string name, SourceLocation location, PrimitiveType type, int index,
    bool isReadonly, bool isVolatile) : Symbol(name, location)
{
    public PrimitiveType Type { get; } = type;
    public int Index { get; } = index;
    public bool IsReadonly { get; } = isReadonly;
    public bool IsVolatile { get; } = isVolatile;
    public long Offset { get; internal set; }
    public ConstantValue? Default { get; internal set; }
}

public sealed class SignalSymbol(string name, SourceLocation location, ClassSymbol owner, TokenKind accessibility,
    ImmutableArray<PrimitiveType> parameters, uint capacity) : Symbol(name, location)
{
    internal ClassSymbol Owner { get; } = owner;
    internal TokenKind Accessibility { get; } = accessibility;
    internal ImmutableArray<PrimitiveType> Parameters { get; } = parameters;
    internal uint Capacity { get; } = capacity;
    internal StaticFieldSymbol? StaticStorage { get; set; }
    internal CompositeField? Field { get; set; }
}

internal sealed class InstanceFieldSymbol(ClassSymbol owner, CompositeField field, TokenKind access, bool embedded)
    : Symbol(field.Name, field.Location)
{
    internal CompositeField Field { get; } = field;
    internal ClassSymbol Owner { get; } = owner;
    internal TokenKind Access { get; } = access;
    internal bool IsPublic => Access == TokenKind.PublicKeyword;
    internal bool Embedded { get; } = embedded;
    internal SignalSymbol? Signal { get; set; }
    internal int PlacementAlignment { get; set; }
}
