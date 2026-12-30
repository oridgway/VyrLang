// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Xunit;

namespace Vyr.Tests;

public sealed class LexerTests
{
    [Fact]
    public void ReservedKeywordInventoryMatchesSection24()
    {
        const string words = """
            import export var const class interface allocator aspect signal type layout enum readonly volatile public private protected padding
            function constructor this extends implements super new construct on release defer asm
            if else switch case default while for break continue return fail failed yield discard
            assert view writable addr at as void never uninitialized true false
            """;
        var expected = words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var result = Lex(words);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(expected.Select(word => word + "keyword"),
            WithoutEof(result).Select(token => token.Kind.ToString().ToLowerInvariant()));
        Assert.Equal(Enum.GetValues<TokenKind>().Count(kind => kind.ToString().EndsWith("Keyword", StringComparison.Ordinal)),
            expected.Length);
    }

    [Fact]
    public void ContextualWordsRemainIdentifiersAndClassificationUsesWholeExactSpelling()
    {
        // AUD-08.004 and lexical part of L-001.1.
        const string words = """
            static abstract final inline noinline native extern entry panic voidable get set override error failable from before after
            alignment section replace embedded capacity length input output inout clobber
            """;
        var result = Lex(words);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
            WithoutEof(result).Select(token => token.Contextual.ToString().ToLowerInvariant()));
        Assert.All(WithoutEof(result), token => Assert.Equal(TokenKind.Identifier, token.Kind));
        Assert.Equal(Enum.GetValues<ContextualKeyword>().Length - 1, WithoutEof(result).Length);

