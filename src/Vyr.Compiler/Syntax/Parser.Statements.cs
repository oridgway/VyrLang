// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

internal sealed partial class Parser
{
    private BlockSyntax ParseBlock()
    {
        int start = Start;
        var statements = ImmutableArray.CreateBuilder<SyntaxNode>();
        if (!Enter())
            return new(AtSpan(start), []);
        try
        {
            if (!Expect(TokenKind.OpenBrace).IsMissing)
            {
                while (Kind is not (TokenKind.CloseBrace or TokenKind.EndOfFile or TokenKind.ElseKeyword or
                    TokenKind.CaseKeyword or TokenKind.DefaultKeyword or TokenKind.PublicKeyword or
                    TokenKind.PrivateKeyword or TokenKind.ProtectedKeyword) && !IsModuleBoundary())
                {
                    int previous = Start;
                    statements.Add(ParseStatement());
                    EnsureProgress(previous);
                }
                Expect(TokenKind.CloseBrace);
            }
            return new(AtSpan(start), statements.ToImmutable());
        }
        finally
        {
            _depth--;
        }
    }

    private SyntaxNode ParseStatement() => Kind switch
    {
        TokenKind.OpenBrace => ParseBlock(),
        TokenKind.VarKeyword or TokenKind.ReadonlyKeyword or TokenKind.VolatileKeyword => ParseVariable(semicolon: true),
        TokenKind.ConstKeyword => ParseConstant(false),
        TokenKind.AssertKeyword => ParseAssertion(),
        TokenKind.IfKeyword => ParseIf(),
        TokenKind.SwitchKeyword => ParseSwitch(),
        TokenKind.WhileKeyword => ParseWhile(),
        TokenKind.ForKeyword => ParseFor(),
        TokenKind.BreakKeyword or TokenKind.ContinueKeyword or TokenKind.ReturnKeyword or
            TokenKind.FailKeyword or TokenKind.YieldKeyword or TokenKind.DiscardKeyword => ParseTransfer(semicolon: true),
        TokenKind.ConstructKeyword => ParseConstruct(),
        TokenKind.SuperKeyword when Peek(1).Kind == TokenKind.OpenParen => ParseConstruct(),
        TokenKind.ReleaseKeyword => ParseRelease(semicolon: true),
        TokenKind.DeferKeyword => ParseDefer(),
        TokenKind.AsmKeyword => ParseInlineAssembly(),
        _ when CanStartExpression() => ParseAction(semicolon: true, allowIteration: true),
        _ => ParseUnexpectedStatement(),
    };

    private ErrorStatementSyntax ParseUnexpectedStatement()
    {
        int start = Start;
        Report("Expected a statement.");
        var token = Skip();
        return new(AtSpan(start), token);
    }

    private VariableSyntax ParseVariable(bool semicolon)
    {
        int start = Start;
        var qualifiers = ParseQualifiers();
        Expect(TokenKind.VarKeyword);
        var definitions = ParseOptionalDefinitions(DefinitionContext.Variable);
        var name = Name();
        TypeSyntax? type = null;
        bool raw = false;
        if (Match(TokenKind.Colon) is not null)
        {
            raw = Word("Storage");
            type = raw ? ParseStorageType() : ParseType();
        }
        ExpressionSyntax? value = null;
        if (!raw)
        {
            Expect(TokenKind.Equals);
            value = ParseInitializer();
        }
        else if (Match(TokenKind.Equals) is not null)
        {
            Report("A raw storage reservation cannot have an initializer.");
            value = ParseInitializer();
        }

        var acquisition = At(TokenKind.OnKeyword) ? ParseAcquisition() : null;
        if (acquisition is not null && value is NewSyntax { Acquisition: not null })
            Report("One construction cannot have two provider clauses.", acquisition.Span);
        if (semicolon)
            Expect(TokenKind.Semicolon);
        return new(AtSpan(start), name, qualifiers, definitions, type, value, acquisition);
    }

