// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lexing;

public sealed partial class Lexer(SourceText source)
{
    private readonly ImmutableArray<SourceDiagnostic>.Builder _diagnostics = ImmutableArray.CreateBuilder<SourceDiagnostic>();
    private int _position;

    internal (int Offset, int DiagnosticCount) SavePosition() => (_position, _diagnostics.Count);

    internal void RestorePosition((int Offset, int DiagnosticCount) checkpoint)
    {
        _position = checkpoint.Offset;
        _diagnostics.Count = checkpoint.DiagnosticCount;
    }

    public int Position => _position;
    public ImmutableArray<SourceDiagnostic> Diagnostics => _diagnostics.ToImmutable();

    public static LexResult Lex(SourceText source)
    {
        var lexer = new Lexer(source);
        var tokens = ImmutableArray.CreateBuilder<SyntaxToken>();
        SyntaxToken token;
        do
        {
            token = lexer.ReadToken();
            tokens.Add(token);
        }
        while (token.Kind != TokenKind.EndOfFile);

        return new(source, tokens.ToImmutable(), lexer.Diagnostics);
    }

    public SyntaxToken ReadToken()
    {
        var trivia = ReadTrivia();
        int start = _position;
        if (AtEnd)
            return Token(TokenKind.EndOfFile);
        if (LexicalFacts.IsIdentifierStart(Current))
        {
            do { _position++; }
            while (LexicalFacts.IsIdentifierPart(Current));

            var text = source.Slice(SpanFrom(start));
            var keyword = LexicalFacts.Keyword(text);
            var contextual = keyword == TokenKind.Identifier ? LexicalFacts.Contextual(text) : ContextualKeyword.None;
            return new(keyword, SpanFrom(start), trivia, contextual);
        }

        if (char.IsAsciiDigit(Current))
        {
            var kind = ReadNumber(out bool malformed);
            if (malformed)
                Report("VYR2102", "Malformed numeric literal.", SpanFrom(start));
            return Token(kind, malformed);
        }

        if (Current == '"')
        {
            string? value = ReadText();
            return new(TokenKind.TextLiteral, SpanFrom(start), trivia, DecodedText: value, IsMalformed: value is null);
        }

        if (Current == '\'')
        {
            SkipSingleQuotedText();
            Report("VYR2103", "Single-quoted text literals are prohibited.", SpanFrom(start));
            return Token(TokenKind.Bad, true);
        }

        var (punctuation, width) = LexicalFacts.Punctuation(source.Text.AsSpan(start));
        if (punctuation == TokenKind.Bad)
        {
            _position += char.IsHighSurrogate(Current) ? 2 : 1;
            Report("VYR2101", "Unexpected character outside a comment, text literal or assembly body.", SpanFrom(start));
            return Token(punctuation, true);
        }

        _position += width;
        bool prohibited = LexicalFacts.IsProhibited(punctuation);
        if (prohibited)
            Report("VYR2104", "Compound assignment and increment/decrement are prohibited.", SpanFrom(start));
        return Token(punctuation, prohibited);

        SyntaxToken Token(TokenKind kind, bool malformed = false) =>
            new(kind, SpanFrom(start), trivia, IsMalformed: malformed);
    }

    private ImmutableArray<SyntaxTrivia> ReadTrivia()
    {
        ImmutableArray<SyntaxTrivia>.Builder? trivia = null;
        while (!AtEnd)
        {
            int start = _position;
            TriviaKind kind;
            bool unterminated = false;
            if (Current is ' ' or '\t' or '\r' or '\n')
            {
                kind = TriviaKind.Whitespace;
                do { _position++; }
                while (Current is ' ' or '\t' or '\r' or '\n');
            }
            else if (Matches("//"))
            {
                kind = TriviaKind.LineComment;
                SkipToLineEnd();
            }
            else if (Matches("/*"))
            {
                kind = Matches("/**") ? TriviaKind.DocumentationComment : TriviaKind.BlockComment;
                _position += 2;
                int depth = 1;
                while (depth != 0 && !AtEnd)
                {
                    if (Matches("/*"))
                    {
                        depth++;
                        _position += 2;
                    }
                    else if (Matches("*/"))
                    {
                        depth--;
                        _position += 2;
                    }
                    else
                    {
                        _position++;
                    }
                }

                unterminated = depth != 0;
                if (unterminated)
                    Report("VYR2105", "Unterminated block comment.", SpanFrom(start));
            }
            else
            {
                break;
            }

            (trivia ??= ImmutableArray.CreateBuilder<SyntaxTrivia>()).Add(new(kind, SpanFrom(start), unterminated));
        }

        return trivia?.ToImmutable() ?? [];
    }

