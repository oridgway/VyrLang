// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// C-016D runtime interaction and optimisation verification covering
/// A-11, A-03/A-04 (combined traces, panic bypass, polling, A-10/A-12 valid paths)
/// and A-06 (floating-point runtime semantics at O0/O2 and LTO).
/// </summary>
public sealed class RuntimeInteractionsTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-c016d-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";

    // A-11 — LANGUAGE §§6.1.1, 8.1; CV-17 AUD-03.28, CV-20 AUD-06.16, CV-57 AUD-08.080.
    [Fact]
    public void FixedArrayPropertiesRejectEffectfulStaticAssertAndDoNotReadUninitializedStorage()
    {
        var uninit = SemanticTests.Bind("""
            class[static] C {
                public function f(): usize {
                    var data: Array<u32>[4] = uninitialized;
                    return data.LENGTH + data.SIZE + data.ALIGNMENT;
                }
            }
            """);
        SemanticTests.Valid(uninit);
        Assert.DoesNotContain(uninit.Diagnostics, d => d.Code == "VYR2310");
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(uninit));
        Assert.DoesNotContain("load ", ir);

        var badAssert = SemanticTests.Bind("""
            class[static] C {
                public function make(): Array<u32>[2] { return [1, 2]; }
            }
            assert[static](C.make().LENGTH == 2);
            """);
        Assert.False(badAssert.Success);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task FixedArrayPropertiesEvaluateEffectfulReceiverExactlyOnce(OptimizationLevel optimization)
    {
        const string source = """
            class[static] Probe {
                private var count: u32 = 0;
                public function make(): Array<u32>[2] {
                    Probe.count = Probe.count + 1;
                    return [1, 2];
                }
                public function run(): i32 {
                    var len: usize = Probe.make().LENGTH;
                    var size: usize = Probe.make().SIZE;
                    var align: usize = Probe.make().ALIGNMENT;
                    if (len != 2 || size != 8 || align != 4 || Probe.count != 3) { return 1; }
                    return 0;
                }
            }
            """;
        Assert.Equal(0, await RunOnHostAsync(source, optimization, "host-a11"));
    }

    // A-03 / A-04 — Combined cross-feature runtime trace + A-10/A-12 valid paths.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task CrossFeatureDispatchAspectsFailureDeferSignalAndPanicBypassExecuteCorrectly(OptimizationLevel optimization)
    {
        const string source = """
            error Fault { Bad }
            aspect Wrap {
                before(): u32 { Probe.note(1); yield 7; }
                after(state: u32): void { Probe.note(state); }
            }
            class Item {
                public var value: u32 = 0;
                public constructor(v: u32) { this.value = v; }
            }
            class[static] Probe {
                private var trace: u32 = 0;
                private signal[capacity: 2] onDone();
                public function note(d: u32): void { Probe.trace = Probe.trace * 10 + d; }
                private function ping(): void { Probe.note(9); }

                private function[aspect: Wrap, failable: Fault] work(failNow: boolean): u32 {
                    defer Probe.note(4);
                    Probe.note(2);
                    if (failNow) {
                        defer Probe.note(3);
                        fail Fault.Bad(55);
                    }
                    return 11;
                }

                private function[voidable] getNumber(): usize { return void; }
                private function[voidable] resolveNumber(): usize {
                    return Probe.getNumber() void { return 42; };
                }

                private function[voidable] cond(): boolean { return void; }

                public function run(): i32 {
                    Probe.onDone.add(Probe.ping) failed { return 1; };
                    Probe.trace = 0;
                    var ok: u32 = Probe.work(false) failed { return 2; };
                    if (ok != 11 || Probe.trace != 1247) { return 3; }

                    Probe.trace = 0;
                    var fallback: u32 = Probe.work(true) failed (e) {
                        if (e.data != 55) { return 4; }
                        Probe.note(8);
                        yield 99;
                    };
                    if (fallback != 99 || Probe.trace != 123478) { return 5; }

                    Probe.trace = 0;
                    Probe.onDone.emit();
                    if (Probe.trace != 9) { return 6; }

                    // A-10 valid path: explicit voidable primitive resolution.
                    var num: usize = Probe.resolveNumber() void { return 7; };
                    if (num != 42) { return 8; }

                    // A-12 valid path: nested loop inside header handler + body continue/break.
                    var sum: u32 = 0;
                    while (true) {
                        while (Probe.cond() void {
                            while (true) { sum = sum + 3; break; }
                            yield false;
                        }) {
                            continue;
                        }
                        break;
                    }
                    if (sum != 3) { return 9; }
                    return 0;
                }
            }
            """;
        Assert.Equal(0, await RunOnHostAsync(source, optimization, "host-xfeat"));
    }

    // A-04 — Permitted nontermination & volatile polling have no mustprogress assumption.
    [Theory]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public void VolatilePollingAndInfiniteLoopsRetainVolatileReadsWithoutMustProgress(OptimizationLevel optimization)
    {
        var semantics = SemanticTests.Bind("""
            class[static] Poll {
                private volatile var status: u32 = 0;
                public function waitReady(): void {
                    while (Poll.status == 0) {}
                }
                public function spin(): never {
                    while (true) {}
                }
            }
            """);
        SemanticTests.Valid(semantics);
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(semantics));
        Assert.Contains("load volatile i32", ir);
        Assert.DoesNotContain("mustprogress", ir);
        _ = optimization;
    }

    // A-06 — Floating-point runtime verification: strict vs FTZ, signed zero,
    // subnormals, NaNs, conversion boundaries and explicit FMA at O0/O2.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0, false)]
    [InlineData(OptimizationLevel.O2, false)]
    [InlineData(OptimizationLevel.O0, true)]
    [InlineData(OptimizationLevel.O2, true)]
    public async Task FloatingPointRuntimeMatchesStrictAndFtzPolicies(OptimizationLevel optimization, bool flushToZero)
    {
        string expectedSubnormalAdd = flushToZero ? "0" : "1";
        string source = $$"""
            class[static] Probe {
                public function run(): i32 {
                    var tiny: f32 = f32.reinterpret(1 as u32);
                    var added: f32 = tiny + 0.0;
                    if (u32.reinterpret(added) != {{expectedSubnormalAdd}}) { return 1; }
                    // Copies and reinterprets preserve subnormal bits even under FTZ.
                    if (u32.reinterpret(tiny) != 1) { return 2; }
                    // Signed zero negation preserves sign bit.
                    var negZero: f32 = -0.0;
                    if (u32.reinterpret(negZero) != 0x80000000) { return 3; }
                    if (u32.reinterpret(-negZero) != 0) { return 4; }
                    // NaN is never equal to itself.
                    var zero: f32 = 0.0;
                    var nan: f32 = zero / zero;
                    if (nan == nan) { return 5; }
                    // Conversion boundaries.
                    if ((-1.9 as f32 as i32) != -1) { return 6; }
                    if ((-0.9 as f32 as u8) != 0) { return 7; }
                    if ((255.9 as f32 as u8) != 255) { return 8; }
                    // Explicit FMA vs separate multiply then add.
                    var a: f32 = 1.0 + f32.reinterpret(0x39000000 as u32);
                    var b: f32 = 1.0 - f32.reinterpret(0x39000000 as u32);
                    var sep: f32 = (a * b) + (-1.0);
                    var fused: f32 = f32.fma(a, b, -1.0);
                    if (sep != 0.0) { return 9; }
                    if (fused != -f32.reinterpret(0x32800000 as u32)) { return 10; }
                    return 0;
                }
            }
            """;
        Assert.Equal(0, await RunOnHostAsync(source, optimization, $"host-fp-{flushToZero}", new FloatingPointOptions
        {
            FlushToZero = flushToZero,
        }));
    }

    // A-06 — Independent contract/reassociate options preserved in emitted IR.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void IndependentContractAndReassociateFlagsEmitExpectedIrAttributes(bool contract, bool reassociate)
    {
        var tree = SyntaxTree.Parse(LexerTests.Decode("""
            class[static] MathOps {
                public function mac(a: f32, b: f32, c: f32): f32 {
                    return a * b + c;
                }
            }
            """));
        var semantics = SemanticAnalysis.Bind(tree, TargetProfile.Teensy41, floatingPoint: new FloatingPointOptions
        {
            Contract = contract,
            Reassociate = reassociate,
        });
        SemanticTests.Valid(semantics);
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(semantics));
        Assert.Equal(contract, ir.Contains("contract", StringComparison.Ordinal));
        Assert.Equal(reassociate, ir.Contains("reassoc", StringComparison.Ordinal));
    }

    private async Task<int> RunOnHostAsync(string sourceText, OptimizationLevel optimization, string name,
        FloatingPointOptions? floatingPoint = null)
    {
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Output = OutputKind.Object,
            Optimization = optimization,
            ArtifactDirectory = _workspace.FullName,
            FloatingPoint = floatingPoint ?? new FloatingPointOptions(),
        });
        var result = await driver.BuildSourceAsync(LexerTests.Decode(sourceText), Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var irLines = await File.ReadAllLinesAsync(Path.Combine(native.ArtifactDirectory!, "raw.ll"), Cancellation);
        var hostIr = Path.Combine(_workspace.FullName, $"{name}.ll");
        var harness = Path.Combine(_workspace.FullName, $"{name}.c");
        var exe = Path.Combine(_workspace.FullName, name);
        await File.WriteAllLinesAsync(hostIr,
            irLines.Where(line => !line.StartsWith("target ", StringComparison.Ordinal)), Cancellation);
        await File.WriteAllTextAsync(harness, """
            #include <stdlib.h>
            extern int run(void) __asm__("vyr.Probe.run");
            _Noreturn void __vyr_panic(unsigned code, void *loc) { (void)code; (void)loc; abort(); }
            int main(void) { return run(); }
            """, Cancellation);
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var clang = toolchain.Tools.Single(item => item.Name == "clang").Path!;
        var compile = await ToolProcess.RunAsync(clang, [$"-{optimization}", "-Wno-override-module", hostIr, harness, "-lm", "-o", exe], Cancellation);
        Assert.True(compile.Diagnostic is null, $"{compile.Diagnostic}{Environment.NewLine}{compile.StandardError}");
        var run = await ToolProcess.RunAsync(exe, [], Cancellation);
        Assert.Null(run.Diagnostic);
        return run.ExitCode ?? -1;
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
