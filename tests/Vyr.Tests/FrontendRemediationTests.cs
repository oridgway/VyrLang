// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// C-016B frontend remediation regressions and boundary tests for
/// A-01, A-10, A-12, A-07 and frontend A-03 coverage gaps.
/// </summary>
public sealed class FrontendRemediationTests
{
    // A-01 — LANGUAGE §12.1.2; CV-45 ASP-N16, CV-51 CT-32.
    [Theory]
    [InlineData("var local: Array<u32>[n] = uninitialized; var bad: u8 = 256;", "representable")]
    [InlineData("var local: Array<u32>[n] = uninitialized; var x: u32 = 1; var bad: i32 = x;", "Expected 'i32'")]
    [InlineData("var local: Array<u32>[n] = uninitialized; var inferred = 1;", "no type context")]
    [InlineData("var local: Array<u32>[n] = uninitialized; if (1) {}", "boolean")]
    [InlineData("var local: Array<u32>[n] = uninitialized; while (1) {}", "boolean")]
    [InlineData("if (n == 0) { var bad: u8 = 256; }", "representable")]
    [InlineData("var local: Array<u32>[n] = uninitialized; { const c: u8 = 300; }", "representable")]
    public void UnappliedMixedAspectHookDiagnosesIndependentErrors(string body, string expectedDiagnostic)
    {
        var result = SemanticTests.Bind($$"""
            aspect A(n: usize) {
                before(): void {
                    {{body}}
                }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item =>
            item.Severity == DiagnosticSeverity.Error &&
            item.Message.Contains(expectedDiagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnappliedMixedAspectHookPreservesValidDependentConstructs()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            aspect Valid(n: usize) {
                before(): Array<u32>[n] {
                    var buffer: Array<u32>[n] = uninitialized;
                    var ok: u32 = 7;
                    if (n > 0) {
                        var inner: u32 = ok;
                        discard inner;
                    }
                    yield buffer;
                }
                after(state: Array<u32>[n]): void {
                    var done: u32 = 0;
                    discard done;
                    discard state;
                }
            }
            """));
    }

    // A-10 — LANGUAGE §11.4; CV-18 AUD-04.02.
    [Theory]
    [InlineData("usize")]
    [InlineData("i32")]
    [InlineData("boolean")]
    [InlineData("f32")]
    public void UnresolvedVoidablePrimitiveReturnForwardingIsRejected(string typeName)
    {
        var result = SemanticTests.Bind($$"""
            class[static] C {
                public function[voidable] source(): {{typeName}} { return void; }
                public function[voidable] forward(): {{typeName}} { return C.source(); }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item =>
            item.Severity == DiagnosticSeverity.Error &&
            item.Message.Contains("explicit resolution", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EligibleVoidableObjectForwardingAndExplicitPrimitiveResolutionAreAccepted()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            class Item {}
            class[static] C {
                public function[voidable] getItem(): Item { return void; }
                public function[voidable] forwardItem(): Item { return C.getItem(); }
                public function[voidable] getNumber(): usize { return void; }
                public function[voidable] forwardNumber(): usize {
                    return C.getNumber() void { return void; };
                }
                public function[voidable] literalNumber(): usize { return 42; }
            }
            """));
    }

    // A-12 — LANGUAGE §8.8; CV-17 AUD-03.21.
    [Theory]
    [InlineData("while (C.cond() void { break; }) {}")]
    [InlineData("while (C.cond() void { continue; }) {}")]
    [InlineData("for (var i: u32 = 0; C.cond() void { break; }; i = i + 1) {}")]
    [InlineData("for (var i: u32 = 0; i < 1; C.step() void { continue; }) {}")]
    public void LoopHeaderTransfersDoNotRetargetOuterLoop(string innerLoop)
    {
        var result = SemanticTests.Bind($$"""
            class[static] C {
                private function[voidable] cond(): boolean { return void; }
                private function[voidable] step(): u32 { return void; }
                public function run(): void {
                    while (true) {
                        {{innerLoop}}
                        break;
                    }
                }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item =>
            item.Severity == DiagnosticSeverity.Error &&
            item.Message.Contains("enclosing loop body", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LegalLoopBodyAndNestedHeaderLoopTransfersRemainValid()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            class[static] C {
                private function[voidable] cond(): boolean { return void; }
                public function run(): void {
                    while (true) {
                        while (C.cond() void {
                            while (true) { break; }
                            yield false;
                        }) {
                            continue;
                        }
                        break;
                    }
                }
            }
            """));
    }

    // A-07 — Malformed-input recovery and UB warning boundaries (VYR2310 / VYR2311).
    [Theory]
    [InlineData("class C { var x: Array<Array<Array<u32>[1>[")]
    [InlineData("class[static] C { public function f(): void { asm input(a = ${}) { mov r0, ${ ]")]
    [InlineData("import { A, } from \"App/missing")]
    [InlineData("error E { A = , B = ; } type T { f: Array<u32>[; }")]
    [InlineData("aspect A(n: usize { before(): Array<u32>[n] { yield [")]
    [InlineData("class[static] C { public function[aspect: [[A,]]] f(): void { while ( ) { } } }")]
    public void MalformedInputsTerminateWithStructuredDiagnostics(string source)
    {
        var tree = SyntaxTree.Parse(LexerTests.Decode(source));
        Assert.NotEmpty(tree.Diagnostics);
        var result = SemanticAnalysis.Bind(tree, TargetProfile.Teensy41);
        Assert.False(result.Success);
        Assert.All(result.Diagnostics, diagnostic =>
        {
            Assert.False(string.IsNullOrWhiteSpace(diagnostic.Code));
            Assert.False(string.IsNullOrWhiteSpace(diagnostic.Message));
        });
    }

    [Fact]
    public void UbWarningsTriggerOnReliablyDetectablePatternsWithoutBlanketRejection()
    {
        var uninit = SemanticTests.Bind("""
            class[static] C {
                public function f(): u32 {
                    var x: u32 = uninitialized;
                    return x;
                }
            }
            """);
        SemanticTests.Valid(uninit);
        Assert.Contains(uninit.Diagnostics, d => d.Code == "VYR2310" && d.Severity == DiagnosticSeverity.Warning);

        var dangling = SemanticTests.Bind("""
            class Local {}
            class[static] C {
                public function f(): Local {
                    return new Local();
                }
            }
            """);
        SemanticTests.Valid(dangling);
        Assert.Contains(dangling.Diagnostics, d => d.Code == "VYR2311" && d.Severity == DiagnosticSeverity.Warning);

        // False-positive guard: initialized read produces no VYR2310.
        var clean = SemanticTests.Bind("""
            class[static] C {
                public function f(): u32 {
                    var x: u32 = 5;
                    return x;
                }
            }
            """);
        SemanticTests.Valid(clean);
        Assert.DoesNotContain(clean.Diagnostics, d => d.Code is "VYR2310" or "VYR2311");
    }

    // A-03 (frontend scope) — Distinct semantic boundary theories.
    [Theory]
    [InlineData("class Queue<T> {}")]
    [InlineData("type Pair<A, B> {}")]
    [InlineData("interface Readable<T> {}")]
    [InlineData("class Queue[Capacity] {}")]
    [InlineData("layout Packet[N] {}")]
    [InlineData("class[static] C { public function read<T>(): void {} }")]
    public void UserDefinedGenericsAreRejected(string source)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData("assert();")]
    [InlineData("assert[];")]
    [InlineData("assert[test](true);")]
    [InlineData("assert[static](1);")]
    [InlineData("assert[static](true)")]
    public void MalformedStaticAssertionsAreRejected(string source)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData("public signal[] e();")]
    [InlineData("public signal[capacity: 1, capacity: 2] e();")]
    [InlineData("public signal[capacity: 0] e();")]
    [InlineData("public signal[capacity: 1] e(): void;")]
    public void InvalidSignalDeclarationsAreRejected(string member)
    {
        var result = SemanticTests.Bind($$"""
            class C { {{member}} }
            """);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData("class[static] C { public function[aspect: A] run(): void {} } aspect A { before(): void {} after(): void {} }")]
    [InlineData("aspect A(x: u32) { before(): void {} } class[static] C { public function[aspect: A(1)] run(): void {} }")]
    [InlineData("aspect A { before(): u32 { yield 1; } after(s: u32): void {} } class[static] C { public function[aspect: A] run(): void {} }")]
    public void ValidAspectFormsAreAccepted(string source)
    {
        SemanticTests.Valid(SemanticTests.Bind(source));
    }

    [Theory]
    [InlineData("const A: i8 = -129;")]
    [InlineData("const A: u8 = -1;")]
    [InlineData("const A: u8 = 256 as u8;")]
    [InlineData("const A: char = 0xD800 as char;")]
    [InlineData("const A: u32 = 1 << 32;")]
    [InlineData("const A: i32 = 10 / 0;")]
    public void InvalidCompileTimeArithmeticAndConversionsAreRejected(string source)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
    }
}
