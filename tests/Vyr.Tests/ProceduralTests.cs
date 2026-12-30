// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;
using Xunit;

namespace Vyr.Tests;

public sealed class ProceduralTests
{
    [Fact]
    public void CanCastAndFmaEvaluateAtTheDeclaredPrecision()
    {
        // §§4.6–4.7; L-002.24–25, CT-05, HW-FP-01.
        var result = SemanticTests.Bind("""
            const A = u8.canCast(-0.9 as f64);
            const B = u8.canCast(256.0 as f32);
            const C = i64.canCast(f64.INFINITY);
            const D = char.canCast(0xd800 as u32);
            const E = char.canCast(0x10ffff as u32);
            const F = u32.reinterpret(f32.fma(1.0001220703125, 0.9998779296875, -1.0));
            const G = u64.reinterpret(f64.fma(1.0000000000000002, 0.9999999999999998, -1.0));
            const H = u32.reinterpret(f32.fma(-0.0, 1.0, -0.0));
            const I = u32.reinterpret(f32.fma(f32.INFINITY, 0.0, 1.0));
            const J: boolean = "A" < (66 as u32 as char);
            """);
        SemanticTests.Valid(result);
        Assert.Equal(new ulong[] { 1, 0, 0, 0, 1, 0xb2800000, 0xb970000000000000, 0x80000000, 0x7fc00000, 1 },
            result.Program.Constants.Select(constant => constant.Value!.Value.Bits));
    }

    [Fact]
    public void CallableSignaturesAreCanonicalAndConstantsAreRelocatable()
    {
        // §§4.1, 7.3, 11.2: equal signatures share identity; a method reference preserves its symbol.
        var result = SemanticTests.Bind("""
            const Ref: function(i32): i32 = C.increment;
            assert[static]((function(i32): i32).SIZE == (4 as usize));
            class[static] C {
                private var callback: function(i32): i32 = Ref;
                public function invoke(arg: function(i32): i32, n: i32): i32 { return arg(n); }
                public function increment(n: i32): i32 { return n + 1; }
                public function read(): function(i32): i32 { return C.callback; }
            }
            """);
        SemanticTests.Valid(result);
        var reference = Assert.Single(result.Program.Constants).Value!.Value;
        var method = result.Program.Methods[1].Symbol;
        Assert.Same(method, reference.Reference);
        Assert.Same(reference.Type, result.Program.Fields[0].Type);
        Assert.Same(reference.Type, result.Program.Methods[0].Symbol.Parameters[0].Type);
        Assert.Same(reference.Type, result.Program.Methods[2].Symbol.Result);
        var lower = SemanticLowering.Lower(result);
        Assert.Contains(lower.Methods[0].Blocks.SelectMany(block => block.Instructions), instruction => instruction is IndirectCall);
        Assert.Contains("@vyr.C.callback = hidden global ptr @vyr.C.increment, align 4", LlvmEmission.Emit(lower));
    }

    [Fact]
    public void ConstantSwitchAndExhaustiveIntegerSwitchUseStructuralReturnCoverage()
    {
        // §8.7–8.9, L-007.16. A default is unreachable when every value has a case.
        var labels = string.Join(", ", Enumerable.Range(0, 256));
        var result = SemanticTests.Bind($$"""
            class[static] C {
                public function all(x: u8): i32 {
                    switch (x) {
                        default: {}
                        case {{labels}}: { return 3; }
                    }
                }
                public function literal(): i32 {
                    switch (1 as u32) { case 1: { return 1; } }
                }
                public function infinite(): never {
                    while (true) { if (false) { break; } continue; }
                }
            }
            """);
        SemanticTests.Valid(result);
        var switchNode = Assert.IsType<BoundSwitch>(result.Program.Methods[0].Body.Statements[0]);
        Assert.True(switchNode.Exhaustive);
        var lowered = SemanticLowering.Lower(result);
        Assert.Contains(lowered.Methods[0].Blocks, block => block.Exit is SwitchDispatch { Cases.Length: 256 });
    }

