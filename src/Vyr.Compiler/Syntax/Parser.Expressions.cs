// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;

namespace Vyr.Compiler.Syntax;

internal sealed partial class Parser
{
    [Flags]
    private enum ExpressionContext { Ordinary = 0, StopAtFailure = 1, StopAtIteration = 2 }

    private ExpressionSyntax ParseExpression(bool allowAbsence = false, ExpressionContext context = ExpressionContext.Ordinary)
    {
        int start = Start;
        if (!Enter())
            return new MissingExpressionSyntax(AtSpan(start));
        try
        {
            ExpressionSyntax condition;
            if (At(TokenKind.VoidKeyword))
            {
                var absence = ParseMarker();
                if (!IsEquality(Kind))
                {
                    if (!allowAbsence)
                        Report("The absence marker is not an expression here.", absence.Span);
                    return absence;
                }
                condition = ParseBinaryTail(absence, 1, context);
            }
            else
                condition = ParseBinary(1, context);

            if (Match(TokenKind.Question) is null)
                return condition;
            var whenTrue = ParseExpression(context: context);
            Expect(TokenKind.Colon);
            var whenFalse = ParseExpression(context: context);
            return new ConditionalSyntax(AtSpan(start), condition, whenTrue, whenFalse);
        }
        finally
        {
            _depth--;
        }
    }

    private ExpressionSyntax ParseBinary(int minPrecedence, ExpressionContext context) =>
        ParseBinaryTail(minPrecedence <= Precedence(TokenKind.EqualsEquals) &&
            At(TokenKind.VoidKeyword) && IsEquality(Peek(1).Kind) ? ParseMarker() : ParseCast(context),
            minPrecedence, context);

    private ExpressionSyntax ParseBinaryTail(ExpressionSyntax left, int minPrecedence, ExpressionContext context)
    {
        int start = left.Span.Start;
        int precedence;
        while ((precedence = Precedence(Kind)) >= minPrecedence)
        {
            var op = Take();
            ExpressionSyntax right;
            if (IsEquality(op.Kind) && At(TokenKind.VoidKeyword))
            {
                if (left is MarkerSyntax)
                    Report("A presence comparison needs an expression operand.");
                right = ParseMarker();
                if (Precedence(Kind) > precedence)
                    Report("The absence marker cannot be an operand of this operator.");
            }
            else
                right = ParseBinary(precedence + 1, context);
            left = new BinarySyntax(AtSpan(start), left, op, right);
        }
        return left;
    }

    private static bool IsEquality(TokenKind kind) => kind is TokenKind.EqualsEquals or TokenKind.BangEquals;

    private static int Precedence(TokenKind kind) => kind switch
    {
        TokenKind.PipePipe => 1,
        TokenKind.AmpersandAmpersand => 2,
        TokenKind.EqualsEquals or TokenKind.BangEquals => 3,
        TokenKind.Less or TokenKind.LessEquals or TokenKind.Greater or TokenKind.GreaterEquals => 4,
        TokenKind.Pipe => 5,
        TokenKind.Caret => 6,
        TokenKind.Ampersand => 7,
        TokenKind.ShiftLeft or TokenKind.ShiftRight => 8,
        TokenKind.Plus or TokenKind.Minus => 9,
        TokenKind.Star or TokenKind.Slash or TokenKind.Percent => 10,
        _ => 0,
    };

    private ExpressionSyntax ParseCast(ExpressionContext context)
    {
        var expression = ParseUnary(context);
        while (Match(TokenKind.AsKeyword) is not null)
        {
            var type = ParseType();
            expression = new CastSyntax(AtSpan(expression.Span.Start), expression, type);
        }
        return expression;
    }

    private ExpressionSyntax ParseUnary(ExpressionContext context)
    {
        int start = Start;
        if (Kind is not (TokenKind.Plus or TokenKind.Minus or TokenKind.Bang or TokenKind.Tilde or
            TokenKind.AddrKeyword or TokenKind.ViewKeyword or TokenKind.WritableKeyword))
            return ParsePostfix(context);
        if (!Enter())
            return new MissingExpressionSyntax(AtSpan(start));
        try
        {
            var op = Take();
            if (op.Kind is TokenKind.ViewKeyword or TokenKind.WritableKeyword &&
                ParseMapping(start, op, context) is { } mapping)
                return mapping;
            var operand = ParseUnary(context);
            return new UnarySyntax(AtSpan(start), op, operand);
        }
        finally
        {
            _depth--;
        }
    }