    private AssertionSyntax ParseAssertion()
    {
        int start = Start;
        Take();
        Expect(TokenKind.OpenBracket);
        ExpectWord("static");
        Expect(TokenKind.CloseBracket);
        Expect(TokenKind.OpenParen);
        var condition = ParseExpression();
        var message = Match(TokenKind.Comma) is null ? null : Expect(TokenKind.TextLiteral);
        Expect(TokenKind.CloseParen);
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), condition, message);
    }

    private ExpressionSyntax Condition()
    {
        Expect(TokenKind.OpenParen);
        var expression = ParseExpression();
        Expect(TokenKind.CloseParen);
        return expression;
    }

    private StatementSyntax ParseIf()
    {
        // Collect the else-if chain iteratively, then fold it back into nested nodes.
        var clauses = new List<(int Start, ExpressionSyntax Condition, BlockSyntax Body)>();
        StatementSyntax? last = null;
        do
        {
            int start = Start;
            Take();
            var condition = Condition();
            clauses.Add((start, condition, ParseBlock()));
            if (Match(TokenKind.ElseKeyword) is null)
                break;
            if (!At(TokenKind.IfKeyword))
            {
                last = ParseBlock();
                break;
            }
        }
        while (true);
        for (int index = clauses.Count - 1; index >= 0; index--)
        {
            var clause = clauses[index];
            last = new IfSyntax(AtSpan(clause.Start), clause.Condition, clause.Body, last);
        }
        return last!;
    }

    private SwitchSyntax ParseSwitch()
    {
        int start = Start;
        Take();
        var value = Condition();
        var arms = ImmutableArray.CreateBuilder<SwitchArmSyntax>();
        if (!Expect(TokenKind.OpenBrace).IsMissing)
        {
            bool hasDefault = false;
            while (Kind is TokenKind.CaseKeyword or TokenKind.DefaultKeyword)
            {
                int arm = Start;
                var keyword = Take();
                if (keyword.Kind == TokenKind.DefaultKeyword)
                {
                    if (hasDefault)
                        Report("A switch permits only one default arm.", keyword.Span);
                    hasDefault = true;
                }
                var values = keyword.Kind == TokenKind.CaseKeyword
                    ? List(() => ParseExpression(), TokenKind.Colon, allowEmpty: false) : [];
                Expect(TokenKind.Colon);
                var body = ParseBlock();
                arms.Add(new(AtSpan(arm), keyword, values, body));
            }
            Expect(TokenKind.CloseBrace);
        }
        return new(AtSpan(start), value, arms.ToImmutable());
    }

    private WhileSyntax ParseWhile()
    {
        int start = Start;
        Take();
        var condition = Condition();
        var body = ParseBlock();
        return new(AtSpan(start), condition, body);
    }

    private ForSyntax ParseFor()
    {
        int start = Start;
        Take();
        Expect(TokenKind.OpenParen);
        var initializer = Kind is TokenKind.VarKeyword or TokenKind.ReadonlyKeyword or TokenKind.VolatileKeyword
            ? ParseVariable(semicolon: false) : ParseAction(semicolon: false, assignmentRequired: true);
        Expect(TokenKind.Semicolon);
        var condition = ParseExpression();
        Expect(TokenKind.Semicolon);
        var update = At(TokenKind.DiscardKeyword)
            ? ParseTransfer(semicolon: false) : ParseAction(semicolon: false);
        Expect(TokenKind.CloseParen);
        var body = ParseBlock();
        return new(AtSpan(start), initializer, condition, update, body);
    }

    private TransferSyntax ParseTransfer(bool semicolon)
    {
        int start = Start;
        var keyword = Take();
        var value = keyword.Kind is TokenKind.BreakKeyword or TokenKind.ContinueKeyword
            ? null : ParseExpression(allowAbsence: keyword.Kind == TokenKind.ReturnKeyword);
        if (semicolon)
            Expect(TokenKind.Semicolon);
        return new(AtSpan(start), keyword, value);
    }

    private ConstructSyntax ParseConstruct()
    {
        int start = Start;
        var keyword = Take();
        SyntaxToken? field = null;
        if (keyword.Kind == TokenKind.ConstructKeyword)
        {
            Expect(TokenKind.ThisKeyword);
            Expect(TokenKind.Dot);
            field = Name();
        }
        var arguments = ParseArguments();
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), keyword, field, arguments);
    }

    private ReleaseSyntax ParseRelease(bool semicolon)
    {
        int start = Start;
        Take();
        var target = ParseExpression();
        Expect(TokenKind.OnKeyword);
        var provider = ParseExpression();
        if (semicolon)
            Expect(TokenKind.Semicolon);
        return new(AtSpan(start), target, provider);
    }

    private DeferSyntax ParseDefer()
    {
        int start = Start;
        Take();
        StatementSyntax action;
        if (At(TokenKind.ReleaseKeyword))
            action = ParseRelease(semicolon: false);
        else
        {
            int valueStart = Start;
            var value = ParseExpression();
            if (Unwrap(value) is not (MissingExpressionSyntax or InvocationSyntax))
                Report("Expected a deferred invocation.", value.Span);
            action = new ExpressionStatementSyntax(AtSpan(valueStart), value);
        }
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), action);
    }

    private StatementSyntax ParseAction(bool semicolon, bool allowIteration = false, bool assignmentRequired = false)
    {
        int start = Start;
        var expression = ParseExpression(context: allowIteration ? ExpressionContext.StopAtIteration : ExpressionContext.Ordinary);
        if (allowIteration && IsIterationSelector())
            return ParseIteration(expression);
        if (Match(TokenKind.Equals) is not null)
        {
            var value = ParseExpression(allowAbsence: true);
            if (semicolon)
                Expect(TokenKind.Semicolon);
            return new AssignmentSyntax(AtSpan(start), expression, value);
        }

        if (expression is not MissingExpressionSyntax && (assignmentRequired || !IsInvocation(expression)))
            Report(assignmentRequired ? "Expected a for initializer assignment." : "Expected an invocation or assignment.", expression.Span);
        if (semicolon)
            Expect(TokenKind.Semicolon);
        return new ExpressionStatementSyntax(AtSpan(start), expression);
    }

    private static bool IsInvocation(ExpressionSyntax expression)
    {
        while (true)
        {
            expression = Unwrap(expression);
            if (expression is not HandledSyntax handler)
                return expression is InvocationSyntax or AtomicSyntax or PanicSyntax;
            expression = handler.Operand;
        }
    }

    private bool IsIterationSelector()
    {
        if (!At(TokenKind.Dot) || !IsWord(Peek(1), "forEach") || Peek(2).Kind != TokenKind.OpenParen ||
            Peek(3).Kind != TokenKind.OpenParen)
            return false;

        int offset = 4;
        if (Peek(offset).Kind == TokenKind.Identifier && Peek(offset + 1).Kind == TokenKind.Comma)
            offset += 2;
        if (Peek(offset).Kind is TokenKind.ViewKeyword or TokenKind.WritableKeyword)
            offset++;
        return Peek(offset).Kind == TokenKind.Identifier && Peek(offset + 1).Kind == TokenKind.CloseParen &&
            Peek(offset + 2).Kind == TokenKind.OpenBrace;
    }

    private IterationSyntax ParseIteration(ExpressionSyntax receiver)
    {
        Take(); // dot
        Take(); // forEach
        Expect(TokenKind.OpenParen);
        Expect(TokenKind.OpenParen);
        SyntaxToken? index = null;
        if (At(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Comma)
        {
            index = Take();
            Take();
        }
        var mode = Kind is TokenKind.ViewKeyword or TokenKind.WritableKeyword ? Take() : null;
        var element = Name();
        Expect(TokenKind.CloseParen);
        var body = ParseBlock();
        Expect(TokenKind.CloseParen);
        Expect(TokenKind.Semicolon);
        return new(AtSpan(receiver.Span.Start), receiver, index, mode, element, body);
    }

    private InlineAssemblySyntax ParseInlineAssembly()
    {
        int start = Start;
        Take();
        var clauses = ImmutableArray.CreateBuilder<AssemblyClauseSyntax>();
        var operands = new HashSet<string>(StringComparer.Ordinal);
        while (Current.Contextual is ContextualKeyword.Input or ContextualKeyword.Output or
            ContextualKeyword.Inout or ContextualKeyword.Clobber)
        {
            int clause = Start;
            var keyword = Take();
            Expect(TokenKind.OpenParen);
            ImmutableArray<AssemblyOperandSyntax> bindings = [];
            ImmutableArray<SyntaxToken> clobbers = [];
            if (keyword.Contextual == ContextualKeyword.Clobber)
                clobbers = List(() => Expect(TokenKind.TextLiteral), TokenKind.CloseParen, allowEmpty: false);
            else
                bindings = List(() =>
                {
                    int operand = Start;
                    var name = Name();
                    if (!name.IsMissing && !operands.Add(Text(name).ToString()))
                        Report("Duplicate inline assembly operand.", name.Span);
                    Expect(TokenKind.Equals);
                    var value = ParseExpression();
                    return new AssemblyOperandSyntax(AtSpan(operand), name, value);
                }, TokenKind.CloseParen, allowEmpty: false);
            Expect(TokenKind.CloseParen);
            clauses.Add(new(AtSpan(clause), keyword, bindings, clobbers));
        }

        var body = ParseAssemblyBody(AssemblyMode.Inline);
        if (body.Raw is { } raw)
        {
            foreach (var reference in raw.Substitutions)
            {
                if (!operands.Contains(source.Slice(reference.Name).ToString()))
                    Report("Unknown inline assembly operand.", reference.Name);
            }
        }
        return new(AtSpan(start), clauses.ToImmutable(), body);
    }

    private AssemblyBodySyntax ParseAssemblyBody(AssemblyMode mode)
    {
        int start = Start;
        var open = Expect(TokenKind.OpenBrace);
        if (open.IsMissing)
            return new(AtSpan(start), open, null);
        RewindLookahead();
        var raw = _lexer.ReadAssemblyBody(open, mode);
        AppendToken(new(TokenKind.RawAssemblyText, raw.Span, [], IsMalformed: raw.IsMalformed));
        if (raw.ClosingBrace is { } close)
            AppendToken(new(TokenKind.CloseBrace, close, []));
        else
            _missing.Add(new(TokenKind.CloseBrace, new(_lexer.Position, 0), [], IsMissing: true));
        _index = _tokens.Count;
        _end = _lexer.Position;
        return new(AtSpan(start), open, raw);
    }

}