    [Fact]
    public void AlwaysValidCanCastStillEvaluatesItsOperandExactlyOnce()
    {
        var result = SemanticTests.Bind("""
            class[static] C {
                public function read(): u32 { return 3; }
                public function fits(): boolean { return u32.canCast(C.read()); }
            }
            """);
        SemanticTests.Valid(result);
        var method = SemanticLowering.Lower(result).Methods[1];
        Assert.Single(method.Blocks.SelectMany(block => block.Instructions).OfType<Call>());
        Assert.DoesNotContain(method.Blocks.SelectMany(block => block.Instructions), instruction => instruction is TestConversion);
    }

    [Theory]
    [InlineData("const X = u8.canCast(1);", "no type context")]
    [InlineData("const X = u8.canCast(true);", "Unsupported primitive")]
    [InlineData("const X = f32.fma(1, 2);", "argument count")]
    [InlineData("const X = f32.fma(1, 2 as f64, 3);", "Expected 'f32'")]
    [InlineData("const X = C.b; class[static] C { public var b: u32 = 1; }", "fully evaluable")]
    [InlineData("class[static] C { public readonly var b: u32 = uninitialized; }", "mutable storage")]
    [InlineData("class[static] C { private var b: u32 = C.compute(); private function compute(): u32 { return 0; } }", "constant value")]
    [InlineData("class[static] C { public function f(): void { switch (true) {} } }", "requires an integer or char")]
    [InlineData("class[static] C { public function f(n: u32): void { switch (n) { case 1, 1+0: {} } } }", "Duplicate switch")]
    [InlineData("class[static] C { public function f(n: u32): void { switch (n) { case n: {} } } }", "case label")]
    [InlineData("class[static] C { public function f(): void { switch (0 as u32) { case 1: { break; } } } }", "enclosing loop")]
    [InlineData("class[static] C { public function f(): void { for (var i: u32 = 0; i < 4; i = t) { var t: u32 = 2; } } }", "does not name")]
    [InlineData("class[static] C { public function f(): never { while (true) { break; } } }", "cannot return or fall through")]
    [InlineData("class[static] C { public function f(n: u32): u32 { switch(n) { case 1: { return 1; } } } }", "fall through")]
    [InlineData("class[static] C { public function[inline] f(): void { C.f(); } }", "recursive cycle")]
    [InlineData("class[static] C { public function[inline] f(): void { C.g(); } public function g(): void { C.f(); } }", "recursive cycle")]
    [InlineData("class[static] C { public function f(): void {} public function f(x: u32): void {} }", "Duplicate member")]
    [InlineData("class[static] C { public function[get] p(): u32 { return 0; } public function[set] p(x: i32): void {} }", "types must match")]
    [InlineData("class[static] C { public function[get] p(): u32 { return 0; } public function f(): void { C.p = 2; } }", "accessible setter")]
    [InlineData("class[static] C { private function[set] p(x: u32): void {} } class[static] D { public function f(): void { C.p = 2; } }", "accessible setter")]
    [InlineData("class[static] C { public function[get] p(): u32 { return 0; } public function f(): u32 { return C.p(); } }", "cannot be invoked")]
    [InlineData("class[static] C { public function f(p: function(i32): i32): boolean { return p == p; } }", "not defined")]
    [InlineData("class[static] C { public function f(p: function(i32): i32): address { return p as address; } }", "Conversion from")]
    [InlineData("class[static] C { public function f(p: function(i32): i32): void { var q: function(u32): i32 = p; } }", "Expected 'function")]
    [InlineData("class[static] C { public function f(): void { var q: function(i32): i32 = 0; } }", "Numeric literal")]
    [InlineData("class[static] C { public function f(p: function[voidable](): void): void {} }", "requires a value result type")]
    public void RejectsInvalidProceduralForms(string source, string message)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }
}
