// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;

namespace Vyr.Compiler.Semantics;

public static class SemanticAnalysis
{
    public static SemanticResult Bind(SyntaxTree syntax, TargetProfile target, bool executable = false,
        FloatingPointOptions? floatingPoint = null, CancellationToken cancellationToken = default)
    {
        var diagnostics = syntax.Root.Imports.Select(import => new SourceDiagnostic(
            "VYR2501", DiagnosticSeverity.Error, DiagnosticCategory.Semantic,
            "An import requires module discovery and configured source roots.",
            syntax.Source.Identity, import.Location)).ToImmutableArray();
        return Bind(new ModuleGraph([new(syntax.Source.Path ?? "", syntax, [])], diagnostics), target, executable, floatingPoint, cancellationToken);
    }

    public static SemanticResult Bind(ModuleGraph graph, TargetProfile target, bool executable = false,
        FloatingPointOptions? floatingPoint = null, CancellationToken cancellationToken = default) =>
        new Binder(graph, target, executable, floatingPoint, cancellationToken).Bind();
}

internal sealed partial class Binder
{
    private readonly ModuleGraph _graph;
    private readonly ModuleScope[] _modules;
    private ModuleScope _current = null!;
    private SyntaxTree _tree => _current.Source.Syntax;
    private readonly bool _executable;
    private readonly CancellationToken _cancellation;
    private readonly SemanticModelBuilder _model = new();
    private readonly PrimitiveTypes _types;
    private readonly ConstantEvaluator _constants;
    private readonly List<SourceDiagnostic> _diagnostics = [];
    private Dictionary<string, Symbol> _module => _current.Names;
    private readonly List<ConstantDeclaration> _constantDeclarations = [];
    private readonly List<(MethodSymbol Symbol, FunctionSyntax Syntax, ModuleScope Module)> _methods = [];
    private readonly List<(StaticFieldSymbol Symbol, FieldSyntax Syntax, ModuleScope Module)> _fields = [];
    private readonly List<(AssertionSyntax Syntax, ClassSymbol? Owner, ModuleScope Module)> _assertions = [];
    private readonly List<ConstantSymbol> _localConstants = [];
    private Scope _scope = new(null);
    private ClassSymbol? _owner;
    private MethodSymbol? _method;
    private MethodSymbol? _entry;
    private MethodSymbol? _panic;
    private int? _constantPosition;
    private int _depth;

    private PrimitiveType Error => _types.Error;
    private PrimitiveType Boolean => _types["boolean"];
    private PrimitiveType Void => _types["void"];

    internal Binder(ModuleGraph graph, TargetProfile target, bool executable, FloatingPointOptions? floatingPoint,
        CancellationToken cancellationToken = default)
    {
        _graph = graph;
        _modules = graph.Modules.Select((module, index) =>
            new ModuleScope(module, graph.Modules.Length == 1 ? "vyr" : $"vyr.m{index}")).ToArray();
        _executable = executable;
        _cancellation = cancellationToken;
        _types = new(target) { FloatingPoint = floatingPoint ?? new() };
        _constants = new(_types);
        _memoryOrder = CreateMemoryOrder();
        _allocationError = CreateBuiltinError("AllocationError", ["OutOfMemory", "UnsupportedAlignment", "RequestTooLarge", "RegionUnavailable", "Other"]);
        _signalError = CreateBuiltinError("SignalError", ["CapacityExceeded", "SubscriptionNotFound"]);
    }

    internal SemanticResult Bind()
    {
        var syntaxDiagnostics = _graph.Diagnostics.Concat(_graph.Modules.SelectMany(module => module.Syntax.Diagnostics));
        var primary = _graph.Modules.IsEmpty
            ? SyntaxTree.Parse(SourceText.Decode([]).Source!) : _graph.Modules[0].Syntax;
        foreach (var module in _modules)
        {
            _cancellation.ThrowIfCancellationRequested();
            _current = module;
            CollectModule();
        }
        BindImports();
        ResolveClassRelationships();
        CollectNominalConstants();
        foreach (var (owner, declaration, module) in _classes)
        {
            _cancellation.ThrowIfCancellationRequested();
            _current = module;
            foreach (var member in declaration.Members.OfType<ModifiedDeclarationSyntax>())
            {
                if (member.Declaration is not ConstantSyntax constant)
                    continue;
                if (owner.IsAllocator && constant.Parameters is not null)
                    Report(constant.Location, "Allocator members cannot declare linker constants.");
                var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, member.Modifier.Kind == TokenKind.PublicKeyword)
                {
                    IsProtected = member.Modifier.Kind == TokenKind.ProtectedKeyword,
                };
                if (DeclareMember(owner, symbol))
                    _constantDeclarations.Add(new(symbol, constant, owner, module));
            }
        }
        PrepareConstantResolution();
        _collectionRepresentationsReady = true;
        foreach (var (owner, declaration, module) in _classes)
        {
            _cancellation.ThrowIfCancellationRequested();
            _current = module;
            _owner = owner;
            if (owner.IsInterface)
                CollectInterface(owner, declaration);
            else
                CollectClass(owner, declaration);
        }
        foreach (var declaration in _classes)
            if (declaration.Owner.ReferenceType is not null && !declaration.Owner.IsInterface)
                EnsureObjectRepresentation(declaration.Owner, declaration.Declaration.Location);
        foreach (var declaration in _nominals.Values)
        {
            EnsureRepresentation(declaration.Symbol, declaration.Syntax.Location);
            if (declaration.Symbol.Type.Kind == PrimitiveKind.Enum)
                EnsureEnumValues(declaration.Symbol, declaration.Syntax.Location);
        }
        foreach (var (field, _, _) in _fields)
            EnsureStoredRepresentation(field.Type, field.Location);
        foreach (var (method, _, _) in _methods)
        {
            EnsureStoredRepresentation(method.Result, method.Location);
            foreach (var parameter in method.Parameters)
            {
                EnsureStoredRepresentation(parameter.Type, parameter.Location);
                ValidatePlacedVolatility(parameter);
                if (parameter.Type.ContainsVolatile)
                    Report(parameter.Location, "Volatile field storage cannot be passed by value.");
            }
            if (method.Result.ContainsVolatile)
                Report(method.Location, "Volatile field storage cannot be returned by value.");
        }
        ResolveDispatchContracts();
        ValidateAllocators();
        BindModuleConstants();
        foreach (var field in _defaults.Keys)
            EnsureDefault(field, field.Location);
        CheckVisibleContracts();

        // Resolve placement and native symbol identities for all static fields
        // before binding any static initializer so forward, self and circular
        // address relocations always observe final symbol identities and alignments.
        foreach (var (field, declaration, module) in _fields)
        {
            _current = module;
            _owner = field.Owner;
            _constantPosition = declaration.Span.Start;
            ApplyPlacement(field, declaration.Parameters);
        }

