// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Targets;
using Xunit;

namespace Vyr.Tests;

public sealed class CompositeTests
{
    [Fact]
    public void OrdinaryAndExactRepresentationsUseDeclarationOrderAndTargetAlignment()
    {
        // §§5.1–5.5; CV-01 L-004.3–5/.11/.13/.15.
        var result = SemanticTests.Bind("""
            type Ordinary { first: u8; second: u32; last: u16; }
            layout Exact { first: u8; second: u32; padding 0; last: u16; padding 3; }
            type Nested { tag: u8; exact: Exact; word: u32; }
            layout Bytes { padding 0; padding 4; }
            const A: Ordinary = { first: 1, second: 2, last: 3 };
            const B: Exact = { first: 1, second: 2, last: 3 };
            const C: Nested = { tag: 1, exact: B, word: 4 };
            const P: Bytes = {};
            assert[static](Ordinary.SIZE == (12 as usize));
            assert[static](Ordinary.ALIGNMENT == (4 as usize));
            assert[static](Exact.offsetOf(second) == (1 as usize));
            assert[static](Exact.SIZE == (10 as usize));
            assert[static](Nested.offsetOf(word) == (12 as usize));
            assert[static](Nested.SIZE == (16 as usize));
            """);
        SemanticTests.Valid(result);
        var types = result.Program.Constants.Select(constant => constant.Value!.Value.Type).ToArray();
        Assert.Equal(new long[] { 12, 10, 16, 4 }, types.Select(type => result.Program.Types.Representation(type).Size));
        Assert.Equal(new long[] { 0, 4, 8 }, types[0].Nominal!.Fields.Select(field => field.Offset));
        Assert.Equal(new[] { new PaddingRange(7, 3) }, types[1].Nominal!.Padding);
        Assert.NotSame(types[0], types[1]);
    }

    [Fact]
    public void RepresentationCanQueryEarlierConstantsAndUseCompletedLayoutInDefaults()
    {
        // §13.3, §13.5; CV-51. Associated constants and field defaults are
        // independent of completed layout unless placement depends on them.
        var result = SemanticTests.Bind("""
            layout Data {
                const Before: usize = 2;
                padding Data.Before;
                nested: Tail = {};
                const Size: usize = Data.SIZE;
            }
            layout Tail {
                x: usize = Tail.SIZE;
            }
            const D: Data = {};
            const S: usize = D.nested.x + Data.Size;
            assert[static](S == (10 as usize));
            """);
        SemanticTests.Valid(result);
        var data = result.Program.Constants.Single(constant => constant.Name == "D").Value!.Value;
        Assert.Equal(4UL, data.Fields[0].Fields[0].Bits);
        Assert.Equal(6, result.Program.Types.Representation(data.Type).Size);
    }

    [Fact]
    public void LoweringWritesFreshLiteralFieldsBeforeEvaluatingTheNextField()
    {
        // §5.4: supplied fields in source order, then defaults, then explicit padding.
        var result = SemanticTests.Bind("""
            layout L { x: u32; padding 2; y: u32; z: u32 = 0; }
            class[static] C {
                private function one(): u32 { return 1; }
                private function two(): u32 { return 2; }
                public function make(): L {
                    var value: L = { y: C.one(), x: C.two() };
                    return value;
                }
            }
            """);
        SemanticTests.Valid(result);
        var lowered = SemanticLowering.Lower(result);
        var instructions = lowered.Methods[2].Blocks[0].Instructions;
        Assert.Equal("one", Assert.IsType<Call>(instructions[0]).Method.Name);
        var first = Assert.IsType<WritePlace>(instructions[1]);
        Assert.Equal(6, first.Place.Offset);
        Assert.Equal(1, first.Place.Alignment);
        Assert.Equal("two", Assert.IsType<Call>(instructions[2]).Method.Name);
        Assert.Equal(0, Assert.IsType<WritePlace>(instructions[3]).Place.Offset);
        Assert.Equal(10, Assert.IsType<WritePlace>(instructions[4]).Place.Offset);
        Assert.Equal(2, Assert.IsType<ClearPadding>(instructions[5]).Count);
    }

