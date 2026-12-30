// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private sealed record NominalDeclaration(NominalTypeSymbol Symbol, DeclarationSyntax Syntax, ModuleScope Module);
    private sealed record FieldDefault(ExpressionSyntax Syntax, ModuleScope Module);
    private readonly List<(ClassSymbol Owner, AggregateSyntax Declaration, ModuleScope Module)> _classes = [];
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

    private void DeclareError(EnumSyntax syntax, bool exported)
    {
        string name = Text(syntax.Name);
        var identifier = new NominalTypeSymbol(name + ".ID", syntax.Location, exported, PrimitiveKind.Enum, false)
        {
            Underlying = _types["u32"],
        };
        var error = CreateErrorType(name, syntax.Location, exported, identifier);
        if (DeclareModule(error, exported))
            _nominals.Add(identifier, new(identifier, syntax, _current));
    }

    private void CollectNominalConstants()
    {
        foreach (var entry in _nominals.Values)
        {
            _current = entry.Module;
            _owner = null;
            if (entry.Syntax is EnumSyntax enumeration)
            {
                var underlying = enumeration.Underlying is { } declared ? ResolveType(declared) : _types["u32"];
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
                    if (entry.Symbol.IsErrorIdentifier && name is "ID" or "id" or "data")
                    {
                        Report(item.Location, $"'{name}' is reserved in an error declaration.");
                        continue;
                    }
                    AddNominalMember(entry.Symbol, new ConstantSymbol(name, item.Location, true));
                }
                continue;
            }

            foreach (var constant in ((AggregateSyntax)entry.Syntax).Members.OfType<ConstantSyntax>())
            {
                var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, true);
                if (AddNominalMember(entry.Symbol, symbol))
                    _constantDeclarations.Add(new(symbol, constant, null, entry.Module));
            }
        }
    }

    private void CollectStoredFields(NominalTypeSymbol symbol, AggregateSyntax aggregate)
    {
        var fields = ImmutableArray.CreateBuilder<CompositeField>();
        foreach (var member in aggregate.Members)
        {
            switch (member)
            {
                case FieldSyntax field:
                    _constantPosition = field.Span.Start;
                    var type = ResolveType(field.Type!);
                    if (ArrayLeaf(type).Kind is PrimitiveKind.Callable or PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo or PrimitiveKind.Slice or PrimitiveKind.Binding or PrimitiveKind.ObjectReference or PrimitiveKind.RawStorage)
                    {
                        Report(field.Location, "Field type cannot be stored in a composite.");
                        type = Error;
                    }
                    if (field.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword) &&
                        ArrayLeaf(type).Kind is PrimitiveKind.String or PrimitiveKind.Composite)
                        Report(field.Location, "A volatile field cannot contain strings or composite values.");
                    if (symbol.ExactLayout && ContainsLayoutIneligibleValue(type))
                        Report(field.Location, "A layout cannot contain an ordinary type or a string, including within arrays.");
                    var stored = new CompositeField(Text(field.Name), field.Location, type, fields.Count,
                        field.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword),
                        field.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword));
                    if (AddNominalMember(symbol, stored))
                    {
                        fields.Add(stored);
                        if (field.Value is { } value)
                            _defaults.Add(stored, new(value, _current));
                    }
                    break;
                case ConstantSyntax or PaddingSyntax:
                    break;
                case AssertionSyntax assertion:
                    _assertions.Add((assertion, null, _current));
                    break;
                default:
                    Unsupported(member, "This composite member");
                    break;
            }
        }
        symbol.Fields = fields.ToImmutable();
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

    private void InDeclaration(ModuleScope module, ClassSymbol? owner, int position, Action action)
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
                InDeclaration(declaration.Module, null, aggregate.Span.Start, () =>
                {
                    CollectStoredFields(symbol, aggregate);
                    PlaceFields(symbol, aggregate);
                });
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
                if (count.Constant is { Address: null } size)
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
                if (!EnsureStoredRepresentation(target, field.Location))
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
                symbol.ContainsReadonly |= stored.IsReadonly || target.ContainsReadonly;
                symbol.ContainsVolatile |= stored.IsVolatile || target.ContainsVolatile;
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
                ulong nextIdentifier = 0;
                foreach (var item in syntax.Items)
                {
                    if (symbol.Members.GetValueOrDefault(Text(item.Name)) is not ConstantSymbol member ||
                        member.Location != item.Location)
                        continue;
                    _constantPosition = item.Span.Start;
                    ulong bits;
                    if (item.Value is { } explicitValue)
                    {
                        var expression = BindExpression(explicitValue, underlying);
                        if (expression.Constant is not { Address: null } value)
                        {
                            if (expression.Type != Error)
                                Report(item.Location, "An identifier requires a fully evaluable underlying value.");
                            continue;
                        }
                        bits = value.Bits;
                    }
                    else if (symbol.IsErrorIdentifier && nextIdentifier <= uint.MaxValue)
                        bits = nextIdentifier;
                    else
                    {
                        Report(item.Location, "Implicit error identifier exceeds u32.");
                        continue;
                    }
                    nextIdentifier = bits + 1;
                    member.ResolvedType = symbol.Type;
                    if (!seen.Add(bits))
                        Report(item.Location, symbol.IsErrorIdentifier ? "Duplicate evaluated error identifier value." : "Duplicate evaluated enum value.");
                    var nominal = new ConstantValue(symbol.Type, bits);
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
        foreach (var (owner, _, module) in _classes)
        {
            if (!module.Exports.ContainsValue(owner))
                continue;
            if (owner.Base?.ReferenceType is { } baseType)
                Exposed(baseType, owner.Location);
            foreach (var contract in owner.DirectInterfaces)
                Exposed(contract.ReferenceType!, owner.Location);
            foreach (var field in owner.InstanceFields.Where(field => field.Access != TokenKind.PrivateKeyword))
                Exposed(field.Field.Type, field.Location);
            if (owner.Constructor is { Accessibility: not TokenKind.PrivateKeyword } constructor)
                CheckSignature(constructor);
            foreach (var member in owner.Members.Values)
            {
                if (member is SignalSymbol { Accessibility: not TokenKind.PrivateKeyword } signal)
                    foreach (var parameter in signal.Parameters)
                        Exposed(parameter, signal.Location);
                if (member is MethodSymbol method)
                    CheckSignature(method);
                else if (member is PropertySymbol property)
                {
                    if (property.Getter is { } getter) CheckSignature(getter);
                    if (property.Setter is { } setter) CheckSignature(setter);
                }
            }
        }
        foreach (var (field, _, module) in _fields)
            if ((field.IsPublic || field.IsProtected) && module.Exports.ContainsValue(field.Owner))
                Exposed(field.Type, field.Location);
        foreach (var constant in _constantDeclarations)
            if (constant.Symbol.ResolvedType is { } type &&
                (constant.Module.Exports.ContainsValue(constant.Symbol) ||
                 constant.Owner is not null && (constant.Symbol.IsPublic || constant.Symbol.IsProtected) && constant.Module.Exports.ContainsValue(constant.Owner)))
                Exposed(type, constant.Symbol.Location);

        void CheckSignature(MethodSymbol method)
        {
            if (method.Accessibility == TokenKind.PrivateKeyword)
                return;
            Exposed(method.Result, method.Location);
            if (method.FailureType is { } error)
                Exposed(error, method.Location);
            foreach (var parameter in method.Parameters)
                Exposed(parameter.Type, parameter.Location);
        }

        void Exposed(PrimitiveType type, SourceLocation location)
        {
            type = Present(type);
            if (type.Nominal is { Exported: false } || type.Class is { } owner &&
                !_objectDeclarations[owner].Module.Exports.ContainsValue(owner))
                Report(location, $"An externally visible contract exposes private type '{type.Name}'.");
            if (type.Element is { } element)
                Exposed(element, location);
            if (type.Signature is { } signature)
            {
                Exposed(signature.Result, location);
                if (signature.FailureType is { } error)
                    Exposed(error, location);
                foreach (var parameter in signature.Parameters)
                    Exposed(parameter, location);
            }
        }
    }
}
