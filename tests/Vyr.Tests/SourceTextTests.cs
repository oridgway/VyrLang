// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Xunit;

namespace Vyr.Tests;

public sealed class SourceTextTests
{
    [Fact]
    public void CoordinatesUseUtf16AndCountCrLfAsOneBreak()
    {
        var source = LexerTests.Decode("😀\r\nx\ry\nz\t\r\n");
        Assert.Equal(new[] { 0, 4, 6, 8, 12 }, source.LineStarts);
        Assert.Equal(new LinePosition(0, 2), source.GetLinePosition(2));
        Assert.Equal(new LinePosition(0, 3), source.GetLinePosition(3));
        Assert.Equal(new LinePosition(1, 0), source.GetLinePosition(4));
        Assert.Equal(new LinePosition(3, 2), source.GetLinePosition(10));
        Assert.Equal(new LinePosition(4, 0), source.GetLinePosition(source.Length));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.GetLinePosition(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.GetLinePosition(source.Length + 1));
    }

    [Fact]
    public void OneLeadingBomIsConsumedAndLaterBomIsLexical()
    {
        // AUD-08.001.
        var identity = new SourceIdentity("test.vyr");
        var bytes = Encoding.UTF8.GetBytes("\uFEFF\uFEFFvar /*\uFEFF😀*/ \"\uFEFF\"");
        var source = Assert.IsType<SourceText>(SourceText.Decode(bytes, identity).Source);
        Assert.Same(identity, source.Identity);
        Assert.Equal("test.vyr", source.Path);
        Assert.True(source.HasUtf8Bom);
        Assert.Equal("\uFEFFvar /*\uFEFF😀*/ \"\uFEFF\"", source.Text);
        var result = Lexer.Lex(source);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Same(identity, diagnostic.Identity);
        var location = Assert.IsType<SourceLocation>(diagnostic.Location);
        Assert.Same(source, location.Source);
        Assert.Equal(new TextSpan(0, 1), location.Span);
        Assert.Equal(new LinePosition(0, 0), location.Start);
        Assert.Equal(new LinePosition(0, 1), location.End);
        Assert.Equal(TokenKind.VarKeyword, result.Tokens[1].Kind);
        Assert.Equal("\uFEFF", result.Tokens[2].DecodedText);
        var singleBom = LexerTests.Decode("\uFEFFvar");
        Assert.Empty(Lexer.Lex(singleBom).Diagnostics);
        Assert.Equal("var", singleBom.Text);
    }

    [Theory]
    [InlineData("80"), InlineData("C080"), InlineData("EDA080"), InlineData("F4908080")]
    [InlineData("E282"), InlineData("FF"), InlineData("FEFF")]
    public void MalformedUtf8IsRejectedEvenInsideCommentOrAssembly(string invalid)
    {
        // AUD-08.002; §2.1 applies to all source regions.
        foreach (var prefix in new[] { "", "// ", "/* ", "asm { ", "\"" })
        {
            byte[] bytes = [.. Encoding.UTF8.GetBytes(prefix), .. Convert.FromHexString(invalid)];
            var result = SourceText.Decode(bytes);
            Assert.Null(result.Source);
            Assert.Equal("VYR2001", result.Diagnostic?.Code);
            Assert.Equal(DiagnosticCategory.Source, result.Diagnostic?.Category);
            Assert.Equal(prefix.Length, result.Diagnostic?.ByteOffset);
            Assert.Null(result.Diagnostic?.Location);
        }
    }
}