    private MappingSyntax? ParseMapping(int start, SyntaxToken mode, ExpressionContext context)
    {
        var head = TryMappingHead(() =>
        {
            var volatility = Match(TokenKind.VolatileKeyword);
            var type = ParseType(valueOnly: true, allowSlice: true);
            return Match(TokenKind.AtKeyword) is not null ? new MappingHead(type, volatility) : null;
        });
        if (head is null)
            return null;
        var address = ParseExpression(context: context);
        ExpressionSyntax? count = null;
        if (head.Type is CollectionTypeSyntax slice && Text(slice.Name).SequenceEqual("Slice"))
        {
            ExpectWord("length");
            count = ParseExpression(context: context);
        }
        return new MappingSyntax(AtSpan(start), mode, head.Volatility, head.Type, address, count);
    }

    private sealed record MappingHead(TypeSyntax Type, SyntaxToken? Volatility);

    private ExpressionSyntax ParsePostfix(ExpressionContext context)
    {
        int start = Start;
        var expression = ParsePrimary(context);
        while (expression is not MissingExpressionSyntax)
        {
            if (At(TokenKind.Dot))
            {
                if (context.HasFlag(ExpressionContext.StopAtIteration) && IsIterationSelector())
                    break;
                Take();
                bool release = expression is NameSyntax qualifier && Text(qualifier.Name).SequenceEqual("MemoryOrder") &&
                    At(TokenKind.ReleaseKeyword);
                var name = release ? Take() : Name();
                expression = new MemberSyntax(AtSpan(start), expression, name);
            }
            else if (At(TokenKind.OpenParen))
            {
                var arguments = ParseArguments();
                expression = new InvocationSyntax(AtSpan(start), expression, arguments);
            }
            else if (Match(TokenKind.OpenBracket) is not null)
            {
                var index = ParseSelection();
                Expect(TokenKind.CloseBracket);
                expression = new SelectionSyntax(AtSpan(start), expression, index);
            }
            else if (At(TokenKind.VoidKeyword) || At(TokenKind.FailedKeyword) && !context.HasFlag(ExpressionContext.StopAtFailure))
            {
                var handlers = ImmutableArray.CreateBuilder<HandlerSyntax>();
                if (At(TokenKind.VoidKeyword))
                {
                    if (context.HasFlag(ExpressionContext.StopAtFailure))
                        Report("Group a provider expression with its own handler.");
                    handlers.Add(ParseHandler());
                }
                if (At(TokenKind.FailedKeyword) && !context.HasFlag(ExpressionContext.StopAtFailure))
                    handlers.Add(ParseHandler());
                var target = Unwrap(expression);
                if (target is HandledSyntax or NewSyntax { Acquisition.Failure: not null })
                    Report("Repeated or out-of-order handler.", handlers[0].Span);
                else if (target is not (NameSyntax or InvocationSyntax or MemberSyntax or SelectionSyntax or NewSyntax))
                    Report("Expected an individual handler source.", expression.Span);
                expression = new HandledSyntax(AtSpan(start), expression, handlers.ToImmutable());
            }
            else
                break;
        }
        return expression;
    }