    [Fact]
    public void LayoutPathPersistsThroughNestedMemberSelection()
    {
        // §§5.2–5.3, REV-01. Layout path starts after selecting a layout field.
        var result = SemanticTests.Bind("""
            layout Inner { tag: u8; field: u32; }
            layout Outer { padding 1; inner: Inner; }
            type Holder { value: Outer; }
            class[static] C {
                public function read(h: Holder): u32 { return ((h.value).inner).field; }
            }
            """);
        SemanticTests.Valid(result);
        var ret = Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(result.Program.Methods).Body.Statements));
        var field = Assert.IsType<BoundCompositeField>(ret.Value);
        Assert.True(field.LayoutPath);
        var inner = Assert.IsType<BoundCompositeField>(field.Receiver);
        Assert.True(inner.LayoutPath);
        Assert.False(Assert.IsType<BoundCompositeField>(inner.Receiver).LayoutPath);
    }

    [Fact]
    public void EnumCastsAndExhaustiveSwitchesUseTheDeclaredDomain()
    {
        // §5.6 and §8.7–8.9; L-004.16, L-007.16.
        var result = SemanticTests.Bind("""
            enum Code: u8 { low = 3, high = (Code.low as u8) + 1 }
            assert[static](Code.SIZE == (1 as usize));
            assert[static](!Code.canCast(259 as u32) && Code.canCast(3 as u32));
            const K: Code = 3 as Code;
            const N: i64 = K as i64;
            class[static] C {
                public function map(k: Code): u32 {
                    switch(k) { default: {} case Code.low: { return 1; } case Code.high: { return 2; } }
                }
                public function check(n: u32): Code { return n as Code; }
            }
            """);
        SemanticTests.Valid(result);
        var lowered = SemanticLowering.Lower(result);
        var check = Assert.IsType<Guard>(lowered.Methods[1].Blocks[0].Exit);
        Assert.Equal(CheckKind.EnumMembership, check.Check);
        var ir = LlvmEmission.Emit(lowered);
        Assert.Contains("icmp eq i32 %t0, 3", ir);
        Assert.Contains("icmp eq i32 %t0, 4", ir);
        Assert.Contains("trunc i32 %t0 to i8", ir);
    }

    [Fact]
    public void MaximumTargetSizeCanBeQueriedWithoutMaterializingStorage()
    {
        var result = SemanticTests.Bind("""
            layout Huge { padding 0xffffffff; }
            const N: usize = Huge.SIZE;
            """);
        SemanticTests.Valid(result);
        Assert.Equal(0xffffffffUL, Assert.Single(result.Program.Constants).Value!.Value.Bits);
    }

    [Theory]
    [InlineData("type E {}", "positive size")]
    [InlineData("layout E { padding 0; }", "positive size")]
    [InlineData("type A { b: B; } type B { a: A; }", "Cyclic representation")]
    [InlineData("type T { a: u32; } layout L { a: T; }", "cannot contain an ordinary type")]
    [InlineData("type T { function f(): void {} }", "Expected")]
    [InlineData("type T { const C = true; C: u8; }", "Duplicate member")]
    [InlineData("type T { c: function(): void; }", "cannot be stored")]
    [InlineData("layout L { padding 0xffffffff; a: u8; }", "exceeds the target")]
    [InlineData("layout L { padding L.SIZE; }", "Cyclic representation")]
    [InlineData("layout L { padding L.offsetOf(a); a: u8; }", "Cyclic representation")]
    [InlineData("layout L { const Pad = L.SIZE; padding L.Pad; }", "Cyclic representation")]
    [InlineData("const C: T = {}; type T { a: u32 = C.a; }", "Cyclic representation")]
    [InlineData("type T { a: u32 = C.a; } const C: T = {};", "before this initializer")]
    [InlineData("type T { a: u32; } const C: T = {};", "Missing initializer")]
    [InlineData("type T { a: u32; } const C: T = { a: 1, a: 2 };", "Duplicate initializer")]
    [InlineData("type T { a: u32; const X = true; } const C: T = { a: 1, X: true };", "not a stored field")]
    [InlineData("type T { a: u32; } const C = { a: 1 };", "requires a nominal")]
    [InlineData("type T { const X = true; a: u32; } const Y = T.offsetOf(X);", "directly declared")]
    [InlineData("type T { a: u32; } const A: T = { a: 1 }; const B = A == A;", "not defined")]
    [InlineData("type T { a: u32; } type U { a: u32; } const A: T = { a: 1 }; const B: U = A;", "Expected 'U'")]
    [InlineData("type P { readonly x: u32; } type T { p: P; } class[static] C { public function f(): void { var t: T = { p: { x: 1 } }; t.p.x = 5; } }", "mutable stored field")]
    [InlineData("type P { readonly x: u32; } type T { p: P; } class[static] C { public function f(): void { var t: T = { p: { x: 1 } }; t = { p: { x: 2 } }; } }", "readonly constituents")]
    [InlineData("type T { readonly x: u32; } class[static] C { public function f(): void { var t: T = uninitialized; } }", "Uninitialized storage")]
    [InlineData("layout L { volatile x: u32; } class[static] C { public function f(p: L): u32 { return p.x; } }", "Volatile field")]
    [InlineData("layout L { x: u32; } class[static] C { public function f(p: L): void { discard view p.x; } }", "outside")]
    [InlineData("type Private { a: u8; } export type Public { a: Private; }", "exposes private type")]
    [InlineData("type Private { a: u8; } export class[static] C { public function f(): Private { return { a: 1 }; } }", "exposes private type")]
    [InlineData("enum E: u8 { A = 1, A = 2 }", "Duplicate member")]
    [InlineData("enum E: u8 { A = 1, B = 1 + 0 }", "Duplicate evaluated enum")]
    [InlineData("enum E: u8 { A = 256 }", "representable")]
    [InlineData("enum E: u8 { A = E.B as u8, B = 1 }", "before this initializer")]
    [InlineData("enum E: u8 { A = 1 } const X = (257 as u32) as E;", "Invalid checked conversion")]
    [InlineData("enum E: i16 { A = -1 } const X = (65535 as u32) as E;", "Invalid checked conversion")]
    [InlineData("enum E: i16 { A = -1 } const X = E.A as u32;", "Invalid checked conversion")]
    [InlineData("enum E: u8 { A = 1 } const X = E.A + E.A;", "not defined")]
    [InlineData("enum E: u8 { A = 1 } const X = E.A < E.A;", "not defined")]
    [InlineData("enum E: u8 { A = 1 } const X = u8.reinterpret(E.A);", "Unsupported primitive")]
    [InlineData("enum E: u8 { A = 1 } enum F: u8 { A = 1 } const X = E.A as F;", "Conversion from")]
    public void InvalidRepresentationsMembersAndConversionsAreDiagnosed(string source, string message)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void CanonicalModulesShareOnlyImportedNominalIdentityAndRejectRepresentationCycles()
    {
        using var workspace = new ScratchDirectory();
        var first = workspace.Write("one.vyr", "export type Pair { value: u32; }");
        var second = workspace.Write("two.vyr", "export type Pair { value: u32; }");
        var main = workspace.Write("main.vyr", """
            import { Pair as A, Pair as Alias } from "App/one.vyr";
            import { Pair as B } from "App/two.vyr";
            const X: A = { value: 1 };
            const Y: Alias = X;
            const Z: B = { value: 2 };
            """);
        var roots = new Dictionary<string, string> { ["App"] = workspace.Path };
        var result = SemanticAnalysis.Bind(ModuleGraph.Discover([main], roots, TestContext.Current.CancellationToken), TargetProfile.Teensy41);
        SemanticTests.Valid(result);
        Assert.Same(result.Program.Constants[0].Value!.Value.Type, result.Program.Constants[1].Value!.Value.Type);
        Assert.NotSame(result.Program.Constants[0].Value!.Value.Type, result.Program.Constants[2].Value!.Value.Type);
        File.WriteAllText(first, """import { Pair as B } from "App/two.vyr"; export type Pair { child: B; }""");
        File.WriteAllText(second, """import { Pair as A } from "App/one.vyr"; export type Pair { child: A; }""");
        var cyclic = SemanticAnalysis.Bind(ModuleGraph.Discover([first], roots, TestContext.Current.CancellationToken), TargetProfile.Teensy41);
        Assert.False(cyclic.Success);
        Assert.Contains(cyclic.Diagnostics, diagnostic => diagnostic.Message.Contains("Cyclic representation", StringComparison.Ordinal));
    }

    private sealed class ScratchDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vyr-composite-test-");
        internal string Path => _directory.FullName;
        internal string Write(string name, string text)
        {
            string file = System.IO.Path.Combine(Path, name);
            File.WriteAllText(file, text);
            return file;
        }
        public void Dispose() => _directory.Delete(recursive: true);
    }
}
