using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;

namespace Vyr.Compiler.Semantics;

public static class SemanticAnalysis
{
    public static SemanticResult Bind(SyntaxTree syntax, TargetProfile target, bool executable = false) =>
        new Binder(syntax, target, executable).Bind();
}

internal sealed partial class Binder
{
    private readonly SyntaxTree _tree;
    private readonly bool _executable;
    private readonly PrimitiveTypes _types;
    private readonly ConstantEvaluator _constants;
    private readonly List<SourceDiagnostic> _diagnostics = [];
    private readonly Dictionary<string, Symbol> _module = new(StringComparer.Ordinal);
    private readonly List<(ConstantSymbol Symbol, ConstantSyntax Syntax, StaticClassSymbol? Owner)> _constantDeclarations = [];
    private readonly List<(MethodSymbol Symbol, FunctionSyntax Syntax)> _methods = [];
    private readonly List<(AssertionSyntax Syntax, StaticClassSymbol? Owner)> _assertions = [];
    private readonly List<ConstantSymbol> _localConstants = [];
    private Scope _scope = new(null);
    private StaticClassSymbol? _owner;
    private MethodSymbol? _method;
    private MethodSymbol? _entry;
    private MethodSymbol? _panic;
    private int? _constantPosition;
    private int _depth;

    private PrimitiveType Error => _types.Error;
    private PrimitiveType Boolean => _types["boolean"];
    private PrimitiveType Void => _types["void"];

    internal Binder(SyntaxTree tree, TargetProfile target, bool executable)
    {
        _tree = tree;
        _executable = executable;
        _types = new(target);
        _constants = new(_types);
    }

    internal SemanticResult Bind()
    {
        if (_tree.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return new(_tree, new(_types, [], [], null, null), _tree.Diagnostics);

        foreach (var import in _tree.Root.Imports)
            Unsupported(import, "Imports");

        foreach (var item in _tree.Root.Items)
        {
            var declaration = item is ModifiedDeclarationSyntax modified ? modified.Declaration : item;
            switch (declaration)
            {
                case AggregateSyntax aggregate when aggregate.Keyword.Kind == TokenKind.ClassKeyword &&
                    HasFlag(aggregate.Parameters, "static") && aggregate.BaseType is null && aggregate.Interfaces.IsEmpty:
                    var type = new StaticClassSymbol(Text(aggregate.Name), aggregate.Location);
                    if (DeclareModule(type))
                        CollectClass(type, aggregate);
                    break;
                case ConstantSyntax constant:
                    var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, true);
                    if (DeclareModule(symbol))
                        _constantDeclarations.Add((symbol, constant, null));
                    break;
                case AssertionSyntax assertion:
                    _assertions.Add((assertion, null));
                    break;
                default:
                    Unsupported(declaration, "This module declaration");
                    break;
            }
        }

        foreach (var (symbol, declaration, owner) in _constantDeclarations)
        {
            _owner = owner;
            _constantPosition = declaration.Span.Start;
            BindConstant(symbol, declaration);
        }
        _constantPosition = null;

        foreach (var (assertion, owner) in _assertions)
        {
            _owner = owner;
            BindAssertion(assertion);
        }

        var bodies = ImmutableArray.CreateBuilder<BoundMethod>();
        foreach (var (method, syntax) in _methods)
        {
            _owner = method.Owner;
            _method = method;
            _scope = new(null);
            foreach (var parameter in method.Parameters)
                DeclareLocal(parameter);
            var body = BindBlock(syntax.Body!);
            CheckReturns(method, body);
            WarnOnUninitializedReads(body, []);
            bodies.Add(new(method, body));
        }

        if (_executable)
        {
            if (_entry is null)
                Report(_tree.Root.Location, "An executable requires one entry method.");
            if (_panic is null)
                Report(_tree.Root.Location, "An executable requires one panic handler.");
        }

        return new(_tree, new(_types, bodies.ToImmutable(),
            [.. _constantDeclarations.Select(item => item.Symbol), .. _localConstants], _entry, _panic),
            [.. _tree.Diagnostics, .. _diagnostics.OrderBy(error => error.Location?.Span.Start)]);
    }

    private bool DeclareModule(Symbol symbol)
    {
        if (IsProtected(symbol.Name))
            Report(symbol.Location, $"'{symbol.Name}' is a protected type or intrinsic name.");
        else if (_module.TryAdd(symbol.Name, symbol))
            return true;
        else
            Report(symbol.Location, $"Duplicate module declaration '{symbol.Name}'.");
        return false;
    }

