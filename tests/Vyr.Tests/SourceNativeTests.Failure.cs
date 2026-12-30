// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed partial class SourceNativeTests
{
    // CV-49 ERR-06, ERR-15, ERR-23 and ERR-29. Check execution, including
    // the payload captured before cleanup mutates its source.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task CompletionAndCleanupProduceTheSpecifiedHostEventTrace(OptimizationLevel optimization)
    {
        var source = LexerTests.Decode("""
            error Fault { Zero }
            class[static] Replay {
                private var trace: u32 = 0;
                private var data: usize = 23;

                private function note(digit: u32): void {
                    Replay.trace = Replay.trace * 10 + digit;
                    Replay.data = 0;
                }

                private function[voidable, failable: Fault] call(mode: i32): i32 {
                    defer Replay.note(2);
                    if (mode == 0) { return void; }
                    if (mode == 1) {
                        defer Replay.note(1);
                        fail Fault.Zero(Replay.data);
                    }
                    return 11;
                }

                public function run(mode: i32): u32 {
                    Replay.trace = 0;
                    Replay.data = 23;
                    var value = Replay.call(mode) void {
                        defer Replay.note(4);
                        Replay.note(3);
                        yield 7;
                    } failed (err) {
                        if (err.data != 23) { return 0; }
                        Replay.note(5);
                        yield 9;
                    };
                    return Replay.trace * 100 + (value as u32);
                }
            }
            """);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Output = OutputKind.Object,
            Optimization = optimization,
            ArtifactDirectory = _workspace.FullName,
        });
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var ir = await File.ReadAllLinesAsync(Path.Combine(native.ArtifactDirectory!, "raw.ll"), Cancellation);
        var hostIr = Path.Combine(_workspace.FullName, "host-failure.ll");
        var harness = Path.Combine(_workspace.FullName, "host-failure.c");
        var executable = Path.Combine(_workspace.FullName, "host-failure");
        await File.WriteAllLinesAsync(hostIr,
            ir.Where(line => !line.StartsWith("target ", StringComparison.Ordinal)), Cancellation);
        await File.WriteAllTextAsync(harness, """
            #include <stdlib.h>
            extern unsigned run(int) __asm__("vyr.Replay.run");
            _Noreturn void __vyr_panic(unsigned code, unsigned location) { abort(); }
            int main(void) {
                if (run(0) != 23407) return 1;
                if (run(1) != 12509) return 2;
                if (run(2) != 211) return 3;
                return 0;
            }
            """, Cancellation);
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        await Run(toolchain, "clang", $"-{optimization}", hostIr, harness, "-o", executable);
        var run = await ToolProcess.RunAsync(executable, [], Cancellation);
        Assert.Null(run.Diagnostic);
        Assert.Equal(0, run.ExitCode);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData("failure", OptimizationLevel.O0)]
    [InlineData("failure", OptimizationLevel.O2)]
    [InlineData("panic", OptimizationLevel.O0)]
    [InlineData("panic", OptimizationLevel.O2)]
    public async Task FailureWitnessesLinkReproducibly(string witness, OptimizationLevel optimization)
    {
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", $"{witness}.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(input).Source);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        });
        var first = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(first.Semantics);
        var native = Assert.IsType<IrBuildResult>(first.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        if (witness == "panic")
        {
            Assert.Contains("c\"\\41\\00\\C3\\A9\"", raw);
            Assert.Contains("i32 4)", raw);
            Assert.Contains("define void @__vyr_panic", raw);
        }
        else
        {
            Assert.Contains("define hidden i1 @vyr.Counter.read", raw);
            Assert.Contains("define hidden i1 @vyr.Main.leave", raw);
            Assert.Contains("call i1 %", raw);
        }

        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var elf = Path.Combine(directory, "firmware.elf");
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.Contains("Machine:                           ARM", await Run(toolchain, "llvm-readelf", "-h", elf));
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());

        var second = await driver.BuildSourceAsync(source, Cancellation);
        var repeated = Assert.IsType<FirmwareImage>(second.Native?.Firmware);
        Assert.Equal(firmware.Elf, repeated.Elf);
        Assert.Equal(firmware.Hex, repeated.Hex);
    }
}