    private ExpressionSyntax ParsePrimary(ExpressionContext context)
    {
        int start = Start;
        switch (Kind)
        {
            case TokenKind.IntegerLiteral:
            case TokenKind.FloatLiteral:
            case TokenKind.TextLiteral:
            case TokenKind.TrueKeyword:
            case TokenKind.FalseKeyword:
                var literal = Take();
                return new LiteralSyntax(AtSpan(start), literal);
            case TokenKind.NewKeyword:
                return ParseNew(context);
            case TokenKind.OpenParen:
                Take();
                if (Kind is TokenKind.ViewKeyword or TokenKind.WritableKeyword &&
                    TryMappingHead(() => ParseMapping(Start, Take(), ExpressionContext.Ordinary)) is { } mapping)
                {
                    Expect(TokenKind.CloseParen);
                    return new ParenthesizedSyntax(AtSpan(start), mapping);
                }
                // A grouped name (including view of a name) can denote either
                // a value or a type qualification. Preserve its expression form.
                if (Kind == TokenKind.FunctionKeyword || Word("Array") || Word("String") ||
                    (Kind is TokenKind.ViewKeyword or TokenKind.WritableKeyword &&
                     (Peek(1).Kind is TokenKind.VolatileKeyword or TokenKind.FunctionKeyword ||
                      IsPrimitive(Peek(1)) || IsWord(Peek(1), "Slice") ||
                      IsWord(Peek(1), "Array") || IsWord(Peek(1), "String"))))
                {
                    var groupedType = ParseType();
                    Expect(TokenKind.CloseParen);
                    if (!At(TokenKind.Dot))
                        Report("Expected member selection on the type qualifier.");
                    return new TypeQualifierSyntax(AtSpan(start), groupedType);
                }
                var inner = ParseExpression();
                Expect(TokenKind.CloseParen);
                return new ParenthesizedSyntax(AtSpan(start), inner);
            case TokenKind.OpenBracket:
                Take();
                var elements = List(() => ParseExpression(allowAbsence: true), TokenKind.CloseBracket);
                Expect(TokenKind.CloseBracket);
                return new ArrayLiteralSyntax(AtSpan(start), elements);
            case TokenKind.OpenBrace:
                Take();
                var fields = List(ParseCompositeItem, TokenKind.CloseBrace);
                Expect(TokenKind.CloseBrace);
                return new CompositeLiteralSyntax(AtSpan(start), fields);
            case TokenKind.SuperKeyword:
                var super = Take();
                var receiver = new NameSyntax(AtSpan(start), super);
                Expect(TokenKind.Dot);
                var member = Name();
                return new MemberSyntax(AtSpan(start), receiver, member);
            case TokenKind.Identifier:
                if (Word("Atomic"))
                    return ParseAtomic();
                if (Word("Panic") && Peek(1).Kind == TokenKind.Dot)
                    return ParsePanic();
                if (Word("Array") || Word("String"))
                {
                    var type = ParseType();
                    if (!At(TokenKind.Dot))
                        Report("Expected member selection on the type qualifier.");
                    return new TypeQualifierSyntax(AtSpan(start), type);
                }
                goto case TokenKind.ThisKeyword;
            case TokenKind.ThisKeyword:
                var name = Take();
                return new NameSyntax(AtSpan(start), name);
            default:
                Missing(TokenKind.Identifier, "Expected an expression.");
                return new MissingExpressionSyntax(AtSpan(start));
        }
    }

    private LiteralSyntax ParseTextLiteral()
    {
        int start = Start;
        var token = Expect(TokenKind.TextLiteral);
        return new(AtSpan(start), token);
    }

    private MarkerSyntax ParseMarker()
    {
        int start = Start;
        var token = Take();
        return new(AtSpan(start), token);
    }

    private ExpressionSyntax ParseInitializer() => At(TokenKind.UninitializedKeyword) ? ParseMarker() : ParseExpression(allowAbsence: true);

    private CompositeItemSyntax ParseCompositeItem()
    {
        int start = Start;
        var name = Name();
        Expect(TokenKind.Colon);
        var value = ParseExpression();
        return new(AtSpan(start), name, value);
    }

    private ExpressionSyntax ParseSelection()
    {
        int start = Start;
        var first = At(TokenKind.DotDot) ? null : ParseExpression();
        if (Match(TokenKind.DotDot) is null)
            return first!;
        var last = At(TokenKind.CloseBracket) ? null : ParseExpression();
        return new RangeSyntax(AtSpan(start), first, last);
    }

    private bool CanStartExpression() => Kind is
        TokenKind.Identifier or TokenKind.IntegerLiteral or TokenKind.FloatLiteral or TokenKind.TextLiteral or
        TokenKind.TrueKeyword or TokenKind.FalseKeyword or TokenKind.ThisKeyword or TokenKind.SuperKeyword or
        TokenKind.NewKeyword or TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.OpenBrace or
        TokenKind.Plus or TokenKind.Minus or TokenKind.Bang or TokenKind.Tilde or TokenKind.AddrKeyword or
        TokenKind.ViewKeyword or TokenKind.WritableKeyword or TokenKind.VoidKeyword;