    private void CollectClass(StaticClassSymbol owner, AggregateSyntax aggregate)
    {
        foreach (var item in aggregate.Members)
        {
            if (item is AssertionSyntax assertion)
            {
                _assertions.Add((assertion, owner));
                continue;
            }

            if (item is not ModifiedDeclarationSyntax member)
            {
                Unsupported(item, "This class member");
                continue;
            }

            bool visible = member.Modifier.Kind == TokenKind.PublicKeyword;
            if (member.Modifier.Kind == TokenKind.ProtectedKeyword)
                Report(member.Location, "A static class cannot declare protected members.");

            switch (member.Declaration)
            {
                case ConstantSyntax constant:
                    var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, visible);
                    if (DeclareMember(owner, symbol))
                        _constantDeclarations.Add((symbol, constant, owner));
                    break;
                case FunctionSyntax function when function.Body is not null && function.Assembly is null:
                    var method = CollectMethod(owner, function, visible);
                    if (DeclareMember(owner, method))
                        _methods.Add((method, function));
                    break;
                default:
                    Unsupported(member.Declaration, "This static class member");
                    break;
            }
        }
    }

    private bool DeclareMember(StaticClassSymbol owner, Symbol symbol)
    {
        if (symbol.Name is "SIZE" or "ALIGNMENT" or "OBJECT_SIZE" or "OBJECT_ALIGNMENT")
            Report(symbol.Location, $"'{symbol.Name}' is a reserved representation member.");
        else if (owner.Members.TryAdd(symbol.Name, symbol))
            return true;
        else
            Report(symbol.Location, $"Duplicate member '{symbol.Name}'.");
        return false;
    }

    private MethodSymbol CollectMethod(StaticClassSymbol owner, FunctionSyntax function, bool visible)
    {
        bool entry = HasFlag(function.Parameters, "entry");
        bool panic = HasFlag(function.Parameters, "panic");
        if (function.Parameters is { } flags)
        {
            foreach (var flag in flags.Items)
            {
                var name = Text(flag.Name);
                if (name == "static")
                    Report(flag.Location, "Members of a static class are implicitly static.");
                else if (name is not ("entry" or "panic"))
                    Unsupported(flag, $"Method flag '{name}'");
            }
        }
        var result = ResolveType(function.ReturnType, returnType: true);
        var parameters = ImmutableArray.CreateBuilder<VariableSymbol>();
        foreach (var parameter in function.Arguments)
        {
            if (parameter.Voidable is not null)
                Unsupported(parameter, "Voidable parameters");
            var type = ResolveType(parameter.Type, panicInfo: panic);
            parameters.Add(new(Text(parameter.Name!), parameter.Location, type, false));
        }
        var method = new MethodSymbol(Text(function.Name), function.Location, owner, result, parameters.ToImmutable(), visible, entry, panic);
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
        var type = syntax switch
        {
            PrimitiveTypeSyntax primitive => _types.Find(Text(primitive.Keyword)),
            ReturnMarkerTypeSyntax marker when returnType => _types.Find(Text(marker.Keyword)),
            NamedTypeSyntax { Id: null } named => _types.Find(Text(named.Name)),
            _ => null,
        };
        if (type is not null && (type.Kind != PrimitiveKind.PanicInfo || panicInfo))
            return type;
        Unsupported(syntax, "This type");
        return Error;
    }

    private void BindConstant(ConstantSymbol symbol, ConstantSyntax syntax)
    {
        if (syntax.Value is null || syntax.Parameters is not null)
        {
            Unsupported(syntax, "Relocatable constants");
            return;
        }
        var expected = syntax.Type is null ? null : ResolveType(syntax.Type);
        symbol.ResolvedType = expected;
        int errors = _diagnostics.Count;
        var value = BindExpression(syntax.Value, expected);
        symbol.ResolvedType = value.Type;
        symbol.Value = value.Constant;
        if (value.Constant is null && _diagnostics.Count == errors)
            Report(syntax.Value.Location, "A constant initializer must be a fully evaluable primitive expression.");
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
        try
        {
            var statements = ImmutableArray.CreateBuilder<BoundStatement>();
            foreach (var statement in syntax.Statements)
                statements.Add(BindStatement(statement));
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
        finally { _depth--; }
    }

    private BoundStatement BindStatementCore(SyntaxNode syntax)
    {
        switch (syntax)
        {
            case BlockSyntax block:
                return BindBlock(block);
            case VariableSyntax variable:
                if (variable.Parameters is { Items.IsEmpty: false } || variable.Acquisition is not null ||
                    variable.Qualifiers.Any(token => token.Kind == TokenKind.VolatileKeyword))
                    Unsupported(variable, "This variable configuration");
                bool writable = !variable.Qualifiers.Any(token => token.Kind == TokenKind.ReadonlyKeyword);
                var expected = variable.Type is null ? null : ResolveType(variable.Type);
                bool uninitialized = variable.Initializer is MarkerSyntax { Token.Kind: TokenKind.UninitializedKeyword };
                if (uninitialized && (expected is null || !writable))
                    Report(variable.Location, "Uninitialized storage requires a mutable, explicitly typed variable.");
                var initial = variable.Initializer is null || uninitialized ? null : BindExpression(variable.Initializer, expected);
                var local = new VariableSymbol(Text(variable.Name), variable.Location, expected ?? initial?.Type ?? Error, writable);
                if (local.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never)
                    Report(variable.Location, "A variable requires a storable type.");
                DeclareLocal(local);
                return new BoundLocal(variable.Location, local, initial);
            case ConstantSyntax constant:
                var symbol = new ConstantSymbol(Text(constant.Name), constant.Location, false);
                BindConstant(symbol, constant);
                DeclareLocal(symbol);
                _localConstants.Add(symbol);
                break;
            case AssertionSyntax assertion:
                BindAssertion(assertion);
                break;
            case AssignmentSyntax assignment:
                var target = Unwrap(assignment.Target);
                if (target is NameSyntax name && _scope.Find(Text(name.Name)) is VariableSymbol slot)
                {
                    if (!slot.IsMutable)
                        Report(target.Location, "Assignment requires a mutable local variable.");
                    return new BoundAssign(assignment.Location, slot, BindExpression(assignment.Value, slot.Type));
                }
                Report(target.Location, "Assignment requires a mutable local variable in C-004.");
                BindExpression(assignment.Value);
                break;
            case TransferSyntax { Keyword.Kind: TokenKind.ReturnKeyword } transfer:
                var actual = transfer.Value is MarkerSyntax { Token.Kind: TokenKind.VoidKeyword } or null
                    ? null : BindExpression(transfer.Value, _method!.Result);
                if (actual is null && _method!.Result.Kind is not (PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.Error))
                    Report(transfer.Location, "A value-returning method requires a return value.");
                return new BoundReturn(transfer.Location, actual);
            case TransferSyntax { Keyword.Kind: TokenKind.DiscardKeyword, Value: { } value } discard:
                var discarded = BindExpression(value);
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
                return new BoundWhile(loop.Location, BindExpression(loop.Condition, Boolean), BindBlock(loop.Body));
            default:
                Unsupported(syntax, "This statement");
                break;
        }
        return new BoundCompileTimeStatement(syntax.Location);
    }

    private void CheckReturns(MethodSymbol method, BoundBlock body)
    {
        bool returned = false;
        bool fallsThrough = Flow(body);
        if (method.Result.Kind == PrimitiveKind.Never && (fallsThrough || returned))
            Report(method.Location, "A never method cannot return or fall through.");
        else if (method.Result.Kind is not (PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.Error) &&
                 (fallsThrough || !returned))
            Report(method.Location, "A value-returning method needs a reachable return and cannot fall through.");

        bool Flow(BoundStatement statement)
        {
            switch (statement)
            {
                case BoundBlock block:
                    return block.Statements.All(Flow);
                case BoundReturn { Value.Type.Kind: PrimitiveKind.Never }:
                case BoundExpressionStatement { Expression.Type.Kind: PrimitiveKind.Never }:
                    return false;
                case BoundReturn:
                    returned = true;
                    return false;
                case BoundWhile loop:
                    if (loop.Condition.Constant is { Boolean: false })
                        return true;
                    Flow(loop.Body);
                    return loop.Condition.Constant is not { Boolean: true };
                case BoundIf branch:
                    if (branch.Condition.Constant is { } constant)
                        return constant.Boolean ? Flow(branch.Then) : branch.Else is null || Flow(branch.Else);
                    bool then = Flow(branch.Then);
                    bool otherwise = branch.Else is null || Flow(branch.Else);
                    return then || otherwise;
                default:
                    return true;
            }
        }
    }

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
            case BoundAssign assignment:
                Visit(assignment.Value);
                unwritten.Remove(assignment.Variable);
                break;
            case BoundReturn ret:
                if (ret.Value is not null)
                    Visit(ret.Value);
                return false;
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
            case BoundWhile loop:
                Visit(loop.Condition);
                if (loop.Condition.Constant is not { Boolean: false })
                {
                    WarnOnUninitializedReads(loop.Body, new HashSet<VariableSymbol>(unwritten));
                    unwritten.Clear();
                }
                return loop.Condition.Constant is not { Boolean: true };
        }
        return true;

        void Visit(BoundExpression expression)
        {
            switch (expression)
            {
                case BoundRead read when unwritten.Contains(read.Variable):
                    _diagnostics.Add(new("VYR2310", DiagnosticSeverity.Warning, DiagnosticCategory.Semantic,
                        $"'{read.Variable.Name}' is read before initialization on this path.", read.Location.Source.Identity, read.Location));
                    break;
                case BoundUnary unary: Visit(unary.Operand); break;
                case BoundConversion conversion: Visit(conversion.Operand); break;
                case BoundPanicField field: Visit(field.Receiver); break;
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
                case BoundCall call:
                    foreach (var argument in call.Arguments)
                        Visit(argument);
                    break;
            }
        }
    }

    private void DeclareLocal(Symbol symbol)
    {
        if (IsProtected(symbol.Name) || _module.GetValueOrDefault(symbol.Name) is StaticClassSymbol)
            Report(symbol.Location, $"'{symbol.Name}' is a protected or accessible type qualifier.");
        else if (_scope.Find(symbol.Name) is not null)
            Report(symbol.Location, $"Duplicate or shadowing declaration '{symbol.Name}'.");
        else
            _scope.Values.Add(symbol.Name, symbol);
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