    private TokenKind ReadNumber(out bool malformed)
    {
        var kind = TokenKind.IntegerLiteral;
        int radix = 10;
        if (Current == '0')
        {
            radix = Peek(1) switch { 'x' => 16, 'b' => 2, 'o' => 8, _ => 10 };
            if (radix != 10)
                _position += 2;
        }

        malformed = !ReadDigitRun(radix);
        if (radix == 10)
        {
            if (Current == '.' && char.IsAsciiDigit(Peek(1)))
            {
                _position++;
                kind = TokenKind.FloatLiteral;
                malformed |= !ReadDigitRun(10);
            }

            if (Current is 'e' or 'E')
            {
                _position++;
                kind = TokenKind.FloatLiteral;
                if (Current is '+' or '-')
                    _position++;
                malformed |= !ReadDigitRun(10);
            }
        }

        if (LexicalFacts.IsIdentifierPart(Current))
        {
            malformed = true;
            do { _position++; }
            while (LexicalFacts.IsIdentifierPart(Current));
        }

        return kind;
    }

    private bool ReadDigitRun(int radix)
    {
        bool previousWasDigit = false;
        bool valid = true;
        while (true)
        {
            if (LexicalFacts.DigitValue(Current) < radix)
            {
                previousWasDigit = true;
            }
            else if (Current == '_')
            {
                valid &= previousWasDigit;
                previousWasDigit = false;
            }
            else
            {
                return valid && previousWasDigit;
            }
            _position++;
        }
    }

    private string? ReadText()
    {
        int start = _position++;
        var value = new StringBuilder();
        bool valid = true;
        while (!AtEnd && !LexicalFacts.IsLineBreak(Current))
        {
            if (Current == '"')
            {
                _position++;
                return valid ? value.ToString() : null;
            }
            if (Current != '\\')
            {
                value.Append(Current);
                _position++;
                continue;
            }

            int escape = _position++;
            if (AtEnd || LexicalFacts.IsLineBreak(Current))
                break;

            char code = Current;
            _position++;
            switch (code)
            {
                case 'n': value.Append('\n'); break;
                case 'r': value.Append('\r'); break;
                case 't': value.Append('\t'); break;
                case '0': value.Append('\0'); break;
                case '\\': value.Append('\\'); break;
                case '"': value.Append('"'); break;
                case 'u' when ReadUnicodeEscape(out var rune): value.Append(rune.ToString()); break;
                default:
                    Report("VYR2106", "Invalid text escape.", SpanFrom(escape));
                    valid = false;
                    break;
            }
        }

        Report("VYR2107", "Unterminated text literal.", SpanFrom(start));
        return null;
    }

    private bool ReadUnicodeEscape(out Rune rune)
    {
        rune = default;
        if (Current != '{')
            return false;

        _position++;
        int digits = 0;
        int value = 0;
        while (char.IsAsciiHexDigit(Current))
        {
            if (++digits <= 6)
                value = 16 * value + LexicalFacts.DigitValue(Current);
            _position++;
        }

        if (Current != '}')
            return false;
        _position++;
        return digits is >= 1 and <= 6 && Rune.TryCreate(value, out rune);
    }

    private void SkipSingleQuotedText()
    {
        _position++;
        while (!AtEnd && !LexicalFacts.IsLineBreak(Current))
        {
            char c = Current;
            _position++;
            if (c == '\'')
                break;
            if (c == '\\' && !AtEnd && !LexicalFacts.IsLineBreak(Current))
                _position++;
        }
    }

    private bool AtEnd => _position == source.Length;
    private char Current => Peek(0);
    private char Peek(int ahead) => ahead < source.Length - _position ? source.Text[_position + ahead] : '\0';
    private bool Matches(string text) => source.Text.AsSpan(_position).StartsWith(text, StringComparison.Ordinal);
    private TextSpan SpanFrom(int start) => new(start, _position - start);

    private void SkipToLineEnd()
    {
        while (!AtEnd && !LexicalFacts.IsLineBreak(Current))
            _position++;
    }

    private void Report(string code, string message, TextSpan span) =>
        _diagnostics.Add(new(code, DiagnosticSeverity.Error, DiagnosticCategory.Lexical,
            message, source.Identity, new SourceLocation(source, span)));
}
