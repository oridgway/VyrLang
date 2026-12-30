// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed partial class SourceNativeTests : IDisposable
{
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-native-source-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task SourceWitnessProducesVerifiedArmObjectAndCompleteFirmware(OptimizationLevel optimization)
    {
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "first-native.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(input).Source);
        var configuration = new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        };
        var driver = new CompilationDriver(configuration);
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var elf = Path.Combine(directory, "firmware.elf");
        var obj = Path.Combine(directory, "output.o");
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Contains("sdiv i64", raw);
        Assert.Contains("fadd float", raw);
        Assert.Contains("call void @__vyr_panic(i32 2, i32 0)", raw);
        Assert.Contains("target triple = \"thumbv7em-unknown-none-eabihf\"", raw);
        Assert.Contains($"{toolchain.Runtime.Archive}(", await File.ReadAllTextAsync(Path.Combine(directory, "firmware.map"), Cancellation));

        var headers = await Run(toolchain, "llvm-readelf", "-h", "-A", obj);
        Assert.Contains("Machine:                           ARM", headers);
        Assert.Contains("AAPCS VFP", headers);
        var defined = await Run(toolchain, "llvm-nm", "--defined-only", elf);
        foreach (var symbol in new[] { "__vyr_entry", "__vyr_panic", "__aeabi_ldivmod", "vyr.Main.run", "vyr.Main.fatal" })
            Assert.Contains(symbol, defined);
        var undefined = await Run(toolchain, "llvm-nm", "--undefined-only", elf);
        Assert.Empty(undefined.Trim());
        var disassembly = await Run(toolchain, "llvm-objdump", "-d", "--mattr=+fp-armv8d16", elf);
        Assert.Contains("vadd.f32", disassembly);
        Assert.Contains("60001000", await Run(toolchain, "llvm-readelf", "-h", elf));
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());
    }

    // LANGUAGE §§4.5 and 14.6, CONFORMANCE HW-ABI-05 (arithmetic).
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task RuntimeWitnessRetainsDynamicDivisionAndLinksBothAapcsHelpers(OptimizationLevel optimization)
    {
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "runtime.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(input).Source);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        });
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var ir = await File.ReadAllTextAsync(Path.Combine(directory, "optimized.ll"), Cancellation);
        Assert.Contains("load volatile i32", ir);
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var obj = Path.Combine(directory, "output.o");
        var elf = Path.Combine(directory, "firmware.elf");
        var map = await File.ReadAllTextAsync(Path.Combine(directory, "firmware.map"), Cancellation);
        var symbols = await Run(toolchain, "llvm-nm", "--undefined-only", obj);
        var disassembly = await Run(toolchain, "llvm-objdump", "-d", "--mcpu=cortex-m7", elf);
        foreach (var helper in new[] { "__aeabi_ldivmod", "__aeabi_uldivmod" })
        {
            Assert.Contains(helper, symbols);
            Assert.Matches($@"\bbl\s+[^\n]*<{helper}>", disassembly);
        }
        Assert.Contains($"{toolchain.Runtime.Archive}(", map);
        Assert.DoesNotContain("libgcc.a(", map);
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.EndsWith(":00000001FF", Assert.IsType<FirmwareImage>(native.Firmware).Hex.TrimEnd());
    }

    // Host execution validates scalar LLVM semantics and the selected panic
    // reason using a test stub. It is separate from ARM ABI and hardware checks.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task ScalarChecksAndShortCircuitExecuteCorrectlyOnHost(OptimizationLevel optimization)
    {
        var source = LexerTests.Decode("""
            class[static] Run {
                public function div(a: i64, b: i64): i64 { return a / b; }
                public function rem(a: i64, b: i64): i64 { return a % b; }
                public function shift(a: i32, b: i32): i32 { return a >> b; }
                public function cast(a: f64): i32 { return a as i32; }
                public function octet(a: f32): u8 { return a as u8; }
                public function choose(value: boolean, n: i64): boolean { return value && Run.div(1, n) > 0; }
            }
            """);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Object,
            ArtifactDirectory = _workspace.FullName,
        });
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        Assert.NotEmpty(native.ObjectCode!);
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        string armIr = await File.ReadAllTextAsync(Path.Combine(native.ArtifactDirectory!, "raw.ll"), Cancellation);
        // Drop target metadata for this host-only functional witness.
        string hostIr = string.Join('\n', armIr.Split('\n').Where(line => !line.StartsWith("target ", StringComparison.Ordinal)));
        var ir = Path.Combine(_workspace.FullName, "host.ll");
        var glue = Path.Combine(_workspace.FullName, "host.c");
        var executable = Path.Combine(_workspace.FullName, "scalar-checks");
        await File.WriteAllTextAsync(ir, hostIr, Cancellation);
        await File.WriteAllTextAsync(glue, """
            #include <stdint.h>
            #include <stdbool.h>
            #include <stdlib.h>
            #include <math.h>

            extern int64_t quotient(int64_t, int64_t) __asm__("vyr.Run.div");
            extern int64_t remainder64(int64_t, int64_t) __asm__("vyr.Run.rem");
            extern int32_t shift(int32_t, int32_t) __asm__("vyr.Run.shift");
            extern int32_t convert(double) __asm__("vyr.Run.cast");
            extern uint8_t octet(float) __asm__("vyr.Run.octet");
            extern bool choose(bool, int64_t) __asm__("vyr.Run.choose");
            _Noreturn void __vyr_panic(uint32_t reason, uint32_t location) { _Exit(64 + reason); }

            int main(int argc, char **argv) {
                switch (argc > 1 ? argv[1][0] : 's') {
                case 'd': return quotient(1, 0);
                case 'n': return shift(-8, -1);
                case 'w': return shift(1, 32);
                case 'c': return convert(2147483648.0);
                case 'f': return convert(NAN);
                case 'u': return octet(-1.0f);
                case 'b': return choose(true, 0);
                default:
                    return !(quotient(INT64_MIN, -1) == INT64_MIN &&
                        remainder64(INT64_MIN, -1) == 0 && remainder64(-7, 3) == -1 &&
                        shift(-8, 2) == -2 && convert(-2147483648.5) == INT32_MIN &&
                        convert(2147483647.5) == INT32_MAX && octet(-0.5f) == 0 &&
                        octet(255.9f) == 255 && !choose(false, 0));
                }
            }
            """, Cancellation);
        await Run(toolchain, "clang", $"-{optimization}", "-Wno-override-module", ir, glue, "-o", executable);
        foreach (var (argument, exit) in new (string Arg, int Exit)[]
        {
            ("s", 0), ("d", 66), ("n", 67), ("w", 67), ("c", 68), ("f", 68), ("u", 68), ("b", 66),
        })
        {
            var execution = await ToolProcess.RunAsync(executable, [argument], Cancellation);
            Assert.Equal(exit, execution.ExitCode);
        }
    }

    private static async Task<string> Run(ToolchainReport report, string tool, params string[] args)
    {
        var name = report.Tools.Single(status => status.Name == tool).Path!;
        var process = await ToolProcess.RunAsync(name, args, Cancellation);
        Assert.True(process.Diagnostic is null, process.Diagnostic?.ToString());
        return process.StandardOutput;
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
