// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lexing;

public enum AssemblyMode { Inline, Standalone }

public readonly record struct AssemblySubstitution(TextSpan Span, TextSpan Name);

public sealed record RawAssemblyBody(
    TextSpan Span,
    TextSpan? ClosingBrace,
    ImmutableArray<AssemblySubstitution> Substitutions,
    bool IsMalformed);

public sealed partial class Lexer
{
    // The parser chooses this mode after consuming the opening brace, before reading
    // any tokens inside it. The cursor resumes directly after the closing brace.
    public RawAssemblyBody ReadAssemblyBody(SyntaxToken openingBrace, AssemblyMode mode)
    {
        if (openingBrace.Kind != TokenKind.OpenBrace || openingBrace.Span.Length != 1 ||
            openingBrace.Span.End != _position || source.Text[openingBrace.Span.Start] != '{')
            throw new ArgumentException("Expected the opening brace immediately before the lexer cursor.", nameof(openingBrace));

        int start = _position;
        int initialDiagnosticCount = _diagnostics.Count;
        int depth = 1;
        bool atLineStart = true;
        var substitutions = ImmutableArray.CreateBuilder<AssemblySubstitution>();
        while (!AtEnd)
        {
            if (LexicalFacts.IsLineBreak(Current))
            {
                _position++;
                atLineStart = true;
                continue;
            }
            if (Current is ' ' or '\t')
            {
                _position++;
                continue;
            }
            if (Current == '@' || Matches("//") || (atLineStart && Current == '#'))
            {
                SkipToLineEnd();
                continue;
            }
            if (Matches("/*"))
            {
                int comment = _position;
                _position += 2;
                while (!AtEnd && !Matches("*/"))
                {
                    atLineStart |= LexicalFacts.IsLineBreak(Current);
                    _position++;
                }

                if (AtEnd)
                    Report("VYR2111", "Unterminated assembler comment.", SpanFrom(comment));
                else
                    _position += 2;
                continue;
            }

            atLineStart = false;
            if (Current is '"' or '\'')
            {
                SkipAssemblyQuote();
                continue;
            }
            if (mode == AssemblyMode.Inline && Matches("${"))
            {
                var substitution = ReadSubstitution();
                if (substitution is { } valid)
                    substitutions.Add(valid);
                continue;
            }
            if (Current == '{')
                depth++;
            else if (Current == '}' && --depth == 0)
            {
                var body = SpanFrom(start);
                var close = new TextSpan(_position++, 1);
                return new(body, close, substitutions.ToImmutable(), _diagnostics.Count != initialDiagnosticCount);
            }
            _position++;
        }

        Report("VYR2110", "Unterminated assembly body or unbalanced assembly braces.", openingBrace.Span);
        return new(SpanFrom(start), null, substitutions.ToImmutable(), true);
    }

    private void SkipAssemblyQuote()
    {
        int start = _position;
        char quote = Current;
        _position++;
        while (!AtEnd && (quote == '"' || !LexicalFacts.IsLineBreak(Current)))
        {
            char c = Current;
            _position++;
            if (c == quote)
                return;
            if (c == '\\' && !AtEnd)
            {
                if (Current == '\r' && Peek(1) == '\n')
                    _position++;
                _position++;
            }
        }
        Report("VYR2112", "Unterminated assembler quoted literal.", SpanFrom(start));
    }

    private AssemblySubstitution? ReadSubstitution()
    {
        int start = _position;
        _position += 2;
        int nameStart = _position;
        bool beginsWithIdentifier = LexicalFacts.IsIdentifierStart(Current);
        while (LexicalFacts.IsIdentifierPart(Current))
            _position++;
        var name = SpanFrom(nameStart);

        if (Current == '}')
        {
            _position++;
            if (beginsWithIdentifier && LexicalFacts.Keyword(source.Slice(name)) == TokenKind.Identifier)
                return new(SpanFrom(start), name);
        }

        Report("VYR2113", "Expected a non-reserved ASCII identifier in assembly substitution.", SpanFrom(start));
        return null;
    }
}