    private ImmutableArray<ExpressionSyntax> ParseArguments(bool allowAbsence = true)
    {
        Expect(TokenKind.OpenParen);
        var arguments = List(() => ParseExpression(allowAbsence), TokenKind.CloseParen,
            startsNext: () => Kind is TokenKind.Identifier or TokenKind.IntegerLiteral or
                TokenKind.FloatLiteral or TokenKind.TextLiteral or TokenKind.TrueKeyword or TokenKind.FalseKeyword);
        Expect(TokenKind.CloseParen);
        return arguments;
    }

    private NewSyntax ParseNew(ExpressionContext context)
    {
        int start = Start;
        Take();
        var parameters = ParseOptionalDefinitions(DefinitionContext.New);
        var type = ParseNamedType(allowId: false);
        var arguments = ParseArguments();
        var acquisition = At(TokenKind.OnKeyword) ? ParseAcquisition(context) : null;
        return new(AtSpan(start), parameters, type, arguments, acquisition);
    }

    private AcquisitionSyntax ParseAcquisition(ExpressionContext context = ExpressionContext.Ordinary)
    {
        int start = Start;
        Expect(TokenKind.OnKeyword);
        var provider = ParseProvider(context);
        var failed = At(TokenKind.FailedKeyword) && !context.HasFlag(ExpressionContext.StopAtFailure) ? ParseHandler() : null;
        return new(AtSpan(start), provider, failed);
    }

    private ExpressionSyntax ParseProvider(ExpressionContext context)
    {
        int start = Start;
        if (Word("Memory") && Peek(1).Kind == TokenKind.Dot &&
            (IsWord(Peek(2), "local") || IsWord(Peek(2), "static")))
        {
            var memory = Take();
            var receiver = new NameSyntax(AtSpan(start), memory);
            Take();
            var member = Take();
            return new MemberSyntax(AtSpan(start), receiver, member);
        }
        return ParseExpression(context: context | ExpressionContext.StopAtFailure);
    }

    private HandlerSyntax ParseHandler()
    {
        int start = Start;
        var keyword = Take();
        SyntaxToken? binding = null;
        if (keyword.Kind == TokenKind.FailedKeyword && Match(TokenKind.OpenParen) is not null)
        {
            binding = Name();
            Expect(TokenKind.CloseParen);
        }
        var body = ParseBlock();
        return new(AtSpan(start), keyword, binding, body);
    }

    private AtomicSyntax ParseAtomic()
    {
        int start = Start;
        Take();
        TypeSyntax? type = null;
        if (Match(TokenKind.Less) is not null)
        {
            if (!IsPrimitive(Current))
                Report("Expected a primitive atomic operand type.");
            type = ParsePrimitive();
            Greater();
        }
        Expect(TokenKind.Dot);
        var operation = Name();
        var args = ParseArguments(allowAbsence: false);
        int required = Text(operation) switch
        {
            "fence" when type is null => 0,
            "load" when type is not null => 1,
            "compareExchange" when type is not null => 3,
            "store" or "exchange" or "add" or "sub" or "fetchAdd" or "fetchSub" or
                "and" or "or" or "xor" or "fetchAnd" or "fetchOr" or "fetchXor" when type is not null => 2,
            _ => -1,
        };
        if (required < 0 || args.Length < required || args.Length > required + 1)
            Report("Invalid atomic operation form or argument count.", operation.Span);
        return new(AtSpan(start), type, operation, args);
    }

    private PanicSyntax ParsePanic()
    {
        int start = Start;
        Take();
        Expect(TokenKind.Dot);
        ExpectWord("raise");
        Expect(TokenKind.OpenParen);
        var message = Expect(TokenKind.TextLiteral);
        Expect(TokenKind.CloseParen);
        return new(AtSpan(start), message);
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedSyntax group)
            expression = group.Expression;
        return expression;
    }
}
