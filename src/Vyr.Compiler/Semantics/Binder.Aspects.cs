// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private sealed class AspectSymbol(string name, AspectSyntax syntax, ModuleScope module, bool exported)
        : Symbol(name, syntax.Location)
    {
        internal AspectSyntax Syntax { get; } = syntax;
        internal ModuleScope Module { get; } = module;
        internal bool Exported { get; } = exported;
        internal ImmutableArray<PrimitiveType> Configuration { get; set; }
    }

    private readonly List<AspectSymbol> _aspects = [];
    private int _aspectSpecialization;
    private bool _inAspectHook;
    private int _handlerDepth;
    private HashSet<string>? _aspectLexicalNames;

    private void DeclareAspect(AspectSyntax syntax, bool exported)
    {
        var aspect = new AspectSymbol(Text(syntax.Name), syntax, _current, exported);
        if (DeclareModule(aspect, exported))
            _aspects.Add(aspect);
    }

    private void PrepareAspects()
    {
        foreach (var aspect in _aspects)
        {
            _current = aspect.Module;
            _owner = null;
            _scope = new(null);
            _probed.Clear();
            var names = new HashSet<string>(StringComparer.Ordinal);
            aspect.Configuration = [.. aspect.Syntax.Parameters.Select(parameter =>
            {
                if (!names.Add(Text(parameter.Name!)))
                    Report(parameter.Location, "Duplicate aspect configuration parameter.");
                var type = ResolveType(parameter.Type);
                ValidateAspectType(type, parameter.Location, configuration: true, aspect.Exported);
                return type;
            })];

            var constants = aspect.Syntax.Members.OfType<ConstantSyntax>().ToArray();
            foreach (var constant in constants)
                if (!names.Add(Text(constant.Name)))
                    Report(constant.Location, "Duplicate aspect constant or configuration parameter.");

            if (aspect.Configuration.Length == 0)
            {
                SpecializeAspect(aspect, [], null);
                continue;
            }

            // Resolve hook signatures that do not use configuration or aspect constants.
            var before = aspect.Syntax.Members.OfType<HookSyntax>().FirstOrDefault(IsBefore);
            var after = aspect.Syntax.Members.OfType<HookSyntax>().FirstOrDefault(hook => !IsBefore(hook));
            CheckAspectPair(aspect, before, after);
            PrimitiveType? IndependentType(TypeSyntax syntax)
            {
                if (Descendants(syntax).OfType<NameSyntax>().Any(name => names.Contains(Text(name.Name))))
                    return null;
                var type = ResolveType(syntax, returnType: true);
                if (type != Void)
                    ValidateAspectType(type, syntax.Location, configuration: false, exported: false);
                return type;
            }
            var first = before is null ? Void : IndependentType(before.ReturnType);
            var last = after?.State is { } state ? IndependentType(state.Type) : Void;
            if (first is not null && last is not null && first != Error && last != Error && first != last)
                Report(aspect.Location, "Aspect before and after state types must match exactly.");

            var dependent = aspect.Syntax.Parameters.Select(parameter => Text(parameter.Name!)).ToHashSet(StringComparer.Ordinal);
            bool Depends(SyntaxNode node) =>
                Descendants(node).OfType<NameSyntax>().Any(name => dependent.Contains(Text(name.Name)));
            foreach (var constant in constants)
                if (Depends(constant))
                    dependent.Add(Text(constant.Name));

            // Bind the independent rules without supplying invented configuration values.
            if (dependent.Count != 0)
            {
                var independent = aspect.Syntax.Members.Where(member => !Depends(member)).ToImmutableArray();
                var independentAspect = new AspectSymbol(aspect.Name, aspect.Syntax with { Members = independent },
                    aspect.Module, aspect.Exported);
                var dependentHooks = aspect.Syntax.Members.OfType<HookSyntax>().Where(Depends).ToImmutableArray();
                SpecializeAspect(independentAspect, [], null, validatePair: false,
                    deferredHooks: dependentHooks, dependentNames: dependent);
            }

            foreach (var hook in aspect.Syntax.Members.OfType<HookSyntax>().Where(Depends))
                ValidateUnappliedHook(hook.Body, inIteration: false);
        }
    }

    private void ValidateUnappliedHook(SyntaxNode node, bool inIteration)
    {
        switch (node)
        {
            case NameSyntax { Name.Kind: TokenKind.ThisKeyword }:
                Report(node.Location, "An aspect hook has no target receiver.");
                break;
            case TransferSyntax { Keyword.Kind: TokenKind.FailKeyword }:
                Report(node.Location, "An aspect hook cannot directly fail.");
                break;
            case TransferSyntax { Keyword.Kind: TokenKind.ReturnKeyword } when !inIteration:
                Report(node.Location, "An aspect hook cannot return directly.");
                break;
            case AcquisitionSyntax { Provider: MemberSyntax { Receiver: NameSyntax owner } member }
                when Text(owner.Name) == "Memory" && Text(member.Name) == "static":
                Report(node.Location, "An aspect hook cannot reserve Memory.static storage.");
                break;
        }
        foreach (var child in node.Children)
            ValidateUnappliedHook(child, inIteration || node is IterationSyntax);
    }

    private static IEnumerable<SyntaxNode> Descendants(SyntaxNode node) =>
        node.Children.SelectMany(child => Descendants(child).Prepend(child));

    private bool IsBefore(HookSyntax hook) => Text(hook.Keyword) == "before";

    private void CheckAspectPair(AspectSymbol aspect, HookSyntax? before, HookSyntax? after)
    {
        if ((before is not null && before.ReturnType is not ReturnMarkerTypeSyntax) != (after?.State is not null))
            Report(aspect.Location, "A stateful before hook requires an after hook with exactly the same state type.");
    }

    private void ValidateAspectType(PrimitiveType type, SourceLocation location, bool configuration, bool exported)
    {
        if (type == Error || !EnsureStoredRepresentation(type, location))
            return;
        if (type.PresentType is not null || type.Nominal?.ErrorIdentifier is not null || type.ContainsVolatile ||
            type.Kind is PrimitiveKind.ObjectReference or PrimitiveKind.Callable or PrimitiveKind.Binding or PrimitiveKind.Slice or
                PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo or PrimitiveKind.ObjectStorage or PrimitiveKind.RawStorage)
        {
            Report(location, configuration ? "Ineligible aspect configuration type." : "Ineligible aspect state type.");
            return;
        }
        if (exported && type.Nominal is { Exported: false })
            Report(location, "An exported aspect exposes a private configuration type.");
        if (type.Kind == PrimitiveKind.Array)
            ValidateAspectType(type.Element!, location, configuration, exported);
        if (type.IsComposite)
            foreach (var field in type.Nominal!.Fields)
                ValidateAspectType(field.Type, location, configuration, exported);
    }

    private static bool IsImmediateConfiguration(ConstantValue value) =>
        value.Address is null && value.Slice is null && value.Reference is null &&
        (value.Fields.IsDefaultOrEmpty || value.Fields.All(IsImmediateConfiguration));

    private void BindAspectApplications(MethodSymbol method, FunctionSyntax syntax,
        ImmutableArray<BoundMethod>.Builder bodies)
    {
        var flag = syntax.Parameters?.Items.FirstOrDefault(item => Text(item.Name) == "aspect");
        if (flag is null)
            return;
        if (method.Result.Kind == PrimitiveKind.Never || method.IsAbstract || method.IsPanic || method.IsConstructor)
        {
            Report(flag.Location, "This callable implementation cannot have aspects.");
            return;
        }
        var applications = flag.Value switch
        {
            AspectApplicationSyntax single => [single],
            AspectListSyntax list => list.Applications,
            _ => ImmutableArray<AspectApplicationSyntax>.Empty,
        };
        var seen = new HashSet<AspectSymbol>();
        var hooks = ImmutableArray.CreateBuilder<BoundAspect>();
        foreach (var application in applications)
        {
            if (_module.GetValueOrDefault(Text(application.Name)) is not AspectSymbol aspect)
            {
                Report(application.Location, "Expected a visible aspect declaration.");
                continue;
            }
            if (!seen.Add(aspect))
            {
                Report(application.Location, "Duplicate aspect application.");
                continue;
            }
            if (application.Arguments.Length != aspect.Configuration.Length)
            {
                Report(application.Location, "Incorrect aspect configuration argument count.");
                continue;
            }
            var values = ImmutableArray.CreateBuilder<ConstantValue>();
            foreach (var (argument, type) in application.Arguments.Zip(aspect.Configuration))
            {
                var bound = BindExpression(argument, type);
                if (bound.Constant is { } value && IsImmediateConfiguration(value))
                    values.Add(value);
                else
                    Report(argument.Location, "An aspect argument requires an immediate compile-time value.");
            }
            if (values.Count == application.Arguments.Length &&
                SpecializeAspect(aspect, values.ToImmutable(), bodies) is { } hooksForApplication)
                hooks.Add(hooksForApplication);
        }
        method.Aspects = hooks.ToImmutable();
    }

    private BoundAspect? SpecializeAspect(AspectSymbol aspect, ImmutableArray<ConstantValue> values,
        ImmutableArray<BoundMethod>.Builder? bodies, bool validatePair = true,
        ImmutableArray<HookSyntax> deferredHooks = default, HashSet<string>? dependentNames = null)
    {
        var saved = (_current, _owner, _method, _scope, _constantPosition, _inAspectHook, _aspectLexicalNames);
        try
        {
            _current = aspect.Module;
            _owner = null;
            _method = null;
            _scope = new(null);
            _constantPosition = null;
            _inAspectHook = true;
            _probed.Clear();

            for (int index = 0; index < values.Length; index++)
            {
                var parameter = aspect.Syntax.Parameters[index];
                DeclareLocal(new ConstantSymbol(Text(parameter.Name!), parameter.Location, false)
                    { Value = values[index], ResolvedType = values[index].Type });
            }
            foreach (var syntax in aspect.Syntax.Members.OfType<ConstantSyntax>())
            {
                _constantPosition = syntax.Span.Start;
                var symbol = new ConstantSymbol(Text(syntax.Name), syntax.Location, false);
                BindConstant(symbol, syntax);
                DeclareLocal(symbol);
            }
            _constantPosition = null;

            var before = aspect.Syntax.Members.OfType<HookSyntax>().FirstOrDefault(IsBefore);
            var after = aspect.Syntax.Members.OfType<HookSyntax>().FirstOrDefault(hook => !IsBefore(hook));
            if (validatePair)
                CheckAspectPair(aspect, before, after);
            var state = before is null ? Void : ResolveType(before.ReturnType, returnType: true);
            var received = after?.State is { } parameterSyntax ? ResolveType(parameterSyntax.Type) : Void;
            if (validatePair && state != Error && received != Error && state != received)
                Report(aspect.Location, "Aspect before and after state types must match exactly.");
            if (state != Void)
                ValidateAspectType(state, before!.Location, configuration: false, exported: false);
            if (received != Void && received != state)
                ValidateAspectType(received, after!.Location, configuration: false, exported: false);

            var owner = new ClassSymbol($"$aspect.{aspect.Name}.{_aspectSpecialization++}", aspect.Location)
                { LinkPrefix = aspect.Module.LinkPrefix };
            var configuration = _scope;
            _aspectLexicalNames = aspect.Syntax.Parameters.Select(parameter => Text(parameter.Name!))
                .Concat(aspect.Syntax.Members.OfType<ConstantSyntax>().Select(constant => Text(constant.Name)))
                .ToHashSet(StringComparer.Ordinal);

            MethodSymbol? BindHook(HookSyntax? hook, PrimitiveType result, PrimitiveType input)
            {
                if (hook is null)
                    return null;
                ImmutableArray<VariableSymbol> parameters = hook.State is { } parameter
                    ? [new(Text(parameter.Name!), parameter.Location, input, false)] : [];
                var method = new MethodSymbol(Text(hook.Keyword), hook.Location, owner, result, parameters,
                    false, false, false, false, false, null);
                _scope = new(configuration);
                _method = method;
                foreach (var argument in parameters)
                    DeclareLocal(argument);
                var body = BindBlock(hook.Body);
                CheckReturns(method, body);
                WarnOnUninitializedReads(body, []);
                bodies?.Add(new(method, body));
                return method;
            }

            var composition = new BoundAspect(BindHook(before, state, Void), BindHook(after, Void, received));
            if (!deferredHooks.IsDefaultOrEmpty)
                foreach (var deferred in deferredHooks)
                {
                    var unavailable = new HashSet<string>(dependentNames!, StringComparer.Ordinal);
                    _scope = new(configuration);
                    _method = new MethodSymbol(Text(deferred.Keyword), deferred.Location, owner, Void, [],
                        false, false, false, false, false, null);
                    if (deferred.State is { } stateParameter && stateParameter.Name is { } stateName)
                    {
                        if (Descendants(stateParameter.Type).OfType<NameSyntax>()
                            .Any(name => unavailable.Contains(Text(name.Name))))
                            unavailable.Add(Text(stateName));
                        else
                        {
                            var stateType = ResolveType(stateParameter.Type);
                            DeclareLocal(new VariableSymbol(Text(stateName), stateParameter.Location, stateType, false));
                        }
                    }
                    CheckDeferredBlock(deferred.Body, unavailable);
                }
            return composition;
        }
        finally
        {
            (_current, _owner, _method, _scope, _constantPosition, _inAspectHook, _aspectLexicalNames) = saved;
            _probed.Clear();
        }
    }

    private void CheckDeferredBlock(BlockSyntax block, HashSet<string> unavailable)
    {
        var previousScope = _scope;
        _scope = new(previousScope);
        try
        {
            foreach (var statement in block.Statements)
                CheckDeferredStatement(statement, unavailable);
        }
        finally { _scope = previousScope; }
    }

    private void CheckDeferredStatement(SyntaxNode statement, HashSet<string> unavailable)
    {
        bool UsesUnavailable(SyntaxNode node) =>
            Descendants(node).OfType<NameSyntax>().Any(name => unavailable.Contains(Text(name.Name))) ||
            node is NameSyntax single && unavailable.Contains(Text(single.Name)) ||
            Descendants(node).OfType<NameSyntax>().Any(name => name.Name.Kind == TokenKind.ThisKeyword) ||
            node is NameSyntax { Name.Kind: TokenKind.ThisKeyword };

        bool HasHandler(SyntaxNode node) =>
            node is HandlerSyntax || Descendants(node).OfType<HandlerSyntax>().Any();

        switch (statement)
        {
            case BlockSyntax nested:
                CheckDeferredBlock(nested, new HashSet<string>(unavailable, StringComparer.Ordinal));
                break;
            case VariableSyntax variable:
                bool typeDepends = variable.Type is { } declared && UsesUnavailable(declared);
                bool valueDepends = variable.Initializer is { } initial && UsesUnavailable(initial);
                if (typeDepends || valueDepends || (variable.Initializer is { } initExpr && HasHandler(initExpr)) || variable.Acquisition is not null)
                {
                    // Do not invent configuration values; mark the local unavailable so
                    // downstream independent statements are still checked without noise.
                    if (variable.Type is { } indepType && !typeDepends)
                        ResolveType(indepType);
                    unavailable.Add(Text(variable.Name));
                }
                else
                    BindStatement(variable);
                break;
            case ConstantSyntax constant:
                bool cTypeDepends = constant.Type is { } cDeclared && UsesUnavailable(cDeclared);
                bool cValueDepends = constant.Value is { } cInitial && UsesUnavailable(cInitial);
                if (cTypeDepends || cValueDepends || (constant.Value is { } cInitExpr && HasHandler(cInitExpr)))
                    unavailable.Add(Text(constant.Name));
                else
                    BindStatement(constant);
                break;
            case IfSyntax conditional:
                if (!UsesUnavailable(conditional.Condition) && !HasHandler(conditional.Condition))
                    BindExpression(conditional.Condition, Boolean);
                CheckDeferredBlock(conditional.Then, new HashSet<string>(unavailable, StringComparer.Ordinal));
                if (conditional.Else is { } alternative)
                    CheckDeferredStatement(alternative, new HashSet<string>(unavailable, StringComparer.Ordinal));
                break;
            case WhileSyntax loop:
                if (!UsesUnavailable(loop.Condition) && !HasHandler(loop.Condition))
                    WithoutLocalConstruction(() => BindExpression(loop.Condition, Boolean));
                _loops++;
                try { CheckDeferredBlock(loop.Body, new HashSet<string>(unavailable, StringComparer.Ordinal)); }
                finally { _loops--; }
                break;
            case ForSyntax loop:
                var savedScope = _scope;
                var loopUnavailable = new HashSet<string>(unavailable, StringComparer.Ordinal);
                _scope = new(savedScope);
                try
                {
                    CheckDeferredStatement(loop.Initializer, loopUnavailable);
                    if (!UsesUnavailable(loop.Condition) && !HasHandler(loop.Condition))
                        WithoutLocalConstruction(() => BindExpression(loop.Condition, Boolean));
                    WithoutLocalConstruction(() => { CheckDeferredStatement(loop.Update, loopUnavailable); return 0; });
                    _loops++;
                    try { CheckDeferredBlock(loop.Body, new HashSet<string>(loopUnavailable, StringComparer.Ordinal)); }
                    finally { _loops--; }
                }
                finally { _scope = savedScope; }
                break;
            case SwitchSyntax selection:
                if (!UsesUnavailable(selection.Value) && !HasHandler(selection.Value))
                    BindExpression(selection.Value);
                foreach (var section in selection.Arms)
                    CheckDeferredBlock(section.Body, new HashSet<string>(unavailable, StringComparer.Ordinal));
                break;
            case IterationSyntax iteration:
                var iterUnavailable = new HashSet<string>(unavailable, StringComparer.Ordinal);
                iterUnavailable.Add(Text(iteration.Element));
                if (iteration.Index is { } idx)
                    iterUnavailable.Add(Text(idx));
                if (!UsesUnavailable(iteration.Receiver) && !HasHandler(iteration.Receiver))
                    BindExpression(iteration.Receiver);
                CheckDeferredBlock(iteration.Body, iterUnavailable);
                break;
            case TransferSyntax { Keyword.Kind: TokenKind.BreakKeyword or TokenKind.ContinueKeyword } transfer:
                if (_loops == 0)
                    Report(transfer.Location, "Break and continue require an enclosing loop body.");
                break;
            case TransferSyntax { Keyword.Kind: TokenKind.ReturnKeyword or TokenKind.FailKeyword }:
                // Already reported by ValidateUnappliedHook.
                break;
            case ExpressionStatementSyntax or AssertionSyntax or TransferSyntax:
                if (!UsesUnavailable(statement) && !HasHandler(statement))
                    BindStatement(statement);
                break;
            default:
                if (!UsesUnavailable(statement) && !HasHandler(statement))
                    BindStatement(statement);
                break;
        }
    }
}
