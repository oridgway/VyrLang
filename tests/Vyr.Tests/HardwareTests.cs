// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;
using Xunit;

namespace Vyr.Tests;

public sealed class HardwareTests
{
    // LANGUAGE §§14.3, 14.6.1; CONFORMANCE CV-59 AT-01–13.
    [Theory]
    [InlineData("discard Atomic<u64>.load(wide);", "does not support")]
    [InlineData("Atomic<u32>.store(word, 1, MemoryOrder.acquire);", "incompatible")]
    [InlineData("discard Atomic<u32>.load(word, MemoryOrder.release);", "incompatible")]
    [InlineData("Atomic.fence(MemoryOrder.relaxed);", "incompatible")]
    [InlineData("Atomic.fence(order);", "immediately evaluable")]
    [InlineData("defer Atomic.fence();", "")]
    [InlineData("discard Atomic<u32>.load((view u32 at ((0x40000000 as usize) as address)));", "region")]
    [InlineData("discard Atomic<u32>.load((view u32 at ((0x20000001 as usize) as address)));", "misaligned")]
    [InlineData("Atomic<u32>.add(observed, 1);", "write permission")]
    [InlineData("discard Atomic<u32>.load(Main.device);", "nonvolatile")]
    [InlineData("discard Atomic<u32>.load(7);", "eligible")]
    [InlineData("Atomic<boolean>.add(flag, true);", "not defined")]
    [InlineData("discard Atomic<f32>.fetchXor(real, 1.0);", "not defined")]
    public void InvalidAtomicFormsAreRejected(string body, string diagnostic)
    {
        var result = SemanticTests.Bind($$"""
            class[static] Main {
                private volatile var device: u32 = 0;
                public function test(order: MemoryOrder): void {
                    var word: u32 = 0;
                    var wide: u64 = 0;
                    readonly var observed: u32 = 0;
                    var flag: boolean = false;
                    var real: f32 = 0.0;
                    {{body}}
                }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RepresentationAndAtomicOrderingsAreVisibleInIr()
    {
        var semantics = SemanticTests.Bind("""
            assert[static](MemoryOrder.SIZE == 1 && MemoryOrder.ALIGNMENT == 1);
            assert[static]((MemoryOrder.seqCst as u8) == 4);
            class[static] Main {
                public function run(): boolean {
                    var flag: boolean = uninitialized;
                    var word: u32 = 0;
                    Atomic<boolean>.store(flag, false, MemoryOrder.release);
                    Atomic.fence(MemoryOrder.acquire);
                    discard Atomic<u32>.fetchOr(word, 1, MemoryOrder.relaxed);
                    return Atomic<boolean>.compareExchange(flag, false, true, MemoryOrder.acqRel);
                }
            }
            """);
        SemanticTests.Valid(semantics);
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(semantics));
        Assert.Contains("store atomic volatile i8", ir);
        Assert.Contains("acq_rel acquire, align 1", ir);
        Assert.Contains("fence acquire", ir);
        Assert.Contains("atomicrmw volatile or", ir);
        Assert.Contains("monotonic, align 4", ir);
        Assert.Contains("call void @llvm.arm.clrex()", ir);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void FloatingPointOptionsAreIndependent(bool flush, bool contract, bool reassociate)
    {
        var syntax = SyntaxTree.Parse(LexerTests.Decode($$"""
            const Tiny: f32 = f32.reinterpret(1 as u32);
            assert[static](u32.reinterpret(Tiny) == 1);
            assert[static](u32.reinterpret(Tiny + 0.0) == {{(flush ? 0 : 1)}});
            class[static] Main {
                public function calculate(a: f32, b: f32, c: f32): f32 {
                    return a * b + c;
                }
            }
            """));
        var result = SemanticAnalysis.Bind(syntax, TargetProfile.Teensy41, floatingPoint: new()
        {
            FlushToZero = flush,
            Contract = contract,
            Reassociate = reassociate,
        });
        SemanticTests.Valid(result);
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(result));
        Assert.Equal(flush, ir.Contains("8388608", StringComparison.Ordinal));
        Assert.Equal(contract, ir.Contains("fadd contract", StringComparison.Ordinal));
        Assert.Equal(reassociate, ir.Contains("fadd reassoc", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("asm clobber(\"sp\") { nop }", "Unsupported assembly clobber")]
    [InlineData("asm input(a = wide) { nop }", "width")]
    [InlineData("asm input(a = word) { mov r0, ${unknown} }", "Unknown inline assembly operand")]
    [InlineData("asm input(a = word) output(a = word) { nop }", "Duplicate")]
    [InlineData("asm output(a = (word + 1)) { nop }", "directly writable")]
    public void InvalidAssemblyFormsAreRejected(string body, string diagnostic)
    {
        var result = SemanticTests.Bind($$"""
            class[static] Main {
                public function run(): void {
                    var word: i32 = 0;
                    var wide: u64 = 0;
                    {{body}}
                }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("class[static] C { public function[extern: \"e\"](x: boolean): i32; }", "")]
    [InlineData("class[static] C { public function[extern: \"e\"] f(x: boolean): i32; }", "eligible static scalar")]
    [InlineData("class C { public function[native: \"e\"] f(): i32 { return 1; } }", "eligible static scalar")]
    [InlineData("class[static] C { public function[extern: \"clash\"] f(): i32; public var[native: \"clash\"] data: u32 = 0; }", "Conflicting native")]
    [InlineData("class[static] C { public function[extern: \"clash\"] f(): i32; public function[extern: \"clash\"] g(): u32; }", "Conflicting native")]
    public void InvalidNativeBoundariesAreRejected(string source, string diagnostic)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }
}
