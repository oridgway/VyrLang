using System.Collections.Immutable;
using Vyr.Compiler.Source;
using Vyr.Compiler.Targets;

namespace Vyr.Compiler.Semantics;

public enum PrimitiveKind { Error, Void, Never, Signed, Unsigned, Float, Boolean, Char, Address, PanicReason, PanicInfo }

public sealed class PrimitiveType
{
    internal PrimitiveType(string name, PrimitiveKind kind) { Name = name; Kind = kind; }
    public string Name { get; }
    public PrimitiveKind Kind { get; }
    public bool IsInteger => Kind is PrimitiveKind.Signed or PrimitiveKind.Unsigned;
    public bool IsNumeric => IsInteger || Kind == PrimitiveKind.Float;
    public bool IsSigned => Kind == PrimitiveKind.Signed;
    public override string ToString() => Name;
}

public readonly record struct TypeRepresentation(int Size, int Alignment, int ValueBits)
{
    public int StorageBits => Size * 8;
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

    public TargetProfile Target { get; }
    public PrimitiveType Error { get; }
    public PrimitiveType this[string name] => _names[name];
    public PrimitiveType? Find(string name) => _names.GetValueOrDefault(name);
    public TypeRepresentation Representation(PrimitiveType type) => _representations[type];
    public int Bits(PrimitiveType type) => Representation(type).ValueBits;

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

public sealed class StaticClassSymbol(string name, SourceLocation location) : Symbol(name, location)
{
    internal Dictionary<string, Symbol> Members { get; } = new(StringComparer.Ordinal);
}

public sealed class MethodSymbol(
    string name, SourceLocation location, StaticClassSymbol owner, PrimitiveType result,
    ImmutableArray<VariableSymbol> parameters, bool isPublic, bool isEntry, bool isPanic) : Symbol(name, location)
{
    public StaticClassSymbol Owner { get; } = owner;
    public PrimitiveType Result { get; } = result;
    public ImmutableArray<VariableSymbol> Parameters { get; } = parameters;
    public bool IsPublic { get; } = isPublic;
    public bool IsEntry { get; } = isEntry;
    public bool IsPanic { get; } = isPanic;
    internal string LinkName => $"vyr.{Owner.Name}.{Name}";
}

public sealed class VariableSymbol(
    string name, SourceLocation location, PrimitiveType type, bool isMutable) : Symbol(name, location)
{
    public PrimitiveType Type { get; } = type;
    public bool IsMutable { get; } = isMutable;
}

public sealed class ConstantSymbol(string name, SourceLocation location, bool isPublic) : Symbol(name, location)
{
    public bool IsPublic { get; } = isPublic;
    public ConstantValue? Value { get; internal set; }
    internal PrimitiveType? ResolvedType { get; set; }
}
