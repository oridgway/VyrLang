using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private sealed record NominalDeclaration(NominalTypeSymbol Symbol, DeclarationSyntax Syntax, ModuleScope Module);
    private sealed record FieldDefault(ExpressionSyntax Syntax, ModuleScope Module);
    private readonly List<(StaticClassSymbol Owner, AggregateSyntax Declaration, ModuleScope Module)> _classes = [];
    private readonly Dictionary<NominalTypeSymbol, NominalDeclaration> _nominals = [];
    private readonly Dictionary<CompositeField, FieldDefault> _defaults = [];
    private readonly HashSet<object> _resolving = [];
    private readonly HashSet<object> _completed = [];
    private readonly HashSet<NominalTypeSymbol> _enumsComplete = [];
    private readonly HashSet<NominalTypeSymbol> _enumsActive = [];
    private Dictionary<ConstantSymbol, ConstantDeclaration> _constantIndex = [];

    private void DeclareNominal(SyntaxToken name, DeclarationSyntax syntax, bool exported, PrimitiveKind kind, bool exact)
    {
        var symbol = new NominalTypeSymbol(Text(name), syntax.Location, exported, kind, exact);
        if (DeclareModule(symbol, exported))
            _nominals.Add(symbol, new(symbol, syntax, _current));
    }

    private void CollectNominalMembers()
    {
        foreach (var entry in _nominals.Values)
        {
            _current = entry.Module;
            _owner = null;
            if (entry.Syntax is EnumSyntax enumeration)
            {
                var underlying = ResolveType(enumeration.Underlying!);
                if (!underlying.IsInteger)
                    Report(enumeration.Location, "An enum requires an explicit integer underlying type.");
                else
                {
                    entry.Symbol.Underlying = underlying;
                    _types.SetRepresentation(entry.Symbol.Type, _types.Representation(underlying));
                }
                foreach (var item in enumeration.Items)
                {
                    string name = Text(item.Name);
                    AddNominalMember(entry.Symbol, new ConstantSymbol(name, item.Location, true));
                }
                continue;
            }

            var aggregate = (AggregateSyntax)entry.Syntax;
            var fields = ImmutableArray.CreateBuilder<CompositeField>();
            foreach (var member in aggregate.Members)
            {
                switch (member)
                {
                    case FieldSyntax field:
                        var type = ResolveType(field.Type!);
                        if (type.Kind is PrimitiveKind.Callable or PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo)
                        {
                            Report(field.Location, "Field type cannot be stored in a composite.");
                            type = Error;
                        }
                        if (entry.Symbol.ExactLayout && type.Nominal is { ExactLayout: false, Type.IsComposite: true })
                            Report(field.Location, "A layout cannot contain an ordinary type.");
                        var stored = new CompositeField(Text(field.Name), field.Location, type, fields.Count,
                            field.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword),
                            field.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword));
                        if (AddNominalMember(entry.Symbol, stored))
                        {
                            fields.Add(stored);
                            if (field.Value is { } value)
                                _defaults.Add(stored, new(value, entry.Module));
                        }
                        break;
                    case ConstantSyntax constant:
                        var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, true);
                        if (AddNominalMember(entry.Symbol, symbol))
                            _constantDeclarations.Add(new(symbol, constant, null, entry.Module));
                        break;
                    case AssertionSyntax assertion:
                        _assertions.Add((assertion, null, entry.Module));
                        break;
                    case PaddingSyntax:
                        break;
                    default:
                        Unsupported(member, "This composite member");
                        break;
                }
            }
            entry.Symbol.Fields = fields.ToImmutable();
        }
    }

    private bool AddNominalMember(NominalTypeSymbol owner, Symbol member)
    {
        if (member.Name is "SIZE" or "ALIGNMENT" or "offsetOf" or "canCast")
        {
            bool reserved = member.Name is "SIZE" or "ALIGNMENT" ||
                (owner.Type.IsComposite ? member.Name == "offsetOf" : member.Name == "canCast");
            if (reserved && member is not CompositeField)
            {
                Report(member.Location, $"'{member.Name}' is a reserved type-qualified member.");
                return false;
            }
        }
        if (owner.Members.TryAdd(member.Name, member))
            return true;
        Report(member.Location, $"Duplicate member '{member.Name}'.");
        return false;
    }

    private void PrepareConstantResolution() => _constantIndex = _constantDeclarations.ToDictionary(item => item.Symbol);

    private bool EnterDependency(object key, SourceLocation location)
    {
        if (_resolving.Count >= 220)
        {
            Report(location, "Representation or constant dependency depth limit exceeded.");
            return false;
        }
        if (_resolving.Add(key))
            return true;
        Report(location, "Cyclic representation or constant dependency.", "VYR2502");
        return false;
    }

    private void InDeclaration(ModuleScope module, StaticClassSymbol? owner, int position, Action action)
    {
        var saved = (_current, _owner, _constantPosition, _scope);
        _current = module;
        _owner = owner;
        _constantPosition = position;
        _scope = new(null);
        try { action(); }
        finally { (_current, _owner, _constantPosition, _scope) = saved; }
    }

    private void ResolveConstant(ConstantDeclaration declaration)
    {
        var symbol = declaration.Symbol;
        if (_completed.Contains(symbol) || !EnterDependency(symbol, declaration.Syntax.Location))
            return;
        try
        {
            InDeclaration(declaration.Module, declaration.Owner, declaration.Syntax.Span.Start,
                () => BindConstant(symbol, declaration.Syntax));
            _completed.Add(symbol);
        }
        finally { _resolving.Remove(symbol); }
    }

    private bool EnsureRepresentation(NominalTypeSymbol symbol, SourceLocation use)
    {
        if (_types.HasRepresentation(symbol.Type))
            return true;
        if (_completed.Contains(symbol) || !EnterDependency(symbol, use))
            return false;
        try
        {
            var declaration = _nominals[symbol];
            if (declaration.Syntax is AggregateSyntax aggregate)
                InDeclaration(declaration.Module, null, aggregate.Span.Start, () => PlaceFields(symbol, aggregate));
            _completed.Add(symbol);
            return _types.HasRepresentation(symbol.Type);
        }
        finally { _resolving.Remove(symbol); }
    }

    private void PlaceFields(NominalTypeSymbol symbol, AggregateSyntax aggregate)
    {
        long offset = 0;
        int alignment = 1;
        var padding = ImmutableArray.CreateBuilder<PaddingRange>();
        bool valid = true;
        foreach (var member in aggregate.Members)
        {
            if (member is PaddingSyntax bytes)
            {
                _constantPosition = bytes.Span.Start;
                var count = BindExpression(bytes.Count, _types["usize"]);
                if (count.Constant is { } size)
                {
                    if (size.Bits != 0)
                        padding.Add(new(offset, (long)size.Bits));
                    offset += (long)size.Bits;
                }
                else
                {
                    Report(bytes.Location, "Padding size must be a fully evaluable usize.");
                    valid = false;
                }
            }
            else if (member is FieldSyntax field &&
                     symbol.Members.GetValueOrDefault(Text(field.Name)) is CompositeField stored && stored.Location == field.Location)
            {
                var target = stored.Type;
                if (target == Error || target.Nominal is { } nominal && !EnsureRepresentation(nominal, field.Location))
                {
                    valid = false;
                    continue;
                }
                var representation = _types.Representation(target);
                int fieldAlignment = symbol.ExactLayout ? 1 : representation.Alignment;
                alignment = Math.Max(alignment, fieldAlignment);
                offset = Align(offset, fieldAlignment);
                stored.Offset = offset;
                offset += representation.Size;
                symbol.ContainsReadonly |= stored.IsReadonly || target.Nominal?.ContainsReadonly == true;
                symbol.ContainsVolatile |= stored.IsVolatile || target.Nominal?.ContainsVolatile == true;
            }
            if (offset > uint.MaxValue)
            {
                Report(member.Location, "Aggregate representation exceeds the target usize size.");
                return;
            }
        }

        if (!valid)
            return;
        offset = Align(offset, alignment);
        if (offset == 0 || offset > uint.MaxValue)
        {
            Report(aggregate.Location, "Aggregate representation must have a positive size representable as target usize.");
            return;
        }
        symbol.Padding = padding.ToImmutable();
        _types.SetRepresentation(symbol.Type, new(offset, alignment, 0));
    }

    private static long Align(long offset, int alignment) => (offset + alignment - 1) & -(long)alignment;

    private bool EnsureDefault(CompositeField field, SourceLocation use)
    {
        if (!_defaults.TryGetValue(field, out var entry))
            return false;
        if (_completed.Contains(field))
            return field.Default.HasValue;
        if (!EnterDependency(field, use))
            return false;
        try
        {
            InDeclaration(entry.Module, null, field.Location.Span.Start, () =>
            {
                var initial = BindExpression(entry.Syntax, field.Type);
                field.Default = initial.Constant;
                if (field.Default is null && initial.Type != Error)
                    Report(entry.Syntax.Location, "A field default must be fully evaluable.");
            });
            _completed.Add(field);
            return field.Default.HasValue;
        }
        finally { _resolving.Remove(field); }
    }

    private bool EnsureEnumValues(NominalTypeSymbol symbol, SourceLocation use)
    {
        if (_enumsComplete.Contains(symbol))
            return true;
        if (symbol.Underlying is not { } underlying)
            return false;
        if (_enumsActive.Count >= 220 || !_enumsActive.Add(symbol))
        {
            Report(use, "Cyclic enum member dependency or enum dependency depth limit exceeded.", "VYR2502");
            return false;
        }
        try
        {
            var declaration = _nominals[symbol];
            var syntax = (EnumSyntax)declaration.Syntax;
            var values = ImmutableArray.CreateBuilder<ConstantValue>();
            var seen = new HashSet<ulong>();
            InDeclaration(declaration.Module, null, syntax.Span.Start, () =>
            {
                foreach (var item in syntax.Items)
                {
                    if (symbol.Members.GetValueOrDefault(Text(item.Name)) is not ConstantSymbol member ||
                        member.Location != item.Location || item.Value is null)
                        continue;
                    _constantPosition = item.Span.Start;
                    var expression = BindExpression(item.Value, underlying);
                    member.ResolvedType = symbol.Type;
                    if (expression.Constant is not { } value)
                    {
                        if (expression.Type != Error)
                            Report(item.Location, "An enum member requires a fully evaluable underlying value.");
                        continue;
                    }
                    if (!seen.Add(value.Bits))
                        Report(item.Location, "Duplicate evaluated enum value.");
                    var nominal = new ConstantValue(symbol.Type, value.Bits);
                    member.Value = nominal;
                    values.Add(nominal);
                }
            });
            symbol.EnumValues = values.ToImmutable();
            _enumsComplete.Add(symbol);
            return true;
        }
        finally { _enumsActive.Remove(symbol); }
    }

    private void CheckVisibleContracts()
    {
        foreach (var entry in _nominals.Values)
        {
            if (!entry.Symbol.Exported)
                continue;
            foreach (var field in entry.Symbol.Fields)
                Exposed(field.Type, field.Location);
            foreach (var constant in entry.Symbol.Members.Values.OfType<ConstantSymbol>())
                if (constant.ResolvedType is { } type)
                    Exposed(type, constant.Location);
        }
        foreach (var (field, _, module) in _fields)
            if (field.IsPublic && module.Exports.ContainsValue(field.Owner))
                Exposed(field.Type, field.Location);
        foreach (var (method, _, module) in _methods)
            if (method.IsPublic && module.Exports.ContainsValue(method.Owner))
            {
                Exposed(method.Result, method.Location);
                foreach (var parameter in method.Parameters)
                    Exposed(parameter.Type, parameter.Location);
            }
        foreach (var constant in _constantDeclarations)
            if (constant.Symbol.ResolvedType is { } type &&
                (constant.Module.Exports.ContainsValue(constant.Symbol) ||
                 constant.Owner is not null && constant.Symbol.IsPublic && constant.Module.Exports.ContainsValue(constant.Owner)))
                Exposed(type, constant.Symbol.Location);

        void Exposed(PrimitiveType type, SourceLocation location)
        {
            if (type.Nominal is { Exported: false })
                Report(location, $"An externally visible contract exposes private type '{type.Name}'.");
            if (type.Signature is { } signature)
            {
                Exposed(signature.Result, location);
                foreach (var parameter in signature.Parameters)
                    Exposed(parameter, location);
            }
        }
    }
}