        foreach (var (field, declaration, module) in _fields)
        {
            _current = module;
            _owner = field.Owner;
            _constantPosition = declaration.Span.Start;
            ValidatePlacedVolatility(field);
            if (field.Type.Kind == PrimitiveKind.RawStorage)
            {
                if (!field.IsMutable || field.IsVolatile || declaration.Value is not null)
                    Report(declaration.Location, "A raw reservation cannot have storage qualifiers or an initializer.");
                ValidatePersistentSection(field);
                field.Uninitialized = true;
                continue;
            }
            if (declaration.Value is MarkerSyntax { Token.Kind: TokenKind.UninitializedKeyword } &&
                field.Type.Kind is not (PrimitiveKind.Error or PrimitiveKind.Void or PrimitiveKind.Never))
            {
                if (!field.IsMutable || field.Type.ContainsReadonly)
                    Report(declaration.Location, "Uninitialized storage requires mutable storage without readonly constituents.");
                field.Uninitialized = true;
                if (field.Section is { } uninitialisedSection && IsConflictingNoInitSection(uninitialisedSection))
                    Report(declaration.Location, "Uninitialized static storage cannot be placed in a standard initialized, zeroed or code section.");
                continue;
            }
            if (declaration.Value is not { } initializer || initializer is MarkerSyntax { Token.Kind: not TokenKind.VoidKeyword })
            {
                Unsupported(declaration, "Static storage without an explicit initialized value");
                continue;
            }
            if (field.Type == Error)
                continue;
            if (field.Section is { } section && IsConflictingInitializedSection(section, field.IsMutable))
                Report(declaration.Location, "Static storage placement conflicts with its initialization or mutability contract.");
            _bindingStaticInitializer = true;
            var value = BindExpression(initializer, field.Type);
            _bindingStaticInitializer = false;
            field.Initializer = value.Constant;
            if (value.Type != Error && value.Constant is null)
                Report(initializer.Location, "Static field initialization requires a constant value.");
        }
        _constantPosition = null;

        foreach (var (assertion, owner, module) in _assertions)
        {
            _current = module;
            _owner = owner;
            BindAssertion(assertion);
        }

        RecordSemanticModelDeclarations();
        PrepareAspects();
        var bodies = ImmutableArray.CreateBuilder<BoundMethod>();
        foreach (var (method, syntax, module) in _methods)
        {
            _cancellation.ThrowIfCancellationRequested();
            _current = module;
            _owner = method.Owner;
            _method = method;
            _scope = new(null);
            for (int pi = 0; pi < method.Parameters.Length; pi++)
            {
                var parameter = method.Parameters[pi];
                SourceLocation? paramSel = pi < syntax.Arguments.Length && syntax.Arguments[pi].Name is { IsMissing: false } pn
                    ? new SourceLocation(module.Source.Syntax.Source, pn.Span)
                    : null;
                DeclareLocal(parameter);
                _model.RecordDeclaration(parameter, new(
                    parameter.Name, SemanticSymbolKind.Parameter, parameter.Type.Name,
                    parameter.Location, _owner?.Name, null, false, parameter.Type == Error,
                    null, null, parameter, _owner, paramSel));
            }
            BindAspectApplications(method, syntax, bodies);
            var body = BindBlock(syntax.Body!);
            _model.RecordScope(syntax.Location, _scope.Values, _owner, isStaticContext: method.Receiver is null);
            CheckReturns(method, body);
            WarnOnUninitializedReads(body, []);
            bodies.Add(new(method, body));
        }

        BindConstructors(bodies);
        ValidateNativeSymbols();
        CheckInlineCycles(bodies);

        if (_executable && !syntaxDiagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            if (_entry is null)
                Report(primary.Root.Location, "An executable requires one entry method.");
            if (_panic is null)
                Report(primary.Root.Location, "An executable requires one panic handler.");
        }

        foreach (var module in _modules)
            _model.RecordScope(module.Source.Syntax.Root.Location, module.Names, null);