        result = Lex("returnValue Return inlineName Inline _var class2 null fill let link symbol naked destroy destructor virtual aspects u8 Atomic Array Error");
        Assert.Empty(result.Diagnostics);
        Assert.All(WithoutEof(result), token =>
        {
            Assert.Equal(TokenKind.Identifier, token.Kind);
            Assert.Equal(ContextualKeyword.None, token.Contextual);
        });
    }

    [Fact]
    public void AllPunctuationHasABoundaryAndProhibitedFormsKeepTheirSpans()
    {
        const string text = "() [] {} . .. , : ; ? + - * / % & | ^ ~ ! < > = << >> <= >= == != && || += -= *= /= %= &= |= ^= <<= >>= ++ --";
        TokenKind[] expected = [
            TokenKind.OpenParen, TokenKind.CloseParen, TokenKind.OpenBracket, TokenKind.CloseBracket,
            TokenKind.OpenBrace, TokenKind.CloseBrace, TokenKind.Dot, TokenKind.DotDot, TokenKind.Comma,
            TokenKind.Colon, TokenKind.Semicolon, TokenKind.Question, TokenKind.Plus, TokenKind.Minus,
            TokenKind.Star, TokenKind.Slash, TokenKind.Percent, TokenKind.Ampersand, TokenKind.Pipe,
            TokenKind.Caret, TokenKind.Tilde, TokenKind.Bang, TokenKind.Less, TokenKind.Greater,
            TokenKind.Equals, TokenKind.ShiftLeft, TokenKind.ShiftRight, TokenKind.LessEquals,
            TokenKind.GreaterEquals, TokenKind.EqualsEquals, TokenKind.BangEquals, TokenKind.AmpersandAmpersand,
            TokenKind.PipePipe, TokenKind.PlusEquals, TokenKind.MinusEquals, TokenKind.StarEquals, TokenKind.SlashEquals,
            TokenKind.PercentEquals, TokenKind.AmpersandEquals, TokenKind.PipeEquals, TokenKind.CaretEquals,
            TokenKind.ShiftLeftEquals, TokenKind.ShiftRightEquals, TokenKind.PlusPlus, TokenKind.MinusMinus
        ];
        var result = Lex(text);
        Assert.Equal(expected, WithoutEof(result).Select(token => token.Kind));
        Assert.Equal(Enum.GetValues<TokenKind>().Count(kind => !kind.ToString().EndsWith("Keyword", StringComparison.Ordinal)) - 7,
            expected.Length);
        // L-003.14–15. These remain distinct malformed tokens under longest match.
        Assert.Equal(12, result.Diagnostics.Length);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal("VYR2104", diagnostic.Code));
        Assert.Equal(result.Diagnostics.Select(diagnostic => diagnostic.Location!.Value.Span),
            result.Tokens.Where(token => token.IsMalformed).Select(token => token.Span));
        AssertLossless(result);
    }

    [Fact]
    public void LongestMatchPreservesRangesAndShiftsWithoutTypeContext()
    {
        var result = Lex("1..4 1.25..4 Array<Slice<u8>> a>>b >>=>> >=>= 1.member 1._5 .5 1. 1/*x*/as u32");
        Assert.Empty(result.Diagnostics.Where(d => d.Code != "VYR2104"));
        Assert.Equal(new[] { "1", "..", "4", "1.25", "..", "4", "Array", "<", "Slice", "<", "u8", ">>",
            "a", ">>", "b", ">>=", ">>", ">=", ">=", "1", ".", "member", "1", ".", "_5", ".", "5", "1", ".",
            "1", "as", "u32" }, Spellings(result));
    }

    [Theory]
    [InlineData("0", TokenKind.IntegerLiteral)]
    [InlineData("089", TokenKind.IntegerLiteral)]
    [InlineData("0xFF_a0", TokenKind.IntegerLiteral)]
    [InlineData("0b1_00", TokenKind.IntegerLiteral)]
    [InlineData("0o7_10", TokenKind.IntegerLiteral)]
    [InlineData("1.2_5e+1_0", TokenKind.FloatLiteral)] // AUD-08.005
    [InlineData("1_2.0", TokenKind.FloatLiteral)]
    [InlineData("1E-0_9", TokenKind.FloatLiteral)]
    [InlineData("1e100000000000000000000000", TokenKind.FloatLiteral)]
    [InlineData("999999999999999999999999999999999999", TokenKind.IntegerLiteral)]
    public void NumberGrammarDoesNotResolveTypeOrRepresentability(string text, TokenKind kind)
    {
        var result = Lex(text);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(kind, Assert.Single(WithoutEof(result)).Kind);
        Assert.Equal([text], Spellings(result));
    }

    [Theory]
    [InlineData("1as"), InlineData("0b102"), InlineData("0xFFu8")] // AUD-08.003
    [InlineData("1__000"), InlineData("0x_FF")] // L-002.29
    [InlineData("1e_2"), InlineData("1.2_e0")] // AUD-08.005 numeric-run rules
    [InlineData("0x"), InlineData("0Xff"), InlineData("0o8"), InlineData("0b_")]
    [InlineData("1_"), InlineData("1e"), InlineData("1E+"), InlineData("1e--")]
    public void MalformedNumericsReportAndRecover(string literal)
    {
        var result = Lex(literal + " ; return");
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("VYR2102", error.Code);
        Assert.True(result.Tokens[0].IsMalformed);
        Assert.Equal(result.Tokens[0].Span, error.Location!.Value.Span);
        Assert.Equal(TokenKind.ReturnKeyword, result.Tokens[^2].Kind);
        AssertLossless(result);
    }

    [Fact]
    public void LeadingSignsAreTokensAndExponentSignsBelongToTheLiteral()
    {
        var result = Lex("-1 +2.5 -3e-2 +4E+2 _5");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(new[] { "-", "1", "+", "2.5", "-", "3e-2", "+", "4E+2", "_5" }, Spellings(result));
    }

    [Theory]
    [InlineData("\"\"", "")]
    [InlineData("\"A\\0B\"", "A\0B")] // L-009.5; L-002.17a / L-008.26
    [InlineData("\"\\n\\r\\t\\\\\\\"\"", "\n\r\t\\\"")]
    [InlineData("\"\\u{0}\\u{e9}\\u{1F600}\\u{10FFFF}\"", "\0é😀\U0010FFFF")]
    [InlineData("\"e\u0301é\uFEFF\0\u2029\"", "e\u0301é\uFEFF\0\u2029")]
    public void TextEscapesDecodeWithoutNormalisingScalars(string text, string value)
    {
        var result = Lex(text);
        Assert.Empty(result.Diagnostics);
        var token = Assert.Single(WithoutEof(result));
        Assert.Equal(TokenKind.TextLiteral, token.Kind);
        Assert.Equal(value, token.DecodedText);
        AssertLossless(result);
    }

    [Theory]
    [InlineData("""'A'""", "VYR2103")]
    [InlineData("\"\\q\"", "VYR2106")]
    [InlineData("\"\\'\"", "VYR2106")]
    [InlineData("\"\\u{D800}\"", "VYR2106")]
    [InlineData("\"\\u{110000}\"", "VYR2106")]
    [InlineData("\"\\u{0000000}\"", "VYR2106")]
    [InlineData("\"\\u{}\"", "VYR2106")]
    [InlineData("\"\\u{0x1}\"", "VYR2106")]
    [InlineData("\"\\u{+1}\"", "VYR2106")]
    [InlineData("\"\\u{A_B}\"", "VYR2106")]
    [InlineData("\"\\u{A B}\"", "VYR2106")]
    [InlineData("\"\\u{123\"", "VYR2106")]
    [InlineData("\"\\u123\"", "VYR2106")]
    [InlineData("\"unfinished\\", "VYR2107")]
    [InlineData("\"unfinished", "VYR2107")]
    public void MalformedTextPreservesSourceAndResumesAtALineBreak(string text, string code)
    {
        var result = Lex(text + "\r\nreturn");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.True(result.Tokens[0].IsMalformed);
        Assert.Null(result.Tokens[0].DecodedText);
        Assert.Equal(TokenKind.ReturnKeyword, result.Tokens[^2].Kind);
        AssertLossless(result);
    }

    [Fact]
    public void NestedAndDocumentationTriviaAreRetainedAndSeparateTokens()
    {
        // L-001, AUD-08.003 and AUD-08.078.
        var result = Lex("1/* x /** nested /* x */ doc */ x */as /**/u32\r\n/** docs */ // EOF");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(new[] { "1", "as", "u32" }, Spellings(result));
        Assert.Equal(TriviaKind.BlockComment, Assert.Single(result.Tokens[1].LeadingTrivia).Kind);
        Assert.Equal(new[] { TriviaKind.Whitespace, TriviaKind.DocumentationComment },
            result.Tokens[2].LeadingTrivia.Select(trivia => trivia.Kind));
        Assert.Equal(new[] { TriviaKind.Whitespace, TriviaKind.DocumentationComment, TriviaKind.Whitespace, TriviaKind.LineComment },
            result.Tokens[^1].LeadingTrivia.Select(trivia => trivia.Kind));
        AssertLossless(result);
    }

    [Theory]
    [InlineData("/* outer"), InlineData("/* outer /* inner"), InlineData("/** doc /* nested */")]
    public void UnterminatedCommentsAreTriviaWithALexicalError(string text)
    {
        var result = Lex(text);
        Assert.Equal("VYR2105", Assert.Single(result.Diagnostics).Code);
        var eof = Assert.Single(result.Tokens);
        Assert.True(Assert.Single(eof.LeadingTrivia).IsUnterminated);
        AssertLossless(result);
    }

    [Theory]
    [InlineData(""), InlineData(" \t\r\n\n"), InlineData("\uFEFF")]
    public void EmptyAndWhitespaceInputStillHaveEof(string text)
    {
        var result = Lex(text);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(TokenKind.EndOfFile, Assert.Single(result.Tokens).Kind);
        AssertLossless(result);
    }

    [Fact]
    public void BadCharactersRecoverWithExactScalarSpans()
    {
        var result = Lex("a😀\u00A0\uFEFFé\0\v\f\u2028z");
        Assert.Equal(8, result.Diagnostics.Length);
        Assert.Equal(new TextSpan(1, 2), result.Diagnostics[0].Location!.Value.Span);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal(DiagnosticCategory.Lexical, diagnostic.Category));
        Assert.Equal("z", Spellings(result)[^1]);
        AssertLossless(result);
    }

    [Fact]
    public void SourceFixtureAndMixedInvalidInputsRoundTrip()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "lexical", "mixed.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(path).Source);
        var fixture = Lexer.Lex(source);
        Assert.Empty(fixture.Diagnostics);
        AssertLossless(fixture);

        var random = new Random(212);
        string[] pieces = ["0", "e", "...", "0b", "_", "'", "\r", "\n", "\\", "\uFEFF", "😀", "\0", "/*", "*/", "\"", "class", " "];
        for (int i = 0; i < 200; i++)
            AssertLossless(Lex(string.Concat(Enumerable.Range(0, 40).Select(_ => pieces[random.Next(pieces.Length)]))));
    }

    internal static SourceText Decode(string text) =>
        Assert.IsType<SourceText>(SourceText.Decode(Encoding.UTF8.GetBytes(text)).Source);

    private static LexResult Lex(string text) => Lexer.Lex(Decode(text));
    private static SyntaxToken[] WithoutEof(LexResult result) => result.Tokens.SkipLast(1).ToArray();
    private static string[] Spellings(LexResult result) =>
        WithoutEof(result).Select(token => result.Source.Slice(token.Span).ToString()).ToArray();

    private static void AssertLossless(LexResult result)
    {
        Assert.Equal(TokenKind.EndOfFile, result.Tokens[^1].Kind);
        Assert.Equal(new TextSpan(result.Source.Length, 0), result.Tokens[^1].Span);
        var output = new StringBuilder();
        foreach (var token in result.Tokens)
        {
            foreach (var trivia in token.LeadingTrivia)
                Append(trivia.Span);
            Append(token.Span);
        }
        Assert.Equal(result.Source.Text, output.ToString());

        void Append(TextSpan span)
        {
            Assert.Equal(output.Length, span.Start);
            output.Append(result.Source.Slice(span));
        }
    }
}
