using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private BoundExpression BindExpression(ExpressionSyntax input, PrimitiveType? expected = null)
    {
        var syntax = Unwrap(input);
        if (++_depth > 220)
        {
            _depth--;
            return Fail(syntax, "Expression exceeds the C-004 binding depth limit.");
        }
        try
        {
            var bound = syntax switch
            {
                LiteralSyntax literal => BindLiteral(literal, expected),
                NameSyntax name => BindName(name),
                UnarySyntax unary => BindUnary(unary, expected),
                BinarySyntax binary => BindBinary(binary, expected),
                ConditionalSyntax conditional => BindConditional(conditional, expected),
                CastSyntax cast => BindCast(cast),
                MemberSyntax member => BindMember(member),
                InvocationSyntax invocation => BindCall(invocation),
                PanicSyntax panic => new BoundPanic(panic.Location, _types["never"], panic.Message.DecodedText!),
                _ => UnsupportedExpression(syntax),
            };
            if (expected is not null && expected != Error && bound.Type != Error && bound.Type != expected)
                return Fail(syntax, $"Expected '{expected}', found '{bound.Type}'. An explicit conversion may be required.");
            return bound;
        }
        finally { _depth--; }
    }

    private BoundExpression BindLiteral(LiteralSyntax literal, PrimitiveType? expected, bool negativeInteger = false)
    {
        var token = literal.Token;
        if (expected == Error)
            return new BoundError(literal.Location, Error);
        switch (token.Kind)
        {
            case TokenKind.TrueKeyword:
            case TokenKind.FalseKeyword:
                return Literal(literal.Location, new(Boolean, token.Kind == TokenKind.TrueKeyword ? 1UL : 0UL));
            case TokenKind.TextLiteral:
                if (expected != _types["char"])
                    return Fail(literal, "Text requires char context in C-004.");
                if (Rune.DecodeFromUtf16(token.DecodedText, out var rune, out int units) != System.Buffers.OperationStatus.Done ||
                    units != token.DecodedText!.Length)
                    return Fail(literal, "A char literal requires exactly one Unicode scalar.");
                return Literal(literal.Location, new(expected, (ulong)rune.Value));
        }

        if (expected is null)
            return Fail(literal, "Numeric literal has no type context.");
        string digits = Text(token).Replace("_", "", StringComparison.Ordinal);
        if (token.Kind == TokenKind.IntegerLiteral)
        {
            var integer = ConstantEvaluator.ReadInteger(digits);
            if (negativeInteger)
                integer = -integer;
            if (expected.IsInteger || expected.Kind == PrimitiveKind.Address)
            {
                if (!_constants.Fits(expected, integer))
                    return Fail(literal, $"Integer literal is not representable as '{expected}'.");
                return Literal(literal.Location, _constants.Integer(expected, integer));
            }
            if (expected.Kind == PrimitiveKind.Float && _constants.TryFloatLiteral(expected,
                integer.ToString(System.Globalization.CultureInfo.InvariantCulture), !integer.IsZero, out var rounded))
                return Literal(literal.Location, rounded);
        }
        else if (expected.Kind == PrimitiveKind.Float)
        {
            int exponent = digits.AsSpan().IndexOfAny('e', 'E');
            var mantissa = exponent < 0 ? digits.AsSpan() : digits.AsSpan(0, exponent);
            bool nonzero = mantissa.IndexOfAnyInRange('1', '9') >= 0;
            if (_constants.TryFloatLiteral(expected, digits, nonzero, out var value))
                return Literal(literal.Location, value);
        }
        return Fail(literal, $"Numeric literal is not representable in '{expected}' context.");
    }

    private BoundExpression BindName(NameSyntax name)
    {
        var spelling = Text(name.Name);
        var symbol = _scope.Find(spelling) ?? _module.GetValueOrDefault(spelling);
        return symbol switch
        {
            VariableSymbol variable => new BoundRead(name.Location, variable),
            ConstantSymbol constant => UseConstant(name, constant),
            _ => Fail(name, $"'{spelling}' does not name a local, parameter or module constant."),
        };
    }

    private BoundExpression UseConstant(ExpressionSyntax expression, ConstantSymbol symbol)
    {
        if (_constantPosition is { } current && symbol.Location.Span.Start >= current)
            return Fail(expression, $"Constant '{symbol.Name}' must be declared before this initializer (including skipped operands).");
        if (symbol.Value is not { } value)
            return Fail(expression, $"Constant '{symbol.Name}' has no valid value.");
        return new BoundConstant(expression.Location, symbol, value.Type) { Constant = value };
    }

    private BoundExpression BindUnary(UnarySyntax syntax, PrimitiveType? expected)
    {
        var op = syntax.Operator.Kind;
        if (op is TokenKind.AddrKeyword or TokenKind.ViewKeyword or TokenKind.WritableKeyword)
            return UnsupportedExpression(syntax);
        var type = op == TokenKind.Bang ? Boolean : Probe(syntax.Operand) ?? expected;

        if (op == TokenKind.Minus && type?.IsInteger == true &&
            Unwrap(syntax.Operand) is LiteralSyntax { Token.Kind: TokenKind.IntegerLiteral } literal)
        {
            var negative = BindLiteral(literal, type, negativeInteger: true);
            return negative.Constant is { } signedValue ? Literal(syntax.Location, signedValue) : new BoundError(syntax.Location, Error);
        }

        var operand = BindExpression(syntax.Operand, type);
        if (operand.Type == Error)
            return new BoundError(syntax.Location, Error);
        bool allowed = op switch
        {
            TokenKind.Plus or TokenKind.Minus => operand.Type.IsNumeric,
            TokenKind.Tilde => operand.Type.IsInteger,
            TokenKind.Bang => operand.Type == Boolean,
            _ => false,
        };
        if (!allowed)
            return Fail(syntax, $"Unary operator is not defined for '{operand.Type}'.");
        return new BoundUnary(syntax.Location, operand.Type, op, operand)
        {
            Constant = operand.Constant is { } value ? _constants.Unary(op, value) : null,
        };
    }

    private BoundExpression BindBinary(BinarySyntax syntax, PrimitiveType? expected)
    {
        var op = syntax.Operator.Kind;
        bool comparison = IsComparison(op);
        bool logical = op is TokenKind.AmpersandAmpersand or TokenKind.PipePipe;
        var lhs = Probe(syntax.Left);
        var rhs = Probe(syntax.Right);

        var context = logical ? Boolean : lhs ?? rhs ?? (comparison ? null : expected);
        // Address arithmetic is directional; offsets are distinct nominal types.
        var left = BindExpression(syntax.Left, context);
        var rightContext = left.Type == _types["address"] && op is TokenKind.Plus or TokenKind.Minus
            ? rhs ?? (op == TokenKind.Minus && expected == _types["isize"] ? _types["address"] : _types["usize"])
            : left.Type == Error ? context : left.Type;
        var right = BindExpression(syntax.Right, rightContext);

        if (left.Type == Error || right.Type == Error)
            return new BoundError(syntax.Location, Error);

        var type = left.Type;
        if (type.Kind == PrimitiveKind.Address && op is TokenKind.Plus or TokenKind.Minus)
        {
            if (op == TokenKind.Minus && right.Type == type)
                type = _types["isize"];
            else if (right.Type != _types["usize"] && right.Type != _types["isize"])
                return Fail(syntax, "Address arithmetic requires a usize or isize byte offset.");
        }
        else
        {
            if (left.Type != right.Type)
                return Fail(syntax, "Binary operands require identical types.");
            bool allowed = op switch
            {
                TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash => type.IsNumeric,
                TokenKind.Percent or TokenKind.Ampersand or TokenKind.Pipe or TokenKind.Caret or
                    TokenKind.ShiftLeft or TokenKind.ShiftRight => type.IsInteger,
                TokenKind.AmpersandAmpersand or TokenKind.PipePipe => type == Boolean,
                TokenKind.EqualsEquals or TokenKind.BangEquals => type.IsNumeric ||
                    type.Kind is PrimitiveKind.Boolean or PrimitiveKind.Char or PrimitiveKind.Address or PrimitiveKind.PanicReason,
                _ => type.IsNumeric || type.Kind is PrimitiveKind.Char or PrimitiveKind.Address,
            };
            if (!allowed)
                return Fail(syntax, $"Binary operator is not defined for '{type}'.");
        }

        if (right.Constant is { } r && _constants.InvalidRight(op, left.Type, r) is { } error)
            return Fail(syntax, error);
        var result = comparison ? Boolean : type;
        return new BoundBinary(syntax.Location, result, op, left, right)
        {
            Constant = left.Constant is { } lc && right.Constant is { } rc
                ? _constants.Binary(op, result, lc, rc) : null,
        };
    }

    private BoundExpression BindConditional(ConditionalSyntax syntax, PrimitiveType? expected)
    {
        var condition = BindExpression(syntax.Condition, Boolean);
        var type = Probe(syntax.WhenTrue) ?? Probe(syntax.WhenFalse) ?? expected;
        var yes = BindExpression(syntax.WhenTrue, type);
        var no = BindExpression(syntax.WhenFalse, type ?? yes.Type);
        if (yes.Type == Error || no.Type == Error || condition.Type == Error)
            return new BoundError(syntax.Location, Error);
        if (yes.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo)
            return Fail(syntax, "Conditional arms must produce eligible values.");
        return new BoundConditional(syntax.Location, yes.Type, condition, yes, no)
        {
            Constant = condition.Constant is { } choice && yes.Constant is { } a && no.Constant is { } b
                ? choice.Boolean ? a : b : null,
        };
    }

    private BoundExpression BindCast(CastSyntax syntax)
    {
        var to = ResolveType(syntax.Type);
        var fallback = to.IsNumeric ? to : to.Kind == PrimitiveKind.Char ? _types["u32"] : null;
        var from = BindExpression(syntax.Operand, Probe(syntax.Operand) ?? fallback);
        if (from.Type == Error || to == Error)
            return new BoundError(syntax.Location, Error);
        ConversionKind? conversion = (from.Type.Kind, to.Kind) switch
        {
            _ when from.Type == to && to.IsNumeric => ConversionKind.Identity,
            _ when from.Type.IsInteger && to.IsInteger => ConversionKind.Integer,
            _ when from.Type.IsInteger && to.Kind == PrimitiveKind.Float => ConversionKind.IntToFloat,
            _ when from.Type.IsInteger && to.Kind == PrimitiveKind.Char => ConversionKind.ToChar,
            _ when from.Type.Kind == PrimitiveKind.Char && to.IsInteger => ConversionKind.Integer,
            _ when from.Type.Kind == PrimitiveKind.Float && to.IsInteger => ConversionKind.FloatToInt,
            (PrimitiveKind.Float, PrimitiveKind.Float) => ConversionKind.Float,
            _ when from.Type == _types["address"] && to == _types["usize"] ||
                   from.Type == _types["usize"] && to == _types["address"] => ConversionKind.Identity,
            _ => null,
        };
        if (conversion is null)
            return Fail(syntax, $"Conversion from '{from.Type}' to '{to}' is outside the supported conversion pairs.");
        return Converted(syntax, from, to, conversion.Value);
    }

    private BoundExpression Converted(ExpressionSyntax syntax, BoundExpression operand, PrimitiveType type, ConversionKind kind)
    {
        ConstantValue? result = null;
        if (operand.Constant is { } value)
        {
            result = _constants.Convert(kind, value, type);
            if (result is null)
                return Fail(syntax, $"Invalid checked conversion to '{type}'.");
        }
        return new BoundConversion(syntax.Location, type, operand, kind) { Constant = result };
    }

    private BoundExpression BindMember(MemberSyntax syntax)
    {
        var receiver = Unwrap(syntax.Receiver);
        var member = Text(syntax.Name);
        if (receiver is NameSyntax name)
        {
            string qualifier = Text(name.Name);
            var type = _types.Find(qualifier);
            if (type is not null && TryPrimitiveMember(type, member) is { } value)
                return Literal(syntax.Location, value);
            if (_module.GetValueOrDefault(qualifier) is StaticClassSymbol owner &&
                FindMember(owner, member, syntax.Location, report: true) is ConstantSymbol constant)
                return UseConstant(syntax, constant);
        }
        var receiverType = Probe(receiver);
        int field = member switch { "reason" => 0, "location" => 1, "message" => 2, "messageLength" => 3, _ => -1 };
        if (receiverType == _types["PanicInfo"] && field >= 0)
        {
            var operand = BindExpression(receiver, receiverType);
            return new BoundPanicField(syntax.Location, _types[PanicFieldType(field)], operand, field);
        }
        BindExpression(receiver);
        return Fail(syntax, $"Member '{member}' is not available on this receiver.");
    }

    private static string PanicFieldType(int index) => index switch { 0 => "PanicReason", 3 => "usize", _ => "address" };

    private ConstantValue? TryPrimitiveMember(PrimitiveType type, string name)
    {
        if (type.Kind is PrimitiveKind.Void or PrimitiveKind.Never)
            return null;
        var representation = _types.Representation(type);
        if (name is "SIZE" or "ALIGNMENT")
            return new(_types["usize"], (ulong)(name == "SIZE" ? representation.Size : representation.Alignment));
        if (type.IsInteger)
            return name switch
            {
                "MIN" => _constants.Integer(type, _constants.Minimum(type)),
                "MAX" => _constants.Integer(type, _constants.Maximum(type)),
                _ => null,
            };
        if (type.Kind == PrimitiveKind.PanicReason)
        {
            int reason = Array.IndexOf(PanicReasons, name);
            return reason >= 0 ? new(type, (ulong)reason) : null;
        }
        if (type.Kind != PrimitiveKind.Float)
            return null;
        bool single = representation.ValueBits == 32;
        return name switch
        {
            "MIN" => new(type, single ? 0xff7fffffUL : 0xffefffffffffffffUL),
            "MAX" => new(type, single ? 0x7f7fffffUL : 0x7fefffffffffffffUL),
            "MIN_POSITIVE" => new(type, 1),
            "MIN_NORMAL" => new(type, single ? 0x00800000UL : 0x0010000000000000UL),
            "EPSILON" => new(type, single ? 0x34000000UL : 0x3cb0000000000000UL),
            "INFINITY" => new(type, single ? 0x7f800000UL : 0x7ff0000000000000UL),
            "NAN" => new(type, single ? 0x7fc00000UL : 0x7ff8000000000000UL),
            _ => null,
        };
    }

    private static readonly string[] PanicReasons =
        ["Unknown", "Explicit", "DivisionByZero", "InvalidShift", "InvalidConversion", "IndexOutOfBounds",
         "InvalidRange", "InvalidSliceMapping", "StringCapacityExceeded", "SignalMutationDuringDispatch", "SignalDepthOverflow"];

    private BoundExpression BindCall(InvocationSyntax syntax)
    {
        if (Unwrap(syntax.Callee) is MemberSyntax member && Unwrap(member.Receiver) is NameSyntax qualifier)
        {
            string operation = Text(member.Name);
            string ownerName = Text(qualifier.Name);
            if (_types.Find(ownerName) is { } primitive)
            {
                foreach (var badArgument in syntax.Arguments.Skip(1))
                    BindExpression(badArgument);
                if (syntax.Arguments.Length != 1)
                    return Fail(syntax, "A supported conversion intrinsic takes one argument.");
                var operand = BindExpression(syntax.Arguments[0]);
                if (operand.Type == Error)
                    return operand;
                if (operation == "reinterpret" && primitive.IsNumeric && operand.Type.IsNumeric &&
                    _types.Bits(primitive) == _types.Bits(operand.Type))
                    return Converted(syntax, operand, primitive, ConversionKind.Reinterpret);
                if (operation == "truncate" && primitive.IsInteger && operand.Type.IsInteger &&
                    _types.Bits(primitive) < _types.Bits(operand.Type))
                    return Converted(syntax, operand, primitive, ConversionKind.Truncate);
                return Fail(syntax, "Primitive intrinsic or operand pair is outside the C-004 subset.");
            }
            if (_module.GetValueOrDefault(ownerName) is StaticClassSymbol owner &&
                FindMember(owner, operation, member.Location, report: true) is MethodSymbol method)
            {
                var arguments = syntax.Arguments.Select((arg, index) =>
                    BindExpression(arg, index < method.Parameters.Length ? method.Parameters[index].Type : null)).ToImmutableArray();
                if (method.IsPanic)
                    return Fail(syntax, "The panic handler cannot be called directly.");
                if (arguments.Length != method.Parameters.Length)
                    return Fail(syntax, "Incorrect argument count.");
                return new BoundCall(syntax.Location, method, arguments);
            }
        }
        foreach (var argument in syntax.Arguments)
            BindExpression(argument);
        return Fail(syntax, "C-004 requires a qualified call to an ordinary static method.");
    }

    private Symbol? FindMember(StaticClassSymbol owner, string name, SourceLocation location, bool report)
    {
        var symbol = owner.Members.GetValueOrDefault(name);
        bool visible = owner == _owner || symbol is MethodSymbol { IsPublic: true } or ConstantSymbol { IsPublic: true };
        if (symbol is null || visible)
            return symbol;
        if (report)
            Report(location, $"'{owner.Name}.{name}' is inaccessible.");
        return null;
    }

    private static bool IsComparison(TokenKind op) => op is TokenKind.EqualsEquals or TokenKind.BangEquals or
        TokenKind.Less or TokenKind.LessEquals or TokenKind.Greater or TokenKind.GreaterEquals;

    private readonly Dictionary<ExpressionSyntax, PrimitiveType?> _probed = new(ReferenceEqualityComparer.Instance);

    private PrimitiveType? Probe(ExpressionSyntax syntax, int depth = 0)
    {
        syntax = Unwrap(syntax);
        if (depth > 220)
            return null;
        if (_probed.TryGetValue(syntax, out var type))
            return type;
        type = syntax switch
        {
            LiteralSyntax { Token.Kind: TokenKind.TrueKeyword or TokenKind.FalseKeyword } => Boolean,
            NameSyntax name => (_scope.Find(Text(name.Name)) ?? _module.GetValueOrDefault(Text(name.Name))) switch
            {
                VariableSymbol variable => variable.Type,
                ConstantSymbol constant => constant.ResolvedType,
                _ => null,
            },
            CastSyntax { Type: PrimitiveTypeSyntax primitive } => _types.Find(Text(primitive.Keyword)),
            CastSyntax { Type: NamedTypeSyntax named } => _types.Find(Text(named.Name)),
            UnarySyntax { Operator.Kind: TokenKind.Bang } => Boolean,
            UnarySyntax unary => Probe(unary.Operand, depth + 1),
            BinarySyntax binary when IsComparison(binary.Operator.Kind) ||
                binary.Operator.Kind is TokenKind.AmpersandAmpersand or TokenKind.PipePipe => Boolean,
            BinarySyntax binary => ProbeArithmetic(binary, depth),
            ConditionalSyntax conditional => Probe(conditional.WhenTrue, depth + 1) ?? Probe(conditional.WhenFalse, depth + 1),
            MemberSyntax member => ProbeMember(member, depth),
            InvocationSyntax { Callee: var callee } when Unwrap(callee) is MemberSyntax member &&
                Unwrap(member.Receiver) is NameSyntax name => ProbeCall(Text(name.Name), Text(member.Name)),
            _ => null,
        };
        _probed.Add(syntax, type);
        return type;
    }

    private PrimitiveType? ProbeCall(string qualifier, string member)
    {
        if (_types.Find(qualifier) is { } type)
            return type;
        return (_module.GetValueOrDefault(qualifier) as StaticClassSymbol)?.Members.GetValueOrDefault(member)
            is MethodSymbol method ? method.Result : null;
    }

    private PrimitiveType? ProbeArithmetic(BinarySyntax syntax, int depth)
    {
        var left = Probe(syntax.Left, depth + 1);
        var right = Probe(syntax.Right, depth + 1);
        if (left == _types["address"] && syntax.Operator.Kind == TokenKind.Minus)
            return right == left ? _types["isize"] : right is null ? null : left;
        return left ?? right;
    }

    private PrimitiveType? ProbeMember(MemberSyntax member, int depth)
    {
        if (Unwrap(member.Receiver) is NameSyntax qualifier)
        {
            var name = Text(qualifier.Name);
            if (_types.Find(name) is { } type)
                return TryPrimitiveMember(type, Text(member.Name))?.Type;
            if (_module.GetValueOrDefault(name) is StaticClassSymbol owner &&
                owner.Members.GetValueOrDefault(Text(member.Name)) is ConstantSymbol constant)
                return constant.ResolvedType;
        }
        if (Probe(member.Receiver, depth + 1) == _types["PanicInfo"])
        {
            return Text(member.Name) switch
            {
                "reason" => _types["PanicReason"], "location" or "message" => _types["address"],
                "messageLength" => _types["usize"], _ => null,
            };
        }
        return null;
    }

    private static BoundLiteral Literal(SourceLocation location, ConstantValue value) => new(location, value) { Constant = value };

    private BoundError UnsupportedExpression(ExpressionSyntax syntax)
    {
        Unsupported(syntax, "This expression");
        return new(syntax.Location, Error);
    }

    private BoundError Fail(SyntaxNode syntax, string message)
    {
        Report(syntax.Location, message);
        return new(syntax.Location, Error);
    }
}
