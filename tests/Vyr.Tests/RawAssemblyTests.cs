// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Xunit;

namespace Vyr.Tests;

public sealed class RawAssemblyTests
{
    [Fact]
    public void InlineScanningShieldsCommentsAndQuotesAndBalancesRegisterLists()
    {
        // AUD-08.082 and lexical portion of HW-ASM-01.
        const string text = """
            asm {
              @ } ${comment}
              # { ${preprocessor}
              // } ${line}
              /* } ${block} */
              .ascii "quoted \" ${quoted} }"
              .ascii "multiline
                } ${quoted}"
              .byte '}'
              mov ${output}, #1; push {r4, lr}
              mov ${source}, #2
            }return
            """;
        var source = LexerTests.Decode(text);
        var lexer = new Lexer(source);
        Assert.Equal(TokenKind.AsmKeyword, lexer.ReadToken().Kind);
        var open = lexer.ReadToken();
        var raw = lexer.ReadAssemblyBody(open, AssemblyMode.Inline);
        Assert.False(raw.IsMalformed);
        Assert.Empty(lexer.Diagnostics);
        Assert.Equal(new[] { "output", "source" },
            raw.Substitutions.Select(sub => source.Slice(sub.Name).ToString()));
        Assert.Equal(new[] { "${output}", "${source}" },
            raw.Substitutions.Select(sub => source.Slice(sub.Span).ToString()));
        Assert.Equal(text[(open.Span.End)..text.LastIndexOf('}')], source.Slice(raw.Span).ToString());
        Assert.Equal("}", source.Slice(raw.ClosingBrace!.Value).ToString());
        Assert.Equal(TokenKind.ReturnKeyword, lexer.ReadToken().Kind);
        Assert.Equal(TokenKind.EndOfFile, lexer.ReadToken().Kind);
    }

    [Fact]
    public void StandaloneScanningPreservesSubstitutionLikeText()
    {
        var source = LexerTests.Decode("{mov ${return}, ${} @ }\n } tail");
        var lexer = new Lexer(source);
        var raw = lexer.ReadAssemblyBody(lexer.ReadToken(), AssemblyMode.Standalone);
        Assert.Empty(raw.Substitutions);
        Assert.Empty(lexer.Diagnostics);
        Assert.Equal("mov ${return}, ${} @ }\n ", source.Slice(raw.Span).ToString());
        Assert.Equal(TokenKind.Identifier, lexer.ReadToken().Kind);
    }

    [Theory]
    [InlineData("{ ${} }", "VYR2113", true)]
    [InlineData("{ ${1bad} }", "VYR2113", true)]
    [InlineData("{ ${return} }", "VYR2113", true)]
    [InlineData("{ ${name ", "VYR2113", false)]
    [InlineData("{ push {r4, lr }", "VYR2110", false)]
    [InlineData("{ @ }", "VYR2110", false)]
    [InlineData("{ /* unfinished }", "VYR2111", false)]
    [InlineData("{ \"unfinished\n}", "VYR2112", false)]
    [InlineData("{ 'unfinished", "VYR2112", false)]
    public void RawScannerRecoversFromMalformedAndIncompleteInput(string text, string code, bool closes)
    {
        var lexer = new Lexer(LexerTests.Decode(text));
        var raw = lexer.ReadAssemblyBody(lexer.ReadToken(), AssemblyMode.Inline);
        Assert.True(raw.IsMalformed);
        Assert.Equal(closes, raw.ClosingBrace.HasValue);
        Assert.Contains(lexer.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.Equal(TokenKind.EndOfFile, lexer.ReadToken().Kind);
    }

    [Fact]
    public void EmptyAssemblyReturnsAnEmptySpan()
    {
        var lexer = new Lexer(LexerTests.Decode("{}"));
        var raw = lexer.ReadAssemblyBody(lexer.ReadToken(), AssemblyMode.Inline);
        Assert.Equal(new TextSpan(1, 0), raw.Span);
        Assert.Equal(new TextSpan(1, 1), raw.ClosingBrace);
        Assert.False(raw.IsMalformed);
    }
}
