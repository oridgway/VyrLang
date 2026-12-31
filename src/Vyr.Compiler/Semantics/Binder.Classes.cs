// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private readonly Dictionary<ClassSymbol, (AggregateSyntax Syntax, ModuleScope Module)> _objectDeclarations = [];
    private readonly Dictionary<InstanceFieldSymbol, FieldSyntax> _instanceDeclarations = [];
    private readonly List<(MethodSymbol Method, ConstructorSyntax? Syntax, ModuleScope Module)> _constructors = [];
    private HashSet<InstanceFieldSymbol>? _constructed;
    private ConstructSyntax? _outerConstruction;
    private bool _localConstructionForbidden;

    private PrimitiveType? ProbeClassType(TypeSyntax type) => type is NamedTypeSyntax name
        ? (_module.GetValueOrDefault(Text(name.Name)) as ClassSymbol)?.ReferenceType : null;

    private BoundExpression BindClassQuery(MemberSyntax syntax, ClassSymbol owner, string member)
    {
        if (owner.ReferenceType is null)
            return Fail(syntax, "A static class has no reference or object representation.");
        bool complete = member.StartsWith("OBJECT_", StringComparison.Ordinal);
        if (complete && (owner.IsAbstract || owner.IsInterface))
            return Fail(syntax, "An abstract class or interface has no complete object representation query.");
        if (complete && !EnsureObjectRepresentation(owner, syntax.Location))
            return new BoundError(syntax.Location, Error);
        var representation = complete ? owner.ObjectRepresentation!.Value : _types.Representation(owner.ReferenceType);
        return Literal(syntax.Location, new(_types["usize"], (ulong)(member.EndsWith("SIZE", StringComparison.Ordinal)
            ? representation.Size : representation.Alignment)));
    }

    private T WithoutLocalConstruction<T>(Func<T> bind)
    {
        bool previous = _localConstructionForbidden;
        int previousLoops = _loops;
        _localConstructionForbidden = true;
        _loops = 0;
        try { return bind(); }
        finally
        {
            _localConstructionForbidden = previous;
            _loops = previousLoops;
        }
    }

    private void DeclareClass(AggregateSyntax declaration, bool exported)
    {
        bool statics = HasFlag(declaration.Parameters, "static");
        bool final = HasFlag(declaration.Parameters, "final");
        bool abstractClass = HasFlag(declaration.Parameters, "abstract");
        bool isInterface = declaration.Keyword.Kind == TokenKind.InterfaceKeyword;
        bool isAllocator = declaration.Keyword.Kind == TokenKind.AllocatorKeyword;
        if (declaration.Parameters?.Items.Any(flag => Text(flag.Name) is not ("static" or "final" or "abstract")) == true ||
            (statics ? 1 : 0) + (final ? 1 : 0) + (abstractClass ? 1 : 0) > 1)
        {
            Unsupported(declaration, "This class category");
            return;
        }
        var owner = new ClassSymbol(Text(declaration.Name), declaration.Location)
        {
            LinkPrefix = _current.LinkPrefix, IsFinal = final, IsAbstract = abstractClass, IsInterface = isInterface,
            IsAllocator = isAllocator,
        };
        if (!DeclareModule(owner, exported))
            return;
        if (!statics)
        {
            owner.ReferenceType = new(owner.Name, PrimitiveKind.ObjectReference) { Class = owner };
            owner.ObjectStorage = new(owner.Name, PrimitiveKind.ObjectStorage) { Class = owner };
            int width = _types.Target.PointerSize;
            _types.SetRepresentation(owner.ReferenceType, new(width, width, width * 8));
            _objectDeclarations.Add(owner, (declaration, _current));
        }
        _classes.Add((owner, declaration, _current));
    }

    private void CollectInstanceField(ClassSymbol owner, FieldSyntax syntax, TokenKind access)
    {
        if (syntax.Type is null)
        {
            Report(syntax.Location, "An instance field requires an explicit type.");
            return;
        }
        bool embedded = HasFlag(syntax.Parameters, "embedded");
        bool previousEmbedded = _embeddedFieldType;
        _embeddedFieldType = embedded;
        PrimitiveType type;
        try { type = ResolveSlotType(syntax.Type, HasFlag(syntax.Parameters, "voidable")); }
        finally { _embeddedFieldType = previousEmbedded; }
        bool readOnly = syntax.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword);
        bool volatility = syntax.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword);
        if (embedded && (owner.IsAllocator || syntax.Value is not null || readOnly || volatility ||
            EmbeddedClass(type) is not { IsAbstract: false, IsInterface: false, IsAllocator: false }))
            Report(syntax.Location, "An embedded field needs a concrete class or one-dimensional class array and no initializer or qualifiers.");
        if (!embedded && syntax.Value is null && type.Kind != PrimitiveKind.RawStorage)
            Report(syntax.Location, "An instance field requires an explicit initializer or uninitialized.");
        if (type.Kind is PrimitiveKind.Error or PrimitiveKind.Void or PrimitiveKind.Never)
            return;
        if ((readOnly || volatility) && type.Kind is PrimitiveKind.Binding or PrimitiveKind.Slice ||
            volatility && !IsVolatileStorage(type))
            Report(syntax.Location, "The field does not support these storage qualifications.");

        var field = new CompositeField(Text(syntax.Name), syntax.Location, type, owner.InstanceFields.Count, readOnly, volatility);
        var symbol = new InstanceFieldSymbol(owner, field, access, embedded);
        if (!DeclareMember(owner, symbol))
            return;
        owner.InstanceFields.Add(symbol);
        _instanceDeclarations.Add(symbol, syntax);
    }

    private bool EnsureObjectRepresentation(ClassSymbol owner, SourceLocation use)
    {
        if (owner.IsInterface)
            return false;
        if (owner.ObjectRepresentation is not null)
            return true;
        if (_completed.Contains(owner) || !EnterDependency(owner, use))
            return false;
        try
        {
            if (owner.Base is { } parent && !EnsureObjectRepresentation(parent, use))
                return false;
            var (syntax, module) = _objectDeclarations[owner];
            InDeclaration(module, owner, syntax.Span.Start, () =>
            {
                foreach (var member in syntax.Members.OfType<ModifiedDeclarationSyntax>())
                    if (member.Declaration is SignalSyntax signal && !HasFlag(signal.Parameters, "static"))
                    {
                        _constantPosition = signal.Span.Start;
                        CollectSignal(owner, signal, member.Modifier.Kind, isStatic: false);
                    }
                    else if (member.Declaration is FieldSyntax field && !HasFlag(field.Parameters, "static"))
                    {
                        _constantPosition = field.Span.Start;
                        CollectInstanceField(owner, field, member.Modifier.Kind);
                    }

                int alignment = owner.Base?.ObjectRepresentation?.Alignment ?? (owner.HasHeader ? _types.Target.PointerSize : 1);
                long offset = owner.Base?.ObjectRepresentation?.Size ?? (owner.HasHeader ? _types.Target.PointerSize : 0);
                foreach (var member in owner.InstanceFields)
                {
                    var field = member.Field;
                    var fieldSyntax = _instanceDeclarations.GetValueOrDefault(member);
                    _constantPosition = fieldSyntax?.Span.Start ?? field.Location.Span.Start;
                    TypeRepresentation representation;
                    if (member.Embedded)
                    {
                        var child = EmbeddedClass(field.Type);
                        if (child is null || child.IsAbstract || child.IsInterface || !EnsureObjectRepresentation(child, field.Location))
                            return;
                        representation = child.ObjectRepresentation!.Value;
                        if (field.Type.Kind == PrimitiveKind.Array)
                        {
                            if (field.Type.Extent > uint.MaxValue / representation.Size)
                            {
                                Report(field.Location, "Embedded array representation exceeds the target size.");
                                return;
                            }
                            representation = representation with { Size = representation.Size * field.Type.Extent };
                        }
                    }
                    else
                    {
                        if (!EnsureStoredRepresentation(field.Type, field.Location))
                            return;
                        representation = _types.Representation(field.Type);
                    }
                    int placedAlignment = representation.Alignment;
                    foreach (var parameter in fieldSyntax?.Parameters?.Items ?? [])
                    {
                        if (Text(parameter.Name) == "embedded" || Text(parameter.Name) == "voidable" && field.Type.PresentType is not null)
                            continue;
                        if (Text(parameter.Name) == "alignment" && parameter.Value is ExpressionSyntax value &&
                            CollectionExtent(value) is { } count && count <= 1 << 29 && (count & (count - 1)) == 0 &&
                            count >= representation.Alignment)
                            placedAlignment = (int)count;
                        else
                            Report(parameter.Location, "Invalid instance field placement parameter.");
                    }
                    alignment = Math.Max(alignment, placedAlignment);
                    member.PlacementAlignment = placedAlignment;
                    field.Offset = Align(offset, placedAlignment);
                    offset = field.Offset + representation.Size;
                    if (offset > uint.MaxValue || representation.Size <= 0)
                    {
                        Report(field.Location, "Object representation exceeds the target size.");
                        return;
                    }
                    if (!member.Embedded)
                    {
                        var placement = new VariableSymbol(field.Name, field.Location, field.Type, !field.IsReadonly)
                        {
                            PlacementAlignment = placedAlignment, IsVolatile = field.IsVolatile,
                        };
                        ValidatePlacedVolatility(placement);
                    }
                }
                long size = Align(Math.Max(offset, 1), alignment);
                if (size > uint.MaxValue)
                {
                    Report(use, "Object representation exceeds the target size.");
                    return;
                }
                owner.ObjectRepresentation = new(size, alignment, 0);
                _types.SetRepresentation(owner.ObjectStorage!, owner.ObjectRepresentation.Value);
            });
            _completed.Add(owner);
            return owner.ObjectRepresentation is not null;
        }
        finally { _resolving.Remove(owner); }
    }

    private static ClassSymbol? EmbeddedClass(PrimitiveType type) =>
        (type.Kind == PrimitiveKind.Array ? type.Element : type)?.Class;

    private void CollectConstructor(ClassSymbol owner, ConstructorSyntax? syntax, bool visible, TokenKind access)
    {
        var location = syntax?.Location ?? owner.Location;
        if (owner.Constructor is not null || owner.IsFinal && access == TokenKind.ProtectedKeyword)
        {
            Report(location, "Duplicate constructor or protected constructor in a final class.");
            return;
        }
        var parameters = (syntax?.Parameters ?? []).Select(parameter =>
        {
            var type = ResolveSlotType(parameter.Type, parameter.Voidable is not null);
            return new VariableSymbol(Text(parameter.Name!), parameter.Location, type, type.Kind == PrimitiveKind.Slice);
        }).ToImmutableArray();
        var constructor = new MethodSymbol("$construct", location, owner, Void, parameters, visible, false, false, false, false, null)
        {
            Receiver = new("this", location, owner.ReferenceType!, false), IsConstructor = true, Accessibility = access,
        };
        owner.Constructor = constructor;
        _constructors.Add((constructor, syntax, _current));
    }

    private void BindConstructors(ImmutableArray<BoundMethod>.Builder bodies)
    {
        foreach (var (constructor, syntax, module) in _constructors)
        {
            _current = module;
            _owner = constructor.Owner;
            _method = constructor;
            if (_owner.ObjectRepresentation is null)
                continue;
            _scope = new(null);
            _constructed = [];
            var body = ImmutableArray.CreateBuilder<BoundStatement>();
            var receiver = new BoundRead(constructor.Location, constructor.Receiver!);
            _beforeSuper = _owner.Base is not null;
            if (!_beforeSuper)
                AddInitializers();
            foreach (var parameter in constructor.Parameters)
                DeclareLocal(parameter);
            bool reachable = true;
            foreach (var statement in syntax?.Body.Statements ?? [])
            {
                _outerConstruction = statement as ConstructSyntax;
                var bound = BindStatement(statement);
                _outerConstruction = null;
                if (reachable && HasReachableNormalReturn(bound))
                {
                    if (_beforeSuper)
                        Report(statement.Location, "Constructor can return before super completes.");
                    if (_constructed.Count != _owner.InstanceFields.Count(field => field.Embedded))
                        Report(statement.Location, "Constructor can return before all embedded fields are constructed.");
                }
                reachable &= CanComplete(bound);
                body.Add(bound);
                if (bound is BoundBaseConstruction)
                {
                    _beforeSuper = false;
                    AddInitializers();
                }
            }
            foreach (var field in _owner.InstanceFields.Where(field => field.Embedded && !_constructed.Contains(field)))
                Report(field.Location, "Each embedded field requires exactly one outermost construct statement.");
            if (_beforeSuper)
                Report(constructor.Location, "A derived constructor requires exactly one outermost super invocation.");
            _beforeSuper = false;
            _constructed = null;
            bodies.Add(new(constructor, new(constructor.Location, body.ToImmutable())));

            void AddInitializers()
            {
                var previousScope = _scope;
                _scope = new(null);
                foreach (var member in constructor.Owner.InstanceFields)
                {
                    var field = member.Field;
                    if (member.Signal is not null)
                    {
                        body.Add(new BoundInitializeSignal(field.Location, new(field.Location, receiver, field, false)));
                        continue;
                    }
                    var declaration = _instanceDeclarations[member];
                    if (member.Embedded || declaration.Value is not { } initializer || initializer is MarkerSyntax { Token.Kind: TokenKind.UninitializedKeyword })
                        continue;
                    _constantPosition = declaration.Span.Start;
                    _bindingStaticInitializer = true;
                    var value = BindExpression(initializer, field.Type,
                        storagePath: Unwrap(initializer) is CompositeLiteralSyntax or ArrayLiteralSyntax);
                    _bindingStaticInitializer = false;
                    if (value.Type != Error && value.Constant is null)
                        Report(initializer.Location, "An instance declaration initializer must be compile-time evaluable.");
                    if (value is BoundCompositeLiteral or BoundArrayLiteral)
                        ValidateFreshInitializer(value, field.IsVolatile);
                    else if (field.IsVolatile)
                        ValidateStorageOperation(new BoundObjectField(field.Location, receiver, field, false));
                    body.Add(new BoundInitialiseField(field.Location, new(field.Location, receiver, field, false), value));
                }
                _constantPosition = null;
                _scope = previousScope;
            }
        }
    }

    private BoundStatement BindEmbeddedConstruction(ConstructSyntax syntax)
    {
        if (syntax.Keyword.Kind == TokenKind.SuperKeyword)
            return BindBaseConstruction(syntax);
        if (_beforeSuper || _constructed is null || !ReferenceEquals(syntax, _outerConstruction) || syntax.Field is not { } name ||
            _owner?.Members.GetValueOrDefault(Text(name)) is not InstanceFieldSymbol { Embedded: true } field ||
            EmbeddedClass(field.Field.Type) is not { Constructor: { } constructor } target)
        {
            Report(syntax.Location, "construct requires an outermost embedded field of the declaring constructor.");
            return new BoundCompileTimeStatement(syntax.Location);
        }
        if (!constructor.IsPublic && constructor.Owner != _owner)
            Report(syntax.Location, "Embedded constructor is inaccessible here.");
        var arguments = BindObjectArguments(syntax.Location, syntax.Arguments, constructor);
        if (!_constructed.Add(field))
            Report(syntax.Location, "An embedded field can only be constructed once.");
        var receiver = new BoundRead(syntax.Location, _method!.Receiver!);
        return new BoundConstructObject(syntax.Location, new(syntax.Location, receiver, field.Field, true), target, arguments);
    }

    private BoundExpression BindNewObject(NewSyntax syntax)
    {
        var type = ResolveType(syntax.Type);
        if (type.Class is not { IsAbstract: false, IsInterface: false, Constructor: { } constructor } owner)
            return Fail(syntax, "Construction requires a concrete class or instance allocator.");
        if (!constructor.IsPublic && owner != _owner)
            return Fail(syntax, "Constructor is inaccessible here.");
        var provider = BindProvider(syntax.Acquisition, syntax.Location);
        if (provider.Duration == StorageDuration.Local && _localConstructionForbidden)
            return Fail(syntax, "Local construction requires an eligible expression outside loop conditions and updates.");
        string? section = null;
        if (syntax.Parameters is { Items.IsEmpty: false })
        {
            if (provider.Duration == StorageDuration.Persistent && syntax.Parameters.Items is
                [{ Value: LiteralSyntax { Token.DecodedText: { } name } } flag] && Text(flag.Name) == "section" &&
                IsNoInitSection(name))
                section = name;
            else
                Report(syntax.Location, "Object placement requires an eligible persistent no-initialisation section.");
        }
        var handler = BindAcquisitionHandler(syntax.Acquisition, provider, type);
        return new BoundNewObject(syntax.Location, owner, BindObjectArguments(syntax.Location, syntax.Arguments, constructor))
        {
            Persistent = provider.Duration == StorageDuration.Persistent, Section = section,
            Acquisition = provider.Call is { } call ? new(call, handler) : null,
        };
    }

    private ImmutableArray<BoundExpression> BindObjectArguments(SourceLocation location,
        ImmutableArray<ExpressionSyntax> expressions, MethodSymbol method)
    {
        if (expressions.Length != method.Parameters.Length)
            Report(location, "Incorrect argument count.");
        return [.. expressions.Select((expression, index) =>
        {
            var type = index < method.Parameters.Length ? method.Parameters[index].Type : null;
            RequireExplicitSliceAccess(expression, type);
            return BindExpression(expression, type);
        })];
    }

    private BoundExpression BindInstanceMember(MemberSyntax syntax, BoundExpression receiver)
    {
        var owner = receiver.Type.Class!;
        var member = owner.EffectiveMembers.GetValueOrDefault(Text(syntax.Name));
        bool direct = Unwrap(syntax.Receiver) is NameSyntax { Name.Kind: TokenKind.ThisKeyword } && owner == _owner;
        if (member is InstanceFieldSymbol field && AccessibleInstance(syntax.Receiver, field.Owner, field.Access))
        {
            if (field.Embedded && direct && field.Owner == _owner && _constructed is { } state && !state.Contains(field) && !_embeddedQuery)
                return Fail(syntax, "An embedded field cannot be evaluated before its construct completes.");
            return new BoundObjectField(syntax.Location, receiver, field.Field, field.Embedded) { DeclaringClass = field.Owner };
        }
        if (member is PropertySymbol { Getter: { Receiver: not null } getter } && AccessibleInstance(syntax.Receiver, getter.Owner, getter.Accessibility))
            return new BoundObjectCall(syntax.Location, getter, receiver, []);
        return Fail(syntax, "An accessible instance field or getter is required. Private and protected access requires direct this.");
    }

    private BoundExpression BindInstanceCall(InvocationSyntax syntax, MemberSyntax member, bool allowFailure)
    {
        var receiver = BindExpression(member.Receiver);
        var owner = receiver.Type.Class;
        if (owner?.EffectiveMembers.GetValueOrDefault(Text(member.Name)) is not MethodSymbol { Receiver: not null } method ||
            !AccessibleInstance(member.Receiver, method.Owner, method.Accessibility))
            return Fail(syntax, "An accessible instance method is required. Private and protected access requires direct this.");
        if (method.FailureType is not null && !allowFailure)
            return Fail(syntax, "A failable call requires a failed handler.");
        return new BoundObjectCall(syntax.Location, method, receiver, BindObjectArguments(syntax.Location, syntax.Arguments, method));
    }

    private BoundStatement? TryBindInstanceAssignment(AssignmentSyntax assignment, MemberSyntax member)
    {
        if (Probe(member.Receiver)?.Class is not { } owner)
            return null;
        var receiver = BindExpression(member.Receiver);
        if (owner.EffectiveMembers.GetValueOrDefault(Text(member.Name)) is PropertySymbol { Setter: { Receiver: not null } setter } &&
            AccessibleInstance(member.Receiver, setter.Owner, setter.Accessibility))
        {
            RequireExplicitSliceAccess(assignment.Value, setter.Parameters[0].Type);
            return new BoundExpressionStatement(assignment.Location, new BoundObjectCall(assignment.Location, setter, receiver,
                [BindExpression(assignment.Value, setter.Parameters[0].Type)]));
        }
        var target = BindInstanceMember(member, receiver);
        if (target is BoundObjectField { Embedded: false, Type.Kind: PrimitiveKind.Binding } binding &&
            Unwrap(assignment.Value) is not (MappingSyntax or UnarySyntax { Operator.Kind: TokenKind.ViewKeyword or TokenKind.WritableKeyword }))
            target = new BoundDereference(binding.Location, binding.Type.Element!, binding);
        if (target.Type.Kind is PrimitiveKind.Binding or PrimitiveKind.Slice)
            RequireExplicitSliceAccess(assignment.Value, target.Type);
        return BindStorageWrite(assignment, target);
    }

    private bool HasConstructorAuthority(BoundExpression expression) => expression switch
    {
        BoundObjectField { Embedded: false, Receiver: BoundRead read } field => _method is { IsConstructor: true } &&
            ReferenceEquals(read.Variable, _method.Receiver) && field.DeclaringClass == _owner,
        BoundCompositeField field => field.Receiver.Type.Nominal?.ErrorIdentifier is null && HasConstructorAuthority(field.Receiver),
        BoundCollectionIndex index when index.Receiver.Type.Kind == PrimitiveKind.Array => HasConstructorAuthority(index.Receiver),
        _ => false,
    };

    private bool _embeddedQuery;

    private static bool HasReachableNormalReturn(BoundStatement statement) => AnalyzeFlow(statement).HasFlag(Flow.Return);
}
