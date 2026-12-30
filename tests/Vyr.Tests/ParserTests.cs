// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;
using Xunit;

namespace Vyr.Tests;

public sealed class ParserTests
{
    [Theory]
    [InlineData("declarations.vyr")]
    [InlineData("statements.vyr")]
    public void RepresentativeModulesKeepAllSourceAndChildren(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "syntax", fixture);
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(path).Source);
        var tree = SyntaxTree.Parse(source);
        Assert.Empty(tree.Diagnostics);
        Assert.Empty(tree.MissingTokens);
        Assert.Empty(tree.SkippedTokens);
        AssertLossless(tree);
        Assert.NotEmpty(tree.Root.Items);
        foreach (var node in Descendants(tree.Root))
        {
            Assert.Same(source, node.Location.Source);
            Assert.All(node.Children, child =>
            {
                Assert.InRange(child.Span.Start, node.Span.Start, node.Span.End);
                Assert.InRange(child.Span.End, node.Span.Start, node.Span.End);
            });
        }
    }

    [Fact]
    public void Aud08005ParsesAsIntegerMemberAccess()
    {
        var tree = Parse("const x = 1._5;");
        Assert.Empty(tree.Diagnostics);
        var member = Assert.IsType<MemberSyntax>(Assert.IsType<ConstantSyntax>(Assert.Single(tree.Root.Items)).Value);
        Assert.Equal("_5", tree.Source.Slice(member.Name.Span).ToString());
        Assert.Equal(TokenKind.IntegerLiteral, Assert.IsType<LiteralSyntax>(member.Receiver).Token.Kind);
        Assert.Equal("1._5", tree.Source.Slice(member.Span).ToString());
        AssertLossless(tree);
    }

    [Fact]
    public void TypesSplitClosingAnglesAndExpressionsKeepShiftTokens()
    {
        var tree = Parse("const a: Array<function(): view Slice<u8>>[4] = source; const b = a >> 2;");
        Assert.Empty(tree.Diagnostics);
        var collection = Assert.IsType<CollectionTypeSyntax>(Assert.IsType<ConstantSyntax>(tree.Root.Items[0]).Type);
        var callable = Assert.IsType<CallableTypeSyntax>(collection.Element!.Type);
        var slice = Assert.IsType<CollectionTypeSyntax>(Assert.IsType<QualifiedTypeSyntax>(callable.ReturnType).Target);
        Assert.Equal("Slice<u8>", tree.Source.Slice(slice.Span).ToString());
        Assert.Equal("view Slice<u8>", tree.Source.Slice(callable.ReturnType.Span).ToString());
        Assert.Equal(TokenKind.ShiftRight, Assert.IsType<BinarySyntax>(Expression(tree, 1)).Operator.Kind);
        Assert.Equal(2, tree.Tokens.Count(token => token.Kind == TokenKind.ShiftRight));
        AssertLossless(tree);
    }

    [Fact]
    public void PrecedenceAndAssociativityFollowSection82()
    {
        var tree = Parse("const x = a || b && c == d < e | f ^ g & h >> i + j * -k as u32; const y = a - b - c; const z = a ? b : c ? d : e;");
        Assert.Empty(tree.Diagnostics);
        ExpressionSyntax spine = Expression(tree);
        foreach (var kind in new[] { TokenKind.PipePipe, TokenKind.AmpersandAmpersand, TokenKind.EqualsEquals,
                     TokenKind.Less, TokenKind.Pipe, TokenKind.Caret, TokenKind.Ampersand, TokenKind.ShiftRight,
                     TokenKind.Plus, TokenKind.Star })
        {
            var binary = Assert.IsType<BinarySyntax>(spine);
            Assert.Equal(kind, binary.Operator.Kind);
            spine = binary.Right;
        }
        Assert.IsType<UnarySyntax>(Assert.IsType<CastSyntax>(spine).Operand);
        Assert.IsType<BinarySyntax>(Assert.IsType<BinarySyntax>(Expression(tree, 1)).Left);
        Assert.IsType<ConditionalSyntax>(Assert.IsType<ConditionalSyntax>(Expression(tree, 2)).WhenFalse);
    }

    [Fact]
    public void AcquisitionsOwnFailureAndIntrinsicProviderStopsAtItsName()
    {
        var tree = Parse("""
            const a = new Task() on Memory.static.run();
            const b = new Task() on (getPool() failed (problem) { yield other; }) failed { yield replacement; };
            const c = view Slice<u8> at base + 1 length n * 2;
            const d = (view input).member;
            """);
        Assert.Empty(tree.Diagnostics);
        var call = Assert.IsType<InvocationSyntax>(Expression(tree));
        Assert.IsType<NewSyntax>(Assert.IsType<MemberSyntax>(call.Callee).Receiver);
        var construction = Assert.IsType<NewSyntax>(Expression(tree, 1));
        Assert.NotNull(construction.Acquisition!.Failure);
        Assert.IsType<HandledSyntax>(Assert.IsType<ParenthesizedSyntax>(construction.Acquisition.Provider).Expression);
        var mapping = Assert.IsType<MappingSyntax>(Expression(tree, 2));
        Assert.IsType<BinarySyntax>(mapping.Address);
        Assert.IsType<BinarySyntax>(mapping.Count);
        Assert.IsType<UnarySyntax>(Assert.IsType<ParenthesizedSyntax>(Assert.IsType<MemberSyntax>(Expression(tree, 3)).Receiver).Expression);
    }

    [Fact]
    public void InlineAndStandaloneAssemblyUseRawMode()
    {
        // HW-ASM-01, AUD-08.082. Substitutions are checked only for inline operands.
        var tree = Parse("""
            class Probe {
                public function[asm] raw(): void { .ascii "${raw} }" @ ' } /*
                    bx lr }
                public function run(): void {
                    asm input(source = 1) { mov ${source}, #1 @ " }
                        push {r4, lr} }
                    return void;
                }
            }
            """);
        Assert.Empty(tree.Diagnostics);
        AssertLossless(tree);
        Assert.Equal(2, tree.Tokens.Count(token => token.Kind == TokenKind.RawAssemblyText));
        var nodes = Descendants(tree.Root).OfType<AssemblyBodySyntax>().ToArray();
        Assert.Empty(nodes[0].Raw!.Substitutions);
        Assert.Single(nodes[1].Raw!.Substitutions);
    }

    [Theory]
    [InlineData("const x = void;")]
    [InlineData("const x = x == void < y;")]
    [InlineData("const x = x ? void : y;")]
    [InlineData("const x = a = b;")]
    [InlineData("const x = missing.failed;")]
    [InlineData("const x = Atomic<u8>.fence();")]
    [InlineData("const x = Atomic.load(a);")]
    [InlineData("const x = Atomic<Thing>.load(a);")]
    [InlineData("const x = Atomic<u8>.load(a, order, order);")]
    [InlineData("const x = Panic.raise(message);")]
    [InlineData("const x = obj.release;")]
    [InlineData("const x = f() failed {} void {};")]
    [InlineData("const x = (a + b) failed {};")]
    [InlineData("const x = new Task() on getPool() void {};")]
    [InlineData("import {} from \"Core/Test.vyr\";")]
    [InlineData("const a = 1; import { A } from \"Core/Test.vyr\";")]
    [InlineData("aspect A { before(): void {} before(): void {} }")]
    [InlineData("type A { padding 4; }")]
    [InlineData("enum E: boolean { a = 1, }")]
    [InlineData("class A { public function[inline, noinline] f(): void {} }")]
    [InlineData("class A { public function[inline,] f(): void {} }")]
    [InlineData("class A { public function[extern: name] f(): void; }")]
    [InlineData("class A { public signal[] s(); }")]
    [InlineData("class A { public constructor[inline]() {} }")]
    [InlineData("class A { public function f(): void { return; } }")]
    [InlineData("class A { public function f(): void { a + b; } }")]
    [InlineData("class A { public function f(): void { defer f() void {}; } }")]
    [InlineData("class A { public function f(): void { defer Atomic.fence(); } }")]
    [InlineData("class A { public function f(): void { for (; true; f()) {} } }")]
    [InlineData("class A { public function f(): void { switch(x) { default: {} default: {} } } }")]
    [InlineData("class A { public function f(): void { values.forEach((x) {}) } }")]
    [InlineData("class A { public function f(): void { asm { mov ${missing}, #1 } } }")]
    [InlineData("class A { public function f(): void { asm input(x=1) output(x=2) {} } }")]
    public void RejectsInvalidGrammarAndKeepsText(string text)
    {
        var tree = Parse(text);
        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Category == DiagnosticCategory.Syntax);
        AssertLossless(tree);
    }

    [Fact]
    public void RecoversIndependentErrorsAndFollowingDeclarations()
    {
        var tree = Parse("""
            import { A as } from "Core/A.vyr"
            class Broken {
                public function f(a: u8 b: u8): void {
                    var x: = ;
                    discard item.;
                    while (true) { return void; }
                public function next(): void {}
            }
            const Last = 3;
            """);
        Assert.True(tree.Diagnostics.Length >= 5);
        Assert.Equal(TokenKind.Semicolon, tree.MissingTokens[1].Kind);
        var methods = Descendants(tree.Root).OfType<FunctionSyntax>().ToArray();
        Assert.Equal(2, methods.Length);
        Assert.Equal(2, methods[0].Arguments.Length);
        Assert.Equal("next", tree.Source.Slice(methods[1].Name.Span).ToString());
        Assert.IsType<ConstantSyntax>(tree.Root.Items[^1]);
        Assert.Contains(Descendants(tree.Root), node => node is MissingTypeSyntax);
        Assert.Contains(Descendants(tree.Root), node => node is MissingExpressionSyntax);
        AssertLossless(tree);
    }

    [Fact]
    public void MissingArgumentCommaRetainsBothArgumentsAndLaterStatements()
    {
        var tree = Parse("class X { public function f(): void { call(a b); return void; } }");
        var call = Assert.Single(Descendants(tree.Root).OfType<InvocationSyntax>());
        Assert.Equal(2, call.Arguments.Length);
        Assert.Contains(tree.MissingTokens, token => token.Kind == TokenKind.Comma);
        Assert.Single(Descendants(tree.Root).OfType<TransferSyntax>());
        AssertLossless(tree);
    }

    [Fact]
    public void MappingTrialPreservesRawTokensInsideAnExtentHandler()
    {
        var tree = Parse("""
            const mapping = writable Array<u8>[size() void { asm { @ }
                nop } yield 4; }] at base;
            const fallback = view Array<u8>[size() void { asm { @ }
                nop } yield 4; }].SIZE;
            """);
        Assert.Empty(tree.Diagnostics);
        Assert.IsType<MappingSyntax>(Expression(tree));
        Assert.IsType<UnarySyntax>(Expression(tree, 1));
        Assert.Equal(2, tree.Tokens.Count(token => token.Kind == TokenKind.RawAssemblyText));
        AssertLossless(tree);
    }

    [Fact]
    public void EmptyDeepAndArbitrarilyDamagedSourcesTerminate()
    {
        Assert.Empty(Parse("").Diagnostics);
        var deep = Parse("const deep = " + new string('(', 650) + "1" + new string(')', 650) + "; const after = 2;");
        Assert.Contains(deep.Diagnostics, diagnostic => diagnostic.Code == "VYR2202");
        Assert.IsType<ConstantSyntax>(deep.Root.Items[^1]);
        AssertLossless(deep);

        string[] pieces = ["const", "(", "}", "{", "[", "public", "class", "Array<", "var", " ", ".", "asm", ":", "void", "view", ";", "if", "a", ">", "on", "\n", "/*"];
        var random = new Random(303);
        for (int i = 0; i < 300; i++)
        {
            var contents = string.Join(" ", Enumerable.Range(0, 90).Select(_ => pieces[random.Next(pieces.Length)]));
            AssertLossless(Parse("class X { public function f(): void { " + contents));
        }
    }

    private static SyntaxTree Parse(string text) => SyntaxTree.Parse(LexerTests.Decode(text));

    private static ExpressionSyntax Expression(SyntaxTree tree, int index = 0) =>
        Assert.IsType<ConstantSyntax>(tree.Root.Items[index]).Value!;

    private static IEnumerable<SyntaxNode> Descendants(SyntaxNode node)
    {
        var pending = new Stack<SyntaxNode>();
        pending.Push(node);
        while (pending.TryPop(out var next))
        {
            yield return next;
            foreach (var child in next.Children.Reverse())
                pending.Push(child);
        }
    }

    private static void AssertLossless(SyntaxTree tree)
    {
        var text = new StringBuilder();
        foreach (var token in tree.Tokens)
        {
            foreach (var trivia in token.LeadingTrivia)
                Append(trivia.Span);
            Append(token.Span);
        }
        Assert.Equal(tree.Source.Text, text.ToString());
        Assert.Equal(TokenKind.EndOfFile, tree.Tokens[^1].Kind);

        void Append(TextSpan span)
        {
            Assert.Equal(text.Length, span.Start);
            text.Append(tree.Source.Slice(span));
        }
    }
}