        return new(primary, new(_types, bodies.ToImmutable(),
            [.. _constantDeclarations.Select(item => item.Symbol), .. _localConstants], _entry, _panic)
            { Fields = [.. _fields.Select(item => item.Symbol), .. _staticSignalStorage], Classes = [.. _classes.Select(item => item.Owner).Where(owner => owner.ReferenceType is not null)],
              InterfaceSlotCount = _interfaceSlotCount, NativeMethods = [.. _nativeMethods] },
            [.. syntaxDiagnostics, .. _diagnostics.OrderBy(error => error.Identity.Path, StringComparer.Ordinal)
                .ThenBy(error => error.Location?.Span.Start)])
        { Modules = _graph.Modules, Model = _model.Build() };
    }

    private void CollectModule()
    {
        foreach (var item in _tree.Root.Items)
        {
            bool exported = item is ModifiedDeclarationSyntax;
            var declaration = item is ModifiedDeclarationSyntax modified ? modified.Declaration : item;
            switch (declaration)
            {
                case AggregateSyntax aggregate when aggregate.Keyword.Kind is TokenKind.ClassKeyword or TokenKind.InterfaceKeyword or TokenKind.AllocatorKeyword:
                    DeclareClass(aggregate, exported);
                    break;
                case AggregateSyntax composite when composite.Keyword.Kind is TokenKind.TypeKeyword or TokenKind.LayoutKeyword:
                    DeclareNominal(composite.Name, composite, exported, PrimitiveKind.Composite,
                        composite.Keyword.Kind == TokenKind.LayoutKeyword);
                    break;
                case EnumSyntax enumeration when enumeration.Underlying is not null:
                    DeclareNominal(enumeration.Name, enumeration, exported, PrimitiveKind.Enum, false);
                    break;
                case EnumSyntax error:
                    DeclareError(error, exported);
                    break;
                case AspectSyntax aspect:
                    DeclareAspect(aspect, exported);
                    break;
                case ConstantSyntax constant:
                    var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, exported);
                    if (DeclareModule(symbol, exported))
                        _constantDeclarations.Add(new(symbol, constant, null, _current));
                    break;
                case AssertionSyntax assertion:
                    _assertions.Add((assertion, null, _current));
                    break;
                default:
                    Unsupported(declaration, "This module declaration");
                    break;
            }
        }
    }

    private bool DeclareModule(Symbol symbol, bool exported)
    {
        if (string.IsNullOrEmpty(symbol.Name))
            return false;
        if (IsProtected(symbol.Name))
            Report(symbol.Location, $"'{symbol.Name}' is a protected type or intrinsic name.");
        else if (_module.TryAdd(symbol.Name, symbol))
        {
            if (exported)
                _current.Exports.Add(symbol.Name, symbol);
            return true;
        }
        else
            Report(symbol.Location, $"Duplicate module declaration '{symbol.Name}'.");
        return false;
    }

    private void CollectClass(ClassSymbol owner, AggregateSyntax aggregate)
    {
        foreach (var item in aggregate.Members)
        {
            if (item is AssertionSyntax assertion)
            {
                _assertions.Add((assertion, owner, _current));
                continue;
            }

            if (item is not ModifiedDeclarationSyntax member)
            {
                Unsupported(item, "This class member");
                continue;
            }

            bool visible = member.Modifier.Kind == TokenKind.PublicKeyword;
            if ((owner.ReferenceType is null || owner.IsAllocator) && member.Modifier.Kind == TokenKind.ProtectedKeyword)
                Report(member.Location, "A static class cannot declare protected members.");

            _constantPosition = member.Span.Start;
            switch (member.Declaration)
            {
                case ConstantSyntax:
                    break;
                case FunctionSyntax function:
                    bool instance = owner.ReferenceType is not null && !HasFlag(function.Parameters, "static");
                    var method = CollectMethod(owner, function, visible, instance);
                    method.Accessibility = member.Modifier.Kind;
                    method.IsAbstract = HasFlag(function.Parameters, "abstract");
                    method.IsOverride = HasFlag(function.Parameters, "override");
                    method.IsFinal = HasFlag(function.Parameters, "final");
                    ConfigureNativeMethod(method, function);
                    ValidateMethodContract(method);
                    if (method.Accessor is not null ? AddAccessor(owner, method) : DeclareMember(owner, method))
                        if (function.Body is not null)
                            _methods.Add((method, function, _current));
                    break;
                case ConstructorSyntax constructor when owner.ReferenceType is not null:
                    CollectConstructor(owner, constructor, visible, member.Modifier.Kind);
                    break;
                case SignalSyntax signal:
                    if (owner.ReferenceType is null && HasFlag(signal.Parameters, "static"))
                        Report(signal.Location, "Signals of a static class are implicitly static.");
                    if (owner.ReferenceType is null || HasFlag(signal.Parameters, "static"))
                        CollectSignal(owner, signal, member.Modifier.Kind, isStatic: true);
                    break;
                case FieldSyntax field when owner.ReferenceType is not null && !HasFlag(field.Parameters, "static"):
                    break;
                case FieldSyntax field:
                    var fieldType = field.Type is { } explicitType ? ResolveSlotType(explicitType, HasFlag(field.Parameters, "voidable")) : Error;
                    if (fieldType.Kind is PrimitiveKind.Slice or PrimitiveKind.Binding &&
                        field.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword))
                        Report(field.Location, "An access slot cannot be readonly.");
                    var slot = new StaticFieldSymbol(Text(field.Name), field.Location, fieldType,
                        !field.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword), owner, visible);
                    slot.IsProtected = member.Modifier.Kind == TokenKind.ProtectedKeyword;
                    slot.IsVolatile = field.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword);
                    if (slot.IsVolatile && !IsVolatileStorage(fieldType))
                        Report(field.Location, "This static field type cannot be volatile.");
                    if (DeclareMember(owner, slot))
                        _fields.Add((slot, field, _current));
                    break;
                default:
                    Unsupported(member.Declaration, "This static class member");
                    break;
            }
        }
        if (owner.ReferenceType is not null && owner.Constructor is null)
        {
            if (owner.Base is not null)
                Report(owner.Location, "A derived class requires an explicit constructor.");
            CollectConstructor(owner, null, true, TokenKind.PublicKeyword);
        }
        _constantPosition = null;
    }

    private bool AddAccessor(ClassSymbol owner, MethodSymbol method)
    {
        bool getter = method.Accessor == "get";
        if (getter ? method.Parameters.Length != 0 || method.Result.Kind is PrimitiveKind.Void or PrimitiveKind.Never
                   : method.Parameters.Length != 1 || method.Result != Void)
        {
            Report(method.Location, "Invalid static accessor signature.");
            return false;
        }

        var valueType = getter ? method.Result : method.Parameters[0].Type;
        if (valueType.Kind == PrimitiveKind.Callable)
        {
            Report(method.Location, "Callable-valued properties are outside the C-005 subset.", "VYR2302");
            return false;
        }

        if (!owner.Members.TryGetValue(method.Name, out var existing))
        {
            existing = new PropertySymbol(method.Name, method.Location);
            if (!DeclareMember(owner, existing))
                return false;
        }
        if (existing is not PropertySymbol property || (getter ? property.Getter : property.Setter) is not null)
        {
            Report(method.Location, $"Duplicate member or accessor '{method.Name}'.");
            return false;
        }
        var other = getter ? property.Setter : property.Getter;
        if (other is not null && ((method.Receiver is null) != (other.Receiver is null) ||
            (getter ? Present(method.Result) != Present(other.Parameters[0].Type) : Present(method.Parameters[0].Type) != Present(other.Result))))
            Report(method.Location, "Getter and setter types must match exactly.");
        if (getter)
            property.Getter = method;
        else
            property.Setter = method;
        return true;
    }

    private bool DeclareMember(ClassSymbol owner, Symbol symbol)
    {
        if (symbol.Name is "SIZE" or "ALIGNMENT" or "OBJECT_SIZE" or "OBJECT_ALIGNMENT")
            Report(symbol.Location, $"'{symbol.Name}' is a reserved representation member.");
        else if (owner.Members.TryAdd(symbol.Name, symbol))
            return true;
        else
            Report(symbol.Location, $"Duplicate member '{symbol.Name}'.");
        return false;
    }

    private MethodSymbol CollectMethod(ClassSymbol owner, FunctionSyntax function, bool visible, bool instance)
    {
        bool entry = HasFlag(function.Parameters, "entry");
        bool panic = HasFlag(function.Parameters, "panic");
        if (instance && (entry || panic))
            Report(function.Location, "Entry and panic handlers must be static.");
        if (function.Parameters is { } flags)
        {
            foreach (var flag in flags.Items)
            {
                var name = Text(flag.Name);
                if (name == "static" && owner.ReferenceType is null)
                    Report(flag.Location, "Members of a static class are implicitly static.");
                else if (name == "final" && !instance)
                    Report(flag.Location, "Only an instance method can be final.");
                else if (name is not ("static" or "abstract" or "override" or "final" or "entry" or "panic" or "inline" or "noinline" or "get" or "set" or "failable" or "voidable" or "aspect" or "asm" or "extern" or "native" or "section"))
                    Unsupported(flag, $"Method flag '{name}'");
            }
        }
        var result = ResolveType(function.ReturnType, returnType: true);
        if (HasFlag(function.Parameters, "voidable"))
            result = ResolveVoidableResult(result, function.ReturnType.Location);
        var parameters = ImmutableArray.CreateBuilder<VariableSymbol>();
        foreach (var parameter in function.Arguments)
        {
            var type = parameter.Voidable is null ? ResolveType(parameter.Type, panicInfo: panic) :
                ResolveSlotType(parameter.Type, true);
            parameters.Add(new(Text(parameter.Name!), parameter.Location, type, type.Kind == PrimitiveKind.Slice));
        }
        var method = new MethodSymbol(Text(function.Name), function.Location, owner, result, parameters.ToImmutable(), visible, entry, panic,
            HasFlag(function.Parameters, "inline"), HasFlag(function.Parameters, "noinline"),
            HasFlag(function.Parameters, "get") ? "get" : HasFlag(function.Parameters, "set") ? "set" : null);
        method.FailureType = ResolveFailureType(function.Parameters);
        if (method.FailureType is not null && (result.Kind == PrimitiveKind.Never || entry || panic || method.Accessor is not null))
            Report(function.Location, "This method cannot declare a failable contract.");
        if (instance)
            method.Receiver = new("this", function.Location, owner.ReferenceType!, false);
        if (entry)
        {
            if (_entry is not null)
                Report(function.Location, "Duplicate application entry.");
            else
                _entry = method;
            if (method.Parameters.Length != 0 || result.Name is not ("void" or "i32" or "never"))
                Report(function.Location, "Entry requires zero parameters and a void, i32 or never return.");
        }
        if (panic)
        {
            if (_panic is not null)
                Report(function.Location, "Duplicate panic handler.");
            else
                _panic = method;
            if (method.Parameters.Length != 1 || method.Parameters[0].Type != _types["PanicInfo"] || result != _types["never"])
                Report(function.Location, "Panic handler requires one PanicInfo parameter and a never return.");
        }
        return method;
    }

    private PrimitiveType ResolveType(TypeSyntax syntax, bool returnType = false, bool panicInfo = false)
    {
        if (syntax is CollectionTypeSyntax collection)
            return ResolveCollection(collection, null);
        if (syntax is QualifiedTypeSyntax { Target: CollectionTypeSyntax slice } qualified && Text(slice.Name) == "Slice")
            return ResolveCollection(slice, qualified);
        if (syntax is QualifiedTypeSyntax access)
        {
            var target = ResolveType(access.Target);
            if (!IsBindingTarget(target) || returnType)
            {
                Report(syntax.Location, "This target or signature does not permit an ordinary storage binding.");
                return Error;
            }
            var volatility = access.Volatile is not null;
            if (volatility && !IsVolatileStorage(target))
            {
                Report(syntax.Location, "This binding target cannot be volatile.");
                return Error;
            }
            return _types.Binding(target, access.Mode.Kind == TokenKind.WritableKeyword, volatility);
        }
        if (syntax is CallableTypeSyntax callable)
        {
            var result = ResolveType(callable.ReturnType, returnType: true);
            if (HasFlag(callable.Parameters, "voidable"))
                result = ResolveVoidableResult(result, callable.ReturnType.Location);
            var parameters = callable.Arguments.Select(parameter => ResolveSlotType(parameter.Type, parameter.Voidable is not null)).ToImmutableArray();
            if (result == Error || parameters.Contains(Error))
                return Error;
            var failure = ResolveFailureType(callable.Parameters);
            if (failure is not null && result.Kind == PrimitiveKind.Never)
                Report(callable.Location, "A never callable cannot declare a failable contract.");
            return _types.Callable(result, parameters, failure);
        }
        var type = syntax switch
        {
            PrimitiveTypeSyntax primitive => _types.Find(Text(primitive.Keyword)),
            ReturnMarkerTypeSyntax marker when returnType => _types.Find(Text(marker.Keyword)),
            NamedTypeSyntax { Id: null } named when Text(named.Name) == "MemoryOrder" => _memoryOrder,
            NamedTypeSyntax named when ErrorType(Text(named.Name)) is { } error =>
                RecordNominalType(named.Name, error, named.Id is null ? error.Type : error.ErrorIdentifier!.Type),
            NamedTypeSyntax { Id: null } named => _types.Find(Text(named.Name)) ??
                (_module.GetValueOrDefault(Text(named.Name)) is NominalTypeSymbol nominal ? RecordNominalType(named.Name, nominal, nominal.Type) :
                _module.GetValueOrDefault(Text(named.Name)) is ClassSymbol cls && cls.ReferenceType is { } refType ? RecordNominalType(named.Name, cls, refType) : null),
            _ => null,
        };
        if (type is not null && (type.Kind != PrimitiveKind.PanicInfo || panicInfo))
            return type;
        Unsupported(syntax, "This type");
        return Error;

        PrimitiveType RecordNominalType(SyntaxToken token, Symbol symbol, PrimitiveType resolved)
        {
            if (!token.IsMissing)
                _model.RecordReference(symbol, new SourceLocation(_tree.Source, token.Span));
            return resolved;
        }
    }

    private PrimitiveType? ResolveFailureType(DefinitionListSyntax? flags)
    {
        var flag = flags?.Items.FirstOrDefault(item => Text(item.Name) == "failable");
        if (flag is null)
            return null;
        if (flag.Value is NamedTypeSyntax { Id: null } type && ErrorType(Text(type.Name)) is { } error)
        {
            if (!type.Name.IsMissing)
                _model.RecordReference(error, new SourceLocation(_tree.Source, type.Name.Span));
            return error.Type;
        }
        Report(flag.Location, "A failable contract requires one complete error type.");
        return null;
    }

    private void BindConstant(ConstantSymbol symbol, ConstantSyntax syntax)
    {
        if (syntax.Value is null && syntax.Parameters?.Items is [var external] &&
            Text(external.Name) == "extern" &&
            external.Value is LiteralSyntax { Token.DecodedText: { } name } && IsBoundaryName(name) &&
            syntax.Type is { } addressType && ResolveType(addressType) == _types["address"])
        {
            symbol.ResolvedType = _types["address"];
            symbol.Value = new(symbol.ResolvedType, 0, Address: new(name, true, 0));
            return;
        }
        if (syntax.Value is null || syntax.Parameters is not null)
        {
            Unsupported(syntax, "This constant declaration");
            return;
        }
        var expected = syntax.Type is null ? null : ResolveType(syntax.Type);
        symbol.ResolvedType = expected;
        int errors = _diagnostics.Count;
        var value = BindExpression(syntax.Value, expected);
        if (expected is null && value.Type.Kind is PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice)
            Report(syntax.Location, "A collection declaration requires an explicit type.");
        if (value.Type.Kind is PrimitiveKind.Slice or PrimitiveKind.Binding)
            Report(syntax.Location, "A slice descriptor cannot be a constant.");
        symbol.ResolvedType = value.Type;
        symbol.Value = value.Constant;
        if (value.Constant is null && _diagnostics.Count == errors)
            Report(syntax.Value.Location, "A constant initializer must be a fully evaluable expression.");
    }

    private void BindAssertion(AssertionSyntax syntax)
    {
        int errors = _diagnostics.Count;
        var condition = BindExpression(syntax.Condition, Boolean);
        if (_diagnostics.Count != errors)
            return;
        if (condition.Constant is not { } value)
            Report(syntax.Condition.Location, "A static assertion must be fully evaluable.");
        else if (!value.Boolean)
            Report(syntax.Location, syntax.Message?.DecodedText is { } message ? $"Static assertion failed: {message}" : "Static assertion failed.");
    }

    private BoundBlock BindBlock(BlockSyntax syntax)
    {
        var previous = _scope;
        _scope = new(previous);
        _rawMappings.Clear();
        try
        {
            var statements = ImmutableArray.CreateBuilder<BoundStatement>();
            foreach (var statement in syntax.Statements)
            {
                _cancellation.ThrowIfCancellationRequested();
                statements.Add(BindStatement(statement));
            }
            _model.RecordScope(syntax.Location, _scope.Values, _owner, isStaticContext: _method?.Receiver is null);
            return new(syntax.Location, statements.ToImmutable());
        }
        finally { _scope = previous; }
    }

    private BoundStatement BindStatement(SyntaxNode syntax)
    {
        if (++_depth > 220)
        {
            _depth--;
            Report(syntax.Location, "Statement exceeds the C-004 binding depth limit.");
            return new BoundCompileTimeStatement(syntax.Location);
        }
        try { return BindStatementCore(syntax); }
        finally
        {
            if (syntax is BlockSyntax or IfSyntax or WhileSyntax or ForSyntax or SwitchSyntax or IterationSyntax)
                _rawMappings.Clear();
            _depth--;
        }
    }

    private BoundStatement BindStatementCore(SyntaxNode syntax)
    {
        if (syntax is BlockSyntax or IfSyntax or WhileSyntax or ForSyntax or SwitchSyntax or IterationSyntax or
            TransferSyntax or ReleaseSyntax)
            _rawMappings.Clear();
        switch (syntax)
        {
            case BlockSyntax block:
                return BindBlock(block);
            case VariableSyntax variable:
                return BindVariable(variable);
            case InlineAssemblySyntax assembly:
                return BindInlineAssembly(assembly);
            case DeferSyntax defer:
                if (defer.Action is ReleaseSyntax deferredRelease)
                    return new BoundDefer(defer.Location, BindRelease(deferredRelease));
                var deferredCall = BindExpression(((ExpressionStatementSyntax)defer.Action).Expression);
                if (deferredCall.Type.Kind == PrimitiveKind.Never || deferredCall switch
                {
                    BoundCall call => !EligibleDeferredMethod(call.Method),
                    BoundObjectCall call => !EligibleDeferredMethod(call.Method),
                    BoundIndirectCall => false,
                    _ => true,
                })
                {
                    Report(defer.Location, "defer requires a non-failable ordinary invocation returning a type other than never, or a release.");
                    return new BoundCompileTimeStatement(defer.Location);
                }
                return new BoundDefer(defer.Location, new BoundExpressionStatement(defer.Location, deferredCall));
            case ReleaseSyntax release:
                return BindRelease(release);
            case TransferSyntax { Keyword.Kind: TokenKind.FailKeyword } fail:
                if (_method?.FailureType is not { } failure || fail.Value is null || _iterations != 0)
                {
                    Report(fail.Location, "fail requires an enclosing failable contract and an error value.");
                    return new BoundCompileTimeStatement(fail.Location);
                }
                return new BoundFail(fail.Location, BindExpression(fail.Value, failure));
            case TransferSyntax { Keyword.Kind: TokenKind.YieldKeyword } yield:
                if (_inAspectHook && _handlerDepth == 0 && _iterations == 0 && _method is { Result.Kind: not PrimitiveKind.Void } hook &&
                    yield.Value is { } state)
                    return new BoundReturn(yield.Location, BindExpression(state, hook.Result));
                if (_failureYieldType is null || yield.Value is null)
                {
                    Report(yield.Location, "yield requires a value-producing failure handler.");
                    return new BoundCompileTimeStatement(yield.Location);
                }
                RequireExplicitSliceAccess(yield.Value, _failureYieldType);
                return new BoundYield(yield.Location, BindExpression(yield.Value, _failureYieldType));
            case ConstantSyntax constant:
                var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, false);
                BindConstant(symbol, constant);
                DeclareLocal(symbol, constant.Name.IsMissing ? null : new SourceLocation(_tree.Source, constant.Name.Span));
                _localConstants.Add(symbol);
                break;
            case AssertionSyntax assertion:
                BindAssertion(assertion);
                break;
            case AssignmentSyntax assignment:
                var target = Unwrap(assignment.Target);
                if (target is NameSyntax name && _scope.Find(Text(name.Name)) is VariableSymbol slot)
                {
                    if (!name.Name.IsMissing)
                        _model.RecordReference(slot, new SourceLocation(_tree.Source, name.Name.Span));
                    return BindSlotAssignment(assignment, slot);
                }
                if (target is MemberSyntax member && Unwrap(member.Receiver) is NameSyntax qualifier &&
                    _module.GetValueOrDefault(Text(qualifier.Name)) is ClassSymbol owner)
                {
                    if (!qualifier.Name.IsMissing)
                        _model.RecordReference(owner, new SourceLocation(_tree.Source, qualifier.Name.Span));
                    var selected = FindMember(owner, Text(member.Name), member.Location, report: true);
                    if (selected is not null && !member.Name.IsMissing)
                        _model.RecordReference(selected, new SourceLocation(_tree.Source, member.Name.Span));
                    if (selected is StaticFieldSymbol field)
                        return BindSlotAssignment(assignment, field);
                    if (selected is PropertySymbol property && VisibleAccessor(property.Setter) is { Receiver: null } setter)
                    {
                        RequireExplicitSliceAccess(assignment.Value, setter.Parameters[0].Type);
                        var value = BindExpression(assignment.Value, setter.Parameters[0].Type);
                        return new BoundExpressionStatement(assignment.Location, new BoundCall(assignment.Location, setter, [value]));
                    }
                    Report(target.Location, "Assignment requires a mutable variable or an accessible setter.");
                    BindExpression(assignment.Value);
                    break;
                }
                if (target is MemberSyntax superMember && IsSuper(superMember.Receiver))
                    return BindSuperAssignment(assignment, superMember);
                if (target is MemberSyntax instanceMember && TryBindInstanceAssignment(assignment, instanceMember) is { } instanceAssignment)
                    return instanceAssignment;
                if (target is MemberSyntax or SelectionSyntax || target is MappingSyntax && assignment.Target is ParenthesizedSyntax)
                {
                    var destination = BindExpression(target, storagePath: true);
                    if (destination is BoundCompositeField fieldDestination && !fieldDestination.VolatilePath)
                    {
                        var path = GetStoragePath(destination);
                        if (!path.Addressable || (path.Readonly || destination.Type.ContainsReadonly) && !HasConstructorAuthority(destination))
                            Report(target.Location, "Assignment requires a mutable stored field without readonly constituents.");
                        ValidateStorageOperation(destination);
                        return new BoundAssignField(assignment.Location, fieldDestination, BindExpression(assignment.Value, destination.Type));
                    }
                    return BindStorageWrite(assignment, destination);
                }
                Report(target.Location, "Assignment requires a mutable variable or an accessible setter.");
                BindExpression(assignment.Value);
                break;
            case ConstructSyntax construct:
                return BindEmbeddedConstruction(construct);
            case IterationSyntax iteration:
                return BindIteration(iteration);
            case TransferSyntax { Keyword.Kind: TokenKind.ReturnKeyword } transfer when _iterations != 0:
                if (transfer.Value is not MarkerSyntax { Token.Kind: TokenKind.VoidKeyword })
                    Report(transfer.Location, "Only return void may advance a forEach iteration.");
                return new BoundNextElement(transfer.Location);
            case TransferSyntax { Keyword.Kind: TokenKind.ReturnKeyword } transfer:
                if (_inAspectHook)
                {
                    Report(transfer.Location, "An aspect hook cannot return directly.");
                    return new BoundCompileTimeStatement(transfer.Location);
                }
                if (transfer.Value is { } returned and not MarkerSyntax)
                    RequireExplicitSliceAccess(returned, Present(_method!.Result));
                var actual = transfer.Value is null ||
                    transfer.Value is MarkerSyntax { Token.Kind: TokenKind.VoidKeyword } && _method!.Result.PresentType is null
                    ? null : BindExpression(transfer.Value, _method!.Result, returning: true);
                if (actual is BoundNewObject { Acquisition: null, Persistent: false })
                    _diagnostics.Add(new("VYR2311", DiagnosticSeverity.Warning, DiagnosticCategory.Semantic,
                        "Returning this locally constructed object does not extend its lifetime.", _tree.Source.Identity, actual.Location));
                if (actual is null && _method!.Result.Kind is not (PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.Error))
                    Report(transfer.Location, "A value-returning method requires a return value.");
                return new BoundReturn(transfer.Location, actual);
            case TransferSyntax { Keyword.Kind: TokenKind.DiscardKeyword, Value: { } value } discard:
                var previousDiscard = _discardedOperand;
                _discardedOperand = Unwrap(value);
                var discarded = BindExpression(value);
                _discardedOperand = previousDiscard;
                if (discarded.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never)
                    Report(discard.Location, "Discard requires a value.");
                return new BoundExpressionStatement(discard.Location, discarded);
            case ExpressionStatementSyntax statement:
                var expression = BindExpression(statement.Expression);
                if (expression.Type.Kind is not (PrimitiveKind.Error or PrimitiveKind.Void or PrimitiveKind.Never))
                    Report(statement.Location, "A value-producing invocation must be consumed or discarded.");
                return new BoundExpressionStatement(statement.Location, expression);
            case IfSyntax conditional:
                return new BoundIf(conditional.Location, BindExpression(conditional.Condition, Boolean),
                    BindBlock(conditional.Then), conditional.Else is { } alternative ? BindStatement(alternative) : null);
            case WhileSyntax loop:
                var condition = WithoutLocalConstruction(() => BindExpression(loop.Condition, Boolean));
                return new BoundWhile(loop.Location, condition, BindLoopBody(loop.Body));
            case ForSyntax loop:
                return BindFor(loop);
            case SwitchSyntax selection:
                return BindSwitch(selection);
            case TransferSyntax { Keyword.Kind: TokenKind.BreakKeyword or TokenKind.ContinueKeyword } transfer:
                if (_loops == 0)
                    Report(transfer.Location, "Break and continue require an enclosing loop body.");
                return new BoundLoopTransfer(transfer.Location, transfer.Keyword.Kind == TokenKind.ContinueKeyword);
            default:
                Unsupported(syntax, "This statement");
                break;
        }
        return new BoundCompileTimeStatement(syntax.Location);
    }

    private static bool EligibleDeferredMethod(MethodSymbol method) =>
        method.FailureType is null && !method.IsConstructor && method.Accessor is null;

    // Track definitely unwritten slots. Intersect facts at joins and discard
    // them after loops; a possible UB read never makes code invalid.
    private bool WarnOnUninitializedReads(BoundStatement statement, HashSet<VariableSymbol> unwritten)
    {
        switch (statement)
        {
            case BoundBlock block:
                return block.Statements.All(child => WarnOnUninitializedReads(child, unwritten));
            case BoundLocal { Initializer: null } declaration:
                unwritten.Add(declaration.Variable);
                break;
            case BoundLocal { Initializer: { } initializer }:
                Visit(initializer);
                break;
            case BoundWriteStorage storageWrite:
                Visit(storageWrite.Value);
                if (RootSlot(storageWrite.Target) is { } storage)
                    unwritten.Remove(storage);
                break;
            case BoundAssignElement elementAssignment:
                Visit(elementAssignment.Target.Index);
                Visit(elementAssignment.Value);
                if (RootSlot(elementAssignment.Target) is { } writtenElement)
                    unwritten.Remove(writtenElement);
                break;
            case BoundIteration iteration:
                Visit(iteration.Receiver);
                WarnOnUninitializedReads(iteration.Body, new HashSet<VariableSymbol>(unwritten));
                unwritten.Clear();
                break;
            case BoundNextElement:
                return false;
            case BoundAssignField fieldAssignment:
                Visit(fieldAssignment.Value);
                // A partial write invalidates the simple wholly-unwritten fact.
                // Per-field definite initialization is a separate analysis.
                if (RootSlot(fieldAssignment.Target) is { } written)
                    unwritten.Remove(written);
                break;
            case BoundAssign assignment:
                Visit(assignment.Value);
                unwritten.Remove(assignment.Variable);
                break;
            case BoundReturn ret:
                if (ret.Value is not null)
                    Visit(ret.Value);
                return false;
            case BoundInlineAssembly assembly:
                foreach (var operand in assembly.Operands)
                    if (operand.Mode != "output")
                        Visit(operand.Value);
                foreach (var operand in assembly.Operands)
                    if (operand.Mode != "input" && RootSlot(operand.Value) is { } destination)
                        unwritten.Remove(destination);
                break;
            case BoundDefer deferred:
                return WarnOnUninitializedReads(deferred.Action, unwritten);
            case BoundRelease release:
                Visit(release.Target);
                if (release.Provider.Receiver is { } provider)
                    Visit(provider);
                break;
            case BoundExpressionStatement expression:
                Visit(expression.Expression);
                return expression.Expression.Type.Kind != PrimitiveKind.Never;
            case BoundIf conditional:
                Visit(conditional.Condition);
                if (conditional.Condition.Constant is { } choice)
                    return choice.Boolean ? WarnOnUninitializedReads(conditional.Then, unwritten) :
                        conditional.Else is null || WarnOnUninitializedReads(conditional.Else, unwritten);

                var then = new HashSet<VariableSymbol>(unwritten);
                bool thenContinues = WarnOnUninitializedReads(conditional.Then, then);
                bool elseContinues = conditional.Else is null || WarnOnUninitializedReads(conditional.Else, unwritten);
                if (thenContinues && elseContinues)
                    unwritten.IntersectWith(then);
                else if (thenContinues)
                {
                    unwritten.Clear();
                    unwritten.UnionWith(then);
                }
                return thenContinues || elseContinues;
            case BoundLoopTransfer:
                return false;
            case BoundFor loop:
                WarnOnUninitializedReads(loop.Initializer, unwritten);
                Visit(loop.Condition);
                if (loop.Condition.Constant is not { Boolean: false })
                {
                    WarnOnUninitializedReads(loop.Body, new HashSet<VariableSymbol>(unwritten));
                    unwritten.Clear();
                }
                return AnalyzeFlow(loop).HasFlag(Flow.Next);
            case BoundSwitch selection:
                Visit(selection.Value);
                for (int index = 0; index < selection.Arms.Length; index++)
                    if (selection.KnownArm is null || selection.KnownArm == index)
                        WarnOnUninitializedReads(selection.Arms[index].Body, new HashSet<VariableSymbol>(unwritten));
                unwritten.Clear();
                return AnalyzeFlow(selection).HasFlag(Flow.Next);
            case BoundWhile loop:
                Visit(loop.Condition);
                if (loop.Condition.Constant is not { Boolean: false })
                {
                    WarnOnUninitializedReads(loop.Body, new HashSet<VariableSymbol>(unwritten));
                    unwritten.Clear();
                }
                return AnalyzeFlow(loop).HasFlag(Flow.Next);
        }
        return true;

        static VariableSymbol? RootSlot(BoundExpression expression) => expression switch
        {
            BoundRead read => read.Variable,
            BoundCompositeField field => RootSlot(field.Receiver),
            BoundCollectionIndex index when index.Receiver.Type.Kind != PrimitiveKind.Slice => RootSlot(index.Receiver),
            _ => null,
        };

        void Visit(BoundExpression expression)
        {
            switch (expression)
            {
                case BoundRead read when unwritten.Contains(read.Variable):
                    _diagnostics.Add(new("VYR2310", DiagnosticSeverity.Warning, DiagnosticCategory.Semantic,
                        $"'{read.Variable.Name}' is read before initialization on this path.", read.Location.Source.Identity, read.Location));
                    break;
                case BoundCompositeField field: Visit(field.Receiver); break;
                case BoundCollectionIndex index: Visit(index.Receiver); Visit(index.Index); break;
                case BoundStringLength length: Visit(length.Receiver); break;
                case BoundDereference access: Visit(access.Reference); break;
                case BoundReference reference when reference.Type.WritableAccess:
                    if (RootSlot(reference.Target) is { } aliased) unwritten.Remove(aliased);
                    break;
                case BoundCollectionAddress address:
                    if (RootSlot(address.Receiver) is { } exposed) unwritten.Remove(exposed);
                    break;
                case BoundMappedReference mapping: Visit(mapping.Address); break;
                case BoundMappedSlice mapping: Visit(mapping.Address); Visit(mapping.Count); break;
                case BoundSliceProperty property: Visit(property.Receiver); break;
                case BoundSliceAddress address: Visit(address.Receiver); break;
                case BoundSlice slice:
                    if (slice.Source.Type.Kind != PrimitiveKind.Array) Visit(slice.Source);
                    if (slice.Start is { } start) Visit(start);
                    if (slice.End is { } end) Visit(end);
                    break;
                case BoundArrayLiteral array:
                    foreach (var element in array.Elements) Visit(element);
                    break;
                case BoundStringCopy copy: Visit(copy.Source); break;
                case BoundStringOperation operation: Visit(operation.Receiver); Visit(operation.Other); break;
                case BoundFill fill:
                    Visit(fill.Value);
                    if (fill.Receiver.Type.Kind == PrimitiveKind.Slice) Visit(fill.Receiver);
                    else if (RootSlot(fill.Receiver) is { } filled) unwritten.Remove(filled);
                    break;
                case BoundCompositeLiteral literal:
                    foreach (var initializer in literal.Initializers) Visit(initializer.Value);
                    break;
                case BoundUnary unary: Visit(unary.Operand); break;
                case BoundConversion conversion: Visit(conversion.Operand); break;
                case BoundPanicField field: Visit(field.Receiver); break;
                case BoundObjectField field: Visit(field.Receiver); break;
                case BoundObjectCall call:
                    Visit(call.Receiver);
                    foreach (var argument in call.Arguments) Visit(argument);
                    break;
                case BoundNewObject creation:
                    foreach (var argument in creation.Arguments) Visit(argument);
                    break;
                case BoundBinary binary:
                    Visit(binary.Left);
                    if (!(binary.Operator == TokenKind.AmpersandAmpersand && binary.Left.Constant is { Boolean: false }) &&
                        !(binary.Operator == TokenKind.PipePipe && binary.Left.Constant is { Boolean: true }))
                        Visit(binary.Right);
                    break;
                case BoundConditional conditional:
                    Visit(conditional.Condition);
                    if (conditional.Condition.Constant is not { Boolean: false })
                        Visit(conditional.WhenTrue);
                    if (conditional.Condition.Constant is not { Boolean: true })
                        Visit(conditional.WhenFalse);
                    break;
                case BoundCanCast test: Visit(test.Operand); break;
                case BoundFma fma:
                    foreach (var argument in fma.Arguments) Visit(argument);
                    break;
                case BoundAtomic atomic:
                    if (atomic.Storage is { } storage && atomic.Operation != "store")
                        Visit(storage);
                    foreach (var operand in atomic.Operands)
                        Visit(operand);
                    if (atomic.Operation == "store" && atomic.Storage is { } assigned &&
                        RootSlot(assigned) is { } atomicDestination)
                        unwritten.Remove(atomicDestination);
                    break;
                case BoundIndirectCall indirect:
                    Visit(indirect.Callee);
                    foreach (var argument in indirect.Arguments) Visit(argument);
                    break;
                case BoundCall call:
                    foreach (var argument in call.Arguments)
                        Visit(argument);
                    break;
            }
        }
    }

    private void DeclareLocal(Symbol symbol, SourceLocation? selectionLocation = null)
    {
        if (_aspectLexicalNames?.Contains(symbol.Name) == true)
        {
            Report(symbol.Location, $"'{symbol.Name}' cannot shadow an aspect parameter or constant.");
            return;
        }

        if (IsProtected(symbol.Name) || _module.GetValueOrDefault(symbol.Name) is ClassSymbol or NominalTypeSymbol)
            Report(symbol.Location, $"'{symbol.Name}' is a protected or accessible type qualifier.");
        else if (_scope.Find(symbol.Name) is not null || _module.GetValueOrDefault(symbol.Name) is ConstantSymbol)
            Report(symbol.Location, $"Duplicate or shadowing declaration '{symbol.Name}'.");
        else
        {
            _scope.Values.Add(symbol.Name, symbol);
            if (symbol is VariableSymbol variable && _model.Lookup(variable) is null)
                _model.RecordDeclaration(variable, new(
                    variable.Name, SemanticSymbolKind.Variable, variable.Type.Name,
                    variable.Location, _owner?.Name, null, false, variable.Type == Error,
                    null, null, variable, _owner, selectionLocation,
                    IsReadonly: !variable.IsMutable, IsVolatile: variable.IsVolatile));
            else if (symbol is ConstantSymbol constant && _model.Lookup(constant) is null)
                _model.RecordDeclaration(constant, new(
                    constant.Name, SemanticSymbolKind.Constant, constant.ResolvedType?.Name,
                    constant.Location, _owner?.Name, null, true, constant.ResolvedType == Error,
                    null, null, constant, _owner, selectionLocation,
                    IsReadonly: true));
        }
    }

    private void RecordSemanticModelDeclarations()
    {
        foreach (var module in _modules)
        {
            foreach (var item in module.Source.Syntax.Root.Items)
            {
                var declaration = item is ModifiedDeclarationSyntax modified ? modified.Declaration : item;
                var doc = item is ModifiedDeclarationSyntax mod
                    ? SemanticModelBuilder.ExtractDocComment(module.Source.Syntax.Source, mod.Modifier)
                    : ExtractDocCommentAt(module.Source.Syntax, declaration.Location.Span.Start);
                switch (declaration)
                {
                    case AggregateSyntax aggregate when aggregate.Keyword.Kind is TokenKind.ClassKeyword or TokenKind.InterfaceKeyword or TokenKind.AllocatorKeyword:
                        if (module.Names.GetValueOrDefault(module.Source.Syntax.Source.Slice(aggregate.Name.Span).ToString()) is ClassSymbol classSymbol)
                        {
                            var kind = classSymbol.IsInterface ? SemanticSymbolKind.Interface
                                : classSymbol.IsAllocator ? SemanticSymbolKind.Allocator : SemanticSymbolKind.Class;
                            var sel = new SourceLocation(module.Source.Syntax.Source, aggregate.Name.Span);
                            _model.RecordDeclaration(classSymbol, new(
                                classSymbol.Name, kind, classSymbol.ReferenceType?.Name, classSymbol.Location,
                                null, item is ModifiedDeclarationSyntax ? "public" : "private",
                                classSymbol.ReferenceType is null, false, null, doc, classSymbol, SelectionLocation: sel));
                            RecordClassMembers(classSymbol, aggregate, module.Source.Syntax.Source);
                        }
                        break;
                    case AggregateSyntax composite when composite.Keyword.Kind is TokenKind.TypeKeyword or TokenKind.LayoutKeyword:
                        if (module.Names.GetValueOrDefault(module.Source.Syntax.Source.Slice(composite.Name.Span).ToString()) is NominalTypeSymbol compositeSymbol)
                        {
                            var kind = composite.Keyword.Kind == TokenKind.LayoutKeyword ? SemanticSymbolKind.Layout : SemanticSymbolKind.Type;
                            var sel = new SourceLocation(module.Source.Syntax.Source, composite.Name.Span);
                            _model.RecordDeclaration(compositeSymbol, new(
                                compositeSymbol.Name, kind, compositeSymbol.Type.Name, compositeSymbol.Location,
                                null, item is ModifiedDeclarationSyntax ? "public" : "private",
                                true, false, null, doc, compositeSymbol, SelectionLocation: sel));
                            RecordNominalMembers(compositeSymbol, composite, module.Source.Syntax.Source);
                        }
                        break;
                    case EnumSyntax enumeration:
                        if (module.Names.GetValueOrDefault(module.Source.Syntax.Source.Slice(enumeration.Name.Span).ToString()) is NominalTypeSymbol enumSymbol)
                        {
                            var kind = enumeration.Underlying is null ? SemanticSymbolKind.Error : SemanticSymbolKind.Enum;
                            var sel = new SourceLocation(module.Source.Syntax.Source, enumeration.Name.Span);
                            _model.RecordDeclaration(enumSymbol, new(
                                enumSymbol.Name, kind, enumSymbol.Type.Name, enumSymbol.Location,
                                null, item is ModifiedDeclarationSyntax ? "public" : "private",
                                true, false, null, doc, enumSymbol, SelectionLocation: sel));
                        }
                        break;
                    case AspectSyntax aspect:
                        if (module.Names.GetValueOrDefault(module.Source.Syntax.Source.Slice(aspect.Name.Span).ToString()) is AspectSymbol aspectSymbol)
                        {
                            var sel = new SourceLocation(module.Source.Syntax.Source, aspect.Name.Span);
                            _model.RecordDeclaration(aspectSymbol, new(
                                aspectSymbol.Name, SemanticSymbolKind.Aspect, null, aspectSymbol.Location,
                                null, item is ModifiedDeclarationSyntax ? "public" : "private",
                                true, false, null, doc, aspectSymbol, SelectionLocation: sel));
                        }
                        break;
                    case ConstantSyntax constant:
                        if (module.Names.GetValueOrDefault(module.Source.Syntax.Source.Slice(constant.Name.Span).ToString()) is ConstantSymbol constantSymbol)
                        {
                            var sel = new SourceLocation(module.Source.Syntax.Source, constant.Name.Span);
                            _model.RecordDeclaration(constantSymbol, new(
                                constantSymbol.Name, SemanticSymbolKind.Constant, constantSymbol.ResolvedType?.Name, constantSymbol.Location,
                                null, constantSymbol.IsPublic ? "public" : "private",
                                true, constantSymbol.ResolvedType == Error, null, doc, constantSymbol, SelectionLocation: sel));
                        }
                        break;
                }
            }
        }
    }

    private void RecordNominalMembers(NominalTypeSymbol owner, AggregateSyntax aggregate, SourceText source)
    {
        var memberDocs = new Dictionary<string, string?>(StringComparer.Ordinal);
        var memberSelections = new Dictionary<string, SourceLocation>(StringComparer.Ordinal);
        foreach (var item in aggregate.Members)
        {
            var decl = item is ModifiedDeclarationSyntax modified ? modified.Declaration : item;
            if (decl is FieldSyntax f && !f.Name.IsMissing)
            {
                string fieldName = source.Slice(f.Name.Span).ToString();
                memberSelections[fieldName] = new SourceLocation(source, f.Name.Span);
                var doc = item is ModifiedDeclarationSyntax mod
                    ? SemanticModelBuilder.ExtractDocComment(source, mod.Modifier)
                    : f.Qualifiers.Length > 0
                        ? SemanticModelBuilder.ExtractDocComment(source, f.Qualifiers[0])
                        : SemanticModelBuilder.ExtractDocComment(source, f.Name);
                if (doc is not null)
                    memberDocs[fieldName] = doc;
            }
        }

        foreach (var field in owner.Fields)
        {
            var doc = memberDocs.GetValueOrDefault(field.Name);
            SourceLocation? sel = memberSelections.TryGetValue(field.Name, out var s) ? s : null;
            _model.RecordDeclaration(field, new(
                field.Name, SemanticSymbolKind.Field, field.Type.Name, field.Location,
                owner.Name, "public", false, field.Type == Error,
                null, doc, field, owner, sel,
                IsReadonly: field.IsReadonly, IsVolatile: field.IsVolatile));
        }
    }

    private void RecordClassMembers(ClassSymbol owner, AggregateSyntax aggregate, SourceText source)
    {
        var memberDocs = new Dictionary<string, string?>(StringComparer.Ordinal);
        var memberSelections = new Dictionary<string, SourceLocation>(StringComparer.Ordinal);
        foreach (var item in aggregate.Members)
        {
            var decl = item is ModifiedDeclarationSyntax modified ? modified.Declaration : item;
            var doc = item is ModifiedDeclarationSyntax mod
                ? SemanticModelBuilder.ExtractDocComment(source, mod.Modifier)
                : null;
            var (memberName, nameToken) = decl switch
            {
                FunctionSyntax fn => (source.Slice(fn.Name.Span).ToString(), (SyntaxToken?)fn.Name),
                FieldSyntax f => (source.Slice(f.Name.Span).ToString(), (SyntaxToken?)f.Name),
                ConstantSyntax c => (source.Slice(c.Name.Span).ToString(), (SyntaxToken?)c.Name),
                SignalSyntax s => (source.Slice(s.Name.Span).ToString(), (SyntaxToken?)s.Name),
                _ => (null, null),
            };
            if (memberName is not null)
            {
                if (doc is not null)
                    memberDocs[memberName] = doc;
                if (nameToken is { IsMissing: false } nt)
                    memberSelections[memberName] = new SourceLocation(source, nt.Span);
            }
        }

        if (owner.Constructor is { } ctor)
        {
            var ctorSig = new SemanticSignature(
                owner.Name,
                [.. ctor.Parameters.Select(p => new SemanticParameterInfo(p.Name, p.Type.Name, p.Type.PresentType is not null))],
                true,
                false,
                ctor.FailureType?.Name);
            _model.RecordDeclaration(ctor, new(
                owner.Name, SemanticSymbolKind.Constructor, owner.Name, ctor.Location,
                owner.Name, AccessibilityName(ctor.Accessibility), true, false, ctorSig, null, ctor, owner));
        }

        foreach (var member in owner.Members.Values)
        {
            var doc = memberDocs.GetValueOrDefault(member.Name);
            SourceLocation? sel = memberSelections.TryGetValue(member.Name, out var s) ? s : null;
            switch (member)
            {
                case MethodSymbol method:
                    var sig = new SemanticSignature(
                        method.Result.Name,
                        [.. method.Parameters.Select(p => new SemanticParameterInfo(p.Name, p.Type.Name, p.Type.PresentType is not null))],
                        method.Receiver is null,
                        method.Result.Name.StartsWith("voidable ", StringComparison.Ordinal),
                        method.FailureType?.Name);
                    _model.RecordDeclaration(method, new(
                        method.Name, SemanticSymbolKind.Method, method.Result.Name, method.Location,
                        owner.Name, AccessibilityName(method.Accessibility), method.Receiver is null,
                        method.Result == Error, sig, doc, method, owner, sel));
                    break;
                case StaticFieldSymbol field:
                    _model.RecordDeclaration(field, new(
                        field.Name, SemanticSymbolKind.Field, field.Type.Name, field.Location,
                        owner.Name, field.IsPublic ? "public" : field.IsProtected ? "protected" : "private",
                        true, field.Type == Error, null, doc, field, owner, sel));
                    break;
                case InstanceFieldSymbol field:
                    _model.RecordDeclaration(field, new(
                        field.Name, SemanticSymbolKind.Field, field.Field.Type.Name, field.Location,
                        owner.Name, AccessibilityName(field.Access), false, field.Field.Type == Error,
                        null, doc, field, owner, sel));
                    break;
                case PropertySymbol property:
                    var propType = property.Getter?.Result ?? property.Setter?.Parameters.FirstOrDefault()?.Type;
                    var access = property.Getter?.Accessibility ?? property.Setter?.Accessibility ?? TokenKind.PublicKeyword;
                    _model.RecordDeclaration(property, new(
                        property.Name, SemanticSymbolKind.Property, propType?.Name, property.Location,
                        owner.Name, AccessibilityName(access), (property.Getter ?? property.Setter)?.Receiver is null,
                        propType == Error, null, doc, property, owner, sel));
                    break;
                case SignalSymbol signal:
                    _model.RecordDeclaration(signal, new(
                        signal.Name, SemanticSymbolKind.Signal, null, signal.Location,
                        owner.Name, AccessibilityName(signal.Accessibility), signal.StaticStorage is not null,
                        false, null, doc, signal, owner, sel));
                    break;
                case ConstantSymbol constant:
                    _model.RecordDeclaration(constant, new(
                        constant.Name, SemanticSymbolKind.Constant, constant.ResolvedType?.Name, constant.Location,
                        owner.Name, constant.IsPublic ? "public" : constant.IsProtected ? "protected" : "private",
                        true, constant.ResolvedType == Error, null, doc, constant, owner, sel));
                    break;
            }
        }
    }

    private static string AccessibilityName(TokenKind modifier) => modifier switch
    {
        TokenKind.PublicKeyword => "public",
        TokenKind.ProtectedKeyword => "protected",
        _ => "private",
    };

    private static string? ExtractDocCommentAt(SyntaxTree tree, int startOffset)
    {
        foreach (var token in tree.Tokens)
        {
            if (token.Span.Start >= startOffset)
                return SemanticModelBuilder.ExtractDocComment(tree.Source, token);
        }
        return null;
    }

    private bool IsProtected(string name) => _types.Find(name) is not null || name is
        "Array" or "Slice" or "String" or "Storage" or "Panic" or "Memory" or "Atomic" or "MemoryOrder" or "AllocationError" or "SignalError";

    private string Text(SyntaxToken token) => _tree.Source.Slice(token.Span).ToString();
    private bool HasFlag(DefinitionListSyntax? list, string name) => list?.Items.Any(item => Text(item.Name) == name) == true;

    private void Unsupported(SyntaxNode syntax, string feature) =>
        Report(syntax.Location, $"{feature} is outside the C-004 subset.", "VYR2302");

    private void Report(SourceLocation location, string message, string code = "VYR2301") =>
        _diagnostics.Add(new(code, DiagnosticSeverity.Error, DiagnosticCategory.Semantic, message, location.Source.Identity, location));

    private sealed class Scope(Scope? parent)
    {
        internal Dictionary<string, Symbol> Values { get; } = new(StringComparer.Ordinal);
        internal Symbol? Find(string name) => Values.GetValueOrDefault(name) ?? parent?.Find(name);
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax syntax)
    {
        while (syntax is ParenthesizedSyntax grouped)
            syntax = grouped.Expression;
        return syntax;
    }
}
