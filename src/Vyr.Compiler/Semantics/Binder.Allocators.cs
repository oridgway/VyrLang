// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private readonly PrimitiveType _allocationError;
    private PrimitiveType? _failureYieldType;
    private ExpressionSyntax? _discardedOperand;
    private MappingSyntax? _replacement;

    private PrimitiveType CreateBuiltinError(string name, string[] names)
    {
        var source = SourceText.Decode([]).Source!;
        var location = new SourceLocation(source, default);
        var id = new NominalTypeSymbol(name + ".ID", location, true, PrimitiveKind.Enum, false)
        {
            Underlying = _types["u32"],
        };
        id.EnumValues = [.. names.Select((_, index) => new ConstantValue(id.Type, (uint)index))];
        foreach (var (member, index) in names.Select((member, index) => (member, index)))
            id.Members.Add(member, new ConstantSymbol(member, location, true) { Value = id.EnumValues[index], ResolvedType = id.Type });
        _types.SetRepresentation(id.Type, new(4, 4, 32));
        _enumsComplete.Add(id);
        return CreateErrorType(name, location, true, id).Type;
    }

    private NominalTypeSymbol CreateErrorType(string name, SourceLocation location, bool exported, NominalTypeSymbol id)
    {
        id.IsErrorIdentifier = true;
        var error = new NominalTypeSymbol(name, location, exported, PrimitiveKind.Composite, false) { ErrorIdentifier = id };
        var code = new CompositeField("id", location, id.Type, 0, true, false);
        var data = new CompositeField("data", location, _types["usize"], 1, true, false) { Offset = 4 };
        error.Fields = [code, data];
        error.ContainsReadonly = false; // Readonly projections do not prohibit replacing an error value.
        error.Members.Add("id", code);
        error.Members.Add("data", data);
        _types.SetRepresentation(error.Type, new(8, 4, 0));
        return error;
    }

    private void ValidateAllocators()
    {
        foreach (var (owner, _, _) in _classes.Where(item => item.Owner.IsAllocator))
        {
            bool instance = owner.ReferenceType is not null;
            if (owner.Members.GetValueOrDefault("allocate") is MethodSymbol { IsPublic: true } allocate &&
                (allocate.Receiver is not null) == instance && allocate.FailureType == _allocationError &&
                allocate.Result == _types["address"] && allocate.Parameters is [var size, var alignment] &&
                size.Type == _types["usize"] && alignment.Type == _types["usize"])
                owner.Allocate = allocate;
            else
                Report(owner.Location, "Allocator requires public allocate(usize, usize): address with failable: AllocationError.");
            if (owner.Members.GetValueOrDefault("deallocate") is MethodSymbol { IsPublic: true } deallocate &&
                (deallocate.Receiver is not null) == instance && deallocate.FailureType is null &&
                deallocate.Result == Void && deallocate.Parameters is [var location] && location.Type == _types["address"])
                owner.Deallocate = deallocate;
            else
                Report(owner.Location, "Allocator requires public deallocate(address): void.");
        }
    }

    private (StorageDuration Duration, BoundProvider? Call) BindProvider(AcquisitionSyntax? syntax, SourceLocation location)
    {
        if (syntax is null)
            return (StorageDuration.Local, null);
        if (Unwrap(syntax.Provider) is MemberSyntax { Receiver: NameSyntax name } intrinsic && Text(name.Name) == "Memory")
        {
            string choice = Text(intrinsic.Name);
            if (_inAspectHook && choice == "static")
                Report(location, "An aspect hook cannot reserve Memory.static storage.");
            if (choice is not ("local" or "static"))
                Report(location, "Memory provides only local and static storage.");
            if (syntax.Failure is not null)
                Report(location, "Local and persistent providers cannot have a failed handler.");
            return (choice == "static" ? StorageDuration.Persistent : StorageDuration.Local, null);
        }
        return (StorageDuration.Allocator, BindAllocatorProvider(syntax.Provider));
    }

    private BoundProvider? BindAllocatorProvider(ExpressionSyntax syntax)
    {
        ClassSymbol? owner;
        BoundExpression? receiver = null;
        if (Unwrap(syntax) is NameSyntax name &&
            _module.GetValueOrDefault(Text(name.Name)) is ClassSymbol { IsAllocator: true, ReferenceType: null } statics)
            owner = statics;
        else
        {
            receiver = BindExpression(syntax);
            owner = receiver.Type.Class;
        }
        if (owner is { IsAllocator: true, Allocate: { } allocate, Deallocate: { } deallocate })
            return new(allocate, deallocate, receiver);
        Report(syntax.Location, "Expected a static allocator or a concrete allocator reference.");
        return null;
    }

    private BoundFailureHandler BindAcquisitionHandler(AcquisitionSyntax? syntax,
        (StorageDuration Duration, BoundProvider? Call) provider, PrimitiveType? success)
    {
        if (provider.Duration != StorageDuration.Allocator)
            return new(null, new(syntax?.Location ?? _tree.Root.Location, []), null);
        if (syntax?.Failure is not { } failure)
        {
            Report(syntax?.Location ?? _tree.Root.Location, "Allocator-backed acquisition requires a failed handler.");
            return new(null, new(syntax?.Location ?? _tree.Root.Location, []), null);
        }
        bool discarded = _discardedOperand is NewSyntax creation && ReferenceEquals(creation.Acquisition, syntax);
        return BindFailureHandler(failure, discarded ? null : success, discarded);
    }

    private BoundFailureHandler BindFailureHandler(HandlerSyntax syntax, PrimitiveType? success, bool allowFallthrough, PrimitiveType? failureType = null)
    {
        var previous = _scope;
        var previousYield = _failureYieldType;
        _scope = new(previous);
        _failureYieldType = success;
        _handlerDepth++;
        try
        {
            var error = syntax.Binding is { } name ? new VariableSymbol(Text(name), syntax.Location, failureType ?? _allocationError, false) : null;
            if (error is not null)
                DeclareLocal(error);
            var body = BindBlock(syntax.Body);
            if (_method?.IsConstructor == true && HasReachableNormalReturn(body) &&
                (_beforeSuper || _constructed?.Count != _owner?.InstanceFields.Count(field => field.Embedded)))
                Report(syntax.Location, "A constructor failure handler cannot return before required construction completes.");
            if (!allowFallthrough && CanComplete(body))
                Report(syntax.Location, "A continuing failure handler must yield a value or transfer control.");
            return new(error, body, success);
        }
        finally
        {
            _scope = previous;
            _failureYieldType = previousYield;
            _handlerDepth--;
        }
    }

    private BoundStatement BindVariable(VariableSyntax syntax)
    {
        var provider = BindProvider(syntax.Acquisition, syntax.Location);
        bool writable = !syntax.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword);
        bool raw = syntax.Type is CollectionTypeSyntax storage && Text(storage.Name) == "Storage";
        BoundExpression? capacity = null;
        PrimitiveType? expected;
        if (raw && provider.Duration == StorageDuration.Allocator && syntax.Type is CollectionTypeSyntax { Extents: [var extent] })
        {
            capacity = BindExpression(extent, _types["usize"]);
            if (capacity.Constant is { Address: null, Bits: 0 })
                Report(extent.Location, "Raw capacity must be positive.");
            expected = _types.Collection(PrimitiveKind.RawStorage, _types["u8"], 1);
        }
        else
            expected = syntax.Type is null ? null : ResolveSlotType(syntax.Type, HasFlag(syntax.Parameters, "voidable"));
        if (HasFlag(syntax.Parameters, "voidable") && (expected is null || syntax.Initializer is null))
            Report(syntax.Location, "A voidable local requires an explicit type and initial state.");

        bool uninitialized = syntax.Initializer is MarkerSyntax { Token.Kind: TokenKind.UninitializedKeyword };
        if (uninitialized && (expected is null || !writable || expected.ContainsReadonly))
            Report(syntax.Location, "Uninitialized storage requires a mutable, explicitly typed variable.");
        var handler = BindAcquisitionHandler(syntax.Acquisition, provider, null);
        var replace = HasFlag(syntax.Parameters, "replace");
        var previous = _replacement;
        if (replace)
        {
            if (syntax.Initializer is null || Unwrap(syntax.Initializer) is not MappingSyntax
                { Mode.Kind: TokenKind.WritableKeyword } mapping || syntax.Acquisition is not null)
                Report(syntax.Location, "replace requires a writable typed mapping declaration.");
            else
                _replacement = mapping;
        }
        var initial = syntax.Initializer is null || uninitialized ? null : BindExpression(syntax.Initializer, expected,
            storagePath: Unwrap(syntax.Initializer) is ArrayLiteralSyntax or CompositeLiteralSyntax, preserveAccess: expected is null);
        _replacement = previous;
        if (expected?.Kind == PrimitiveKind.Slice && syntax.Initializer is { } sliceInitializer &&
            initial is not (BoundCall or BoundIndirectCall or BoundObjectCall) && !uninitialized)
            RequireExplicitSliceAccess(sliceInitializer, expected);
        var local = new VariableSymbol(Text(syntax.Name), syntax.Location, expected ?? initial?.Type ?? Error, writable)
        {
            Duration = provider.Duration, RequestedCapacity = capacity,
            IsVolatile = syntax.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword),
        };
        if (expected is null && local.Type.PresentType is not null)
            Report(syntax.Location, "An ordinary variable cannot infer a voidable contract.");
        if (expected is null && local.Type.Kind is PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice)
            Report(syntax.Location, "A collection declaration requires an explicit type.");
        if (syntax.Acquisition is not null &&
            local.Type.Kind is PrimitiveKind.Binding or PrimitiveKind.Slice or PrimitiveKind.ObjectReference or PrimitiveKind.Callable)
            Report(syntax.Location, "A standalone provider is ineligible for a reference or binding slot.");
        if (raw && (!writable || local.IsVolatile || syntax.Initializer is not null))
            Report(syntax.Location, "Raw reservations cannot have storage qualifiers or an initializer.");
        ApplyPlacement(local, syntax.Parameters);
        ValidatePersistentSection(local);
        if (!writable && local.Type.Kind is PrimitiveKind.Slice or PrimitiveKind.Binding)
            Report(syntax.Location, "An access slot cannot be readonly.");
        if (local.IsVolatile && !IsVolatileStorage(local.Type))
            Report(syntax.Location, "This variable type cannot be volatile.");
        ValidatePlacedVolatility(local);
        if (initial is BoundArrayLiteral or BoundCompositeLiteral)
            ValidateFreshInitializer(initial, local.IsVolatile);
        else if (initial is not null && local.IsVolatile && IsVolatileStorage(local.Type))
            ValidateStorageOperation(new BoundRead(syntax.Location, local));
        if (local.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never)
            Report(syntax.Location, "A variable requires a storable type.");
        DeclareLocal(local, syntax.Name.IsMissing ? null : new SourceLocation(_tree.Source, syntax.Name.Span));
        return provider.Call is { } call
            ? new BoundAcquireLocal(syntax.Location, local, initial, new(call, handler))
            : new BoundLocal(syntax.Location, local, initial);
    }

    private static bool IsNoInitSection(string section) =>
        section == ".vyr.noinit" || section.StartsWith(".vyr.noinit.", StringComparison.Ordinal);

    private static bool IsSectionFamily(string section, string family) =>
        section == family || section.StartsWith(family + ".", StringComparison.Ordinal);

    private static bool IsConflictingNoInitSection(string section) =>
        IsSectionFamily(section, ".data") || IsSectionFamily(section, ".rodata") ||
        IsSectionFamily(section, ".bss") || IsSectionFamily(section, ".text");

    private static bool IsConflictingInitializedSection(string section, bool isMutable) =>
        IsNoInitSection(section) || IsSectionFamily(section, ".bss") ||
        IsSectionFamily(section, ".text") || (isMutable && IsSectionFamily(section, ".rodata"));

    private void ValidatePersistentSection(VariableSymbol variable)
    {
        if (variable.Section is { } section &&
            (IsConflictingNoInitSection(section) ||
             variable is not StaticFieldSymbol && variable.Duration != StorageDuration.Persistent))
            Report(variable.Location, "This reservation requires a persistent no-initialisation section.");
    }

    private BoundStatement BindRelease(ReleaseSyntax syntax)
    {
        var target = BindExpression(syntax.Target, storagePath: true);
        bool reservation = target is BoundRead { Variable.Duration: StorageDuration.Allocator } &&
            target.Type.Kind != PrimitiveKind.ObjectReference;
        if (!reservation && (target.Type.Kind != PrimitiveKind.ObjectReference || target.Type.PresentType is not null || IneligibleObjectOrigin(target) ||
            _method is { IsConstructor: true, Receiver: { } receiver } && DirectlyDesignates(target, receiver)))
            Report(syntax.Target.Location, "release requires an eligible allocator-backed reservation or object reference.");
        return BindAllocatorProvider(syntax.Provider) is { } provider
            ? new BoundRelease(syntax.Location, target, reservation, provider)
            : new BoundCompileTimeStatement(syntax.Location);
    }

    private static bool DirectlyDesignates(BoundExpression expression, VariableSymbol variable) => expression switch
    {
        BoundRead read => ReferenceEquals(read.Variable, variable),
        BoundConversion { Conversion: ConversionKind.Identity } conversion => DirectlyDesignates(conversion.Operand, variable),
        _ => false,
    };

    private static bool IneligibleObjectOrigin(BoundExpression expression) => expression switch
    {
        BoundNewObject { Acquisition: null } => true,
        BoundObjectField { Embedded: true } => true,
        BoundCollectionIndex { Receiver: BoundObjectField { Embedded: true } } => true,
        BoundConversion { Conversion: ConversionKind.Identity } conversion => IneligibleObjectOrigin(conversion.Operand),
        BoundConditional choice => IneligibleObjectOrigin(choice.WhenTrue) && IneligibleObjectOrigin(choice.WhenFalse),
        _ => false,
    };

    private BoundExpression BindHandledCall(HandledSyntax syntax)
    {
        var failure = syntax.Handlers.FirstOrDefault(handler => handler.Keyword.Kind == TokenKind.FailedKeyword);
        var absence = syntax.Handlers.FirstOrDefault(handler => handler.Keyword.Kind == TokenKind.VoidKeyword);
        var operand = Unwrap(syntax.Operand);
        if (failure is not null && operand is not InvocationSyntax)
            return Fail(syntax, "A failed handler must attach to a failable invocation.");
        var source = operand is InvocationSyntax invocation ? BindCall(invocation, allowFailure: failure is not null) :
            BindExpression(operand);
        if (source.Type == Error)
            return source;
        if (absence is not null && (source.Type.Kind != PrimitiveKind.Void && source.Type.PresentType is null ||
            source is not (BoundCall or BoundIndirectCall or BoundObjectCall or BoundRead or BoundObjectField or BoundCollectionIndex or BoundSignal)))
            return Fail(syntax, "A void handler requires an eligible invocation, getter, slot, parameter, or indexed element.");
        var contract = source switch
        {
            BoundCall direct => direct.Method.FailureType,
            BoundObjectCall instance => instance.Method.FailureType,
            BoundIndirectCall indirect => indirect.Callee.Type.Signature!.FailureType,
            BoundSignal { Operation: SignalOperation.Add or SignalOperation.Remove } => _signalError,
            _ => null,
        };
        if (failure is not null && contract is null)
            return Fail(syntax, "A failed handler must attach to a failable invocation.");
        bool consumed = source.Type.Kind != PrimitiveKind.Void && !ReferenceEquals(_discardedOperand, syntax);
        var valueType = Present(source.Type);
        var absenceHandler = absence is null ? null :
            BindFailureHandler(absence, consumed ? valueType : null, !consumed);
        var result = absence is not null && consumed ? valueType : source.Type;
        if (failure is null)
            return new BoundHandledPresence(syntax.Location, source, absenceHandler!, result);
        var failureHandler = BindFailureHandler(failure, consumed ? valueType : null, !consumed, contract);
        return new BoundHandledCall(syntax.Location, source, contract!, failureHandler, absenceHandler, result);
    }

    private NominalTypeSymbol? ErrorType(string name) => name switch
    {
        "AllocationError" => _allocationError.Nominal,
        "SignalError" => _signalError.Nominal,
        _ => _module.GetValueOrDefault(name) is NominalTypeSymbol { ErrorIdentifier: not null } error ? error : null,
    };

    private NominalTypeSymbol? ErrorIdQualifier(ExpressionSyntax expression) =>
        Unwrap(expression) is MemberSyntax member && Unwrap(member.Receiver) is NameSyntax name &&
        Text(member.Name) == "ID" ? ErrorType(Text(name.Name))?.ErrorIdentifier : null;

    private BoundExpression BindErrorValue(InvocationSyntax syntax, NominalTypeSymbol error, string? code)
    {
        var arguments = syntax.Arguments;
        if (code is null && arguments.Length is not (1 or 2) || code is not null && arguments.Length > 1)
            return Fail(syntax, "Invalid error constructor arguments.");
        var identifier = error.ErrorIdentifier!;
        BoundExpression id;
        if (code is null)
            id = BindExpression(arguments[0], identifier.Type);
        else if (EnsureEnumValues(identifier, syntax.Location) &&
                 identifier.Members.GetValueOrDefault(code) is ConstantSymbol { Value: { } member })
            id = Literal(syntax.Location, member);
        else
            return Fail(syntax, "Unknown error identifier.");
        var usize = _types["usize"];
        var data = arguments.Length == (code is null ? 2 : 1) ? BindExpression(arguments[^1], usize)
            : Literal(syntax.Location, new(usize, 0));
        return new BoundErrorValue(syntax.Location, error.Type, id, data)
        {
            Constant = id.Constant is { } tag && data.Constant is { } payload
                ? new(error.Type, 0, Fields: [tag, payload]) : null,
        };
    }
}
