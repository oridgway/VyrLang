// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// C-016E firmware witness build, LLVM verification and ELF/disassembly
/// inspection tests. Does NOT claim physical hardware execution; physical
/// results are recorded separately after owner-confirmed flashing.
/// </summary>
public sealed class HardwareVerificationWitnessTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-c016e-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Vyr.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData("teensy41-irq-fpu", OptimizationLevel.O0)]
    [InlineData("teensy41-irq-fpu", OptimizationLevel.O2)]
    [InlineData("teensy41-dma-cache", OptimizationLevel.O0)]
    [InlineData("teensy41-dma-cache", OptimizationLevel.O2)]
    [InlineData("teensy41-sections", OptimizationLevel.O0)]
    [InlineData("teensy41-sections", OptimizationLevel.O2)]
    [InlineData("teensy41-runtime-mmio", OptimizationLevel.O0)]
    [InlineData("teensy41-runtime-mmio", OptimizationLevel.O2)]
    public async Task HardwareWitnessesBuildVerifyAndInspectCleanly(string witness, OptimizationLevel optimization)
    {
        var root = RepoRoot();
        var exampleDir = Path.Combine(root, "examples", witness);
        var platformDir = Path.Combine(root, "platforms", "teensy41");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(Path.Combine(exampleDir, "main.vyr")).Source);

        string linker = witness == "teensy41-sections"
            ? Path.Combine(exampleDir, "custom.ld")
            : Path.Combine(platformDir, "smoke.ld");

        var nativeInputs = new List<string> { Path.Combine(platformDir, "boot.S") };
        nativeInputs.Add(witness == "teensy41-irq-fpu"
            ? Path.Combine(exampleDir, "startup_irq.S")
            : Path.Combine(platformDir, "startup.S"));

        var outDir = Path.Combine(_workspace.FullName, $"{witness}-{optimization}");
        Directory.CreateDirectory(outDir);

        var config = new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = outDir,
            LinkerScript = linker,
            NativeInputs = [.. nativeInputs],
        };
        var toolchain = await new CompilationDriver(config).InspectToolchainAsync(Cancellation);

        if (witness == "teensy41-runtime-mmio")
        {
            string abiObj = Path.Combine(outDir, "abi_bridge.o");
            await Run(toolchain, "clang", "--target=thumbv7em-unknown-none-eabihf", "-mcpu=cortex-m7",
                "-mthumb", "-mfpu=fpv5-d16", "-mfloat-abi=hard", "-ffreestanding", "-fno-unwind-tables",
                "-fno-asynchronous-unwind-tables", $"-{optimization}", "-c",
                Path.Combine(exampleDir, "abi_bridge.c"), "-o", abiObj);
            config = config with { NativeInputs = [.. config.NativeInputs, abiObj] };
        }

        var driver = new CompilationDriver(config);
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());

        string elf = Path.Combine(native.ArtifactDirectory!, "firmware.elf");
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.Contains("Machine:                           ARM", await Run(toolchain, "llvm-readelf", "-h", elf));
        var symbols = await Run(toolchain, "llvm-nm", "--defined-only", elf);
        Assert.Contains("__vyr_entry", symbols);
        Assert.Contains("__vyr_panic", symbols);
        var disassembly = await Run(toolchain, "llvm-objdump", "-d", "--mcpu=cortex-m7", "--mattr=+fp-armv8d16", elf);
        // No WFI in final idle loop.
        Assert.DoesNotContain("\twfi\n", disassembly, StringComparison.OrdinalIgnoreCase);

        if (witness == "teensy41-irq-fpu")
        {
            Assert.Contains("vyr_pendsv_handler", symbols);
            Assert.Contains("vyr_systick_handler", symbols);
        }
        else if (witness == "teensy41-sections")
        {
            var sections = await Run(toolchain, "llvm-readelf", "-S", elf);
            Assert.Contains(".custom_rodata", sections);
            Assert.Contains(".custom_noinit", sections);
            Assert.Matches(@"\.custom_noinit\s+NOBITS", sections);
            Assert.Contains("custom_init_val", symbols);
            Assert.Contains("custom_ro_val", symbols);
            Assert.Contains("custom_noinit_val", symbols);
        }
        else if (witness == "teensy41-runtime-mmio")
        {
            Assert.Contains("vyr_hw_stress", symbols);
            Assert.Contains("c_abi_drive", symbols);
        }
    }

    // CV-37 ABI-R04 / CV-60.1 FR-TYPE-09: address-zero object mapping rejected;
    // passive raw address zero remains eligible.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O2)]
    [InlineData(OptimizationLevel.O0)]
    public async Task BenchmarkFirmwareBuildsLinksAndMatchesStaticContracts(OptimizationLevel optimization)
    {
        var root = RepoRoot();
        var benchDir = Path.Combine(root, "examples", "teensy41-benchmarks");
        var platformDir = Path.Combine(root, "platforms", "teensy41");
        var outDir = Path.Combine(_workspace.FullName, $"bench-{optimization}");
        Directory.CreateDirectory(outDir);

        var config = new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = outDir,
            LinkerScript = Path.Combine(platformDir, "smoke.ld"),
            NativeInputs = [Path.Combine(platformDir, "boot.S"), Path.Combine(platformDir, "startup.S")],
        };
        var toolchain = await new CompilationDriver(config).InspectToolchainAsync(Cancellation);
        string cObj = Path.Combine(outDir, "bench_c.o");
        await Run(toolchain, "clang", "--target=thumbv7em-unknown-none-eabihf", "-mcpu=cortex-m7",
            "-mthumb", "-mfpu=fpv5-d16", "-mfloat-abi=hard", "-ffreestanding", "-fno-unwind-tables",
            "-fno-asynchronous-unwind-tables", "-ffp-contract=off", $"-{optimization}", "-c",
            Path.Combine(benchDir, "bench_c.c"), "-o", cObj);
        config = config with { NativeInputs = [.. config.NativeInputs, cObj] };

        var source = Assert.IsType<SourceText>(SourceText.ReadFile(Path.Combine(benchDir, "main.vyr")).Source);
        var result = await new CompilationDriver(config).BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());

        string elf = Path.Combine(native.ArtifactDirectory!, "firmware.elf");
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", elf)).Trim());
        var symbols = await Run(toolchain, "llvm-nm", "--defined-only", elf);
        Assert.DoesNotContain("__atomic_", symbols);
        foreach (var sym in new[] { "c_bench_int", "c_bench_fp", "c_bench_fir", "c_bench_mix", "c_bench_slice", "c_bench_dispatch", "c_bench_atomic" })
            Assert.Contains(sym, symbols);
        var disassembly = await Run(toolchain, "llvm-objdump", "-d", "--mcpu=cortex-m7", "--mattr=+fp-armv8d16", elf);
        Assert.DoesNotContain("\twfi\n", disassembly, StringComparison.OrdinalIgnoreCase);
        // Verify every timed workload (both Vyr and C) actually executes via bl
        // in the final ARM disassembly (warm-up + even + odd = >= 3 calls each).
        foreach (var sym in new[]
        {
            "vyr.Bench.vyrInt", "c_bench_int",
            "vyr.Bench.vyrFp", "c_bench_fp",
            "vyr.Bench.vyrFir", "c_bench_fir",
            "vyr.Bench.vyrMix", "c_bench_mix",
            "vyr.Bench.vyrSlice", "c_bench_slice",
            "vyr.Bench.vyrDispatch", "c_bench_dispatch",
            "vyr.Bench.vyrAtomic", "c_bench_atomic",
        })
        {
            int calls = System.Text.RegularExpressions.Regex.Matches(disassembly,
                $@"\bbl\s+0x[0-9a-f]+\s+<{System.Text.RegularExpressions.Regex.Escape(sym)}>").Count;
            Assert.True(calls >= 3, $"Expected >= 3 bl calls to {sym} in {optimization} disassembly, found {calls}.");
        }
        // Verify symmetric ISB barrier around DWT->CYCCNT reads.
        Assert.Contains("isb\tsy", disassembly);
    }

    [Fact]
    public void AddressZeroRawMappingAcceptedAndClassObjectCastRejected()
    {
        var rawZero = SemanticTests.Bind("""
            class[static] C {
                public function readZero(): u32 {
                    var p: view u32 = view u32 at ((0 as usize) as address);
                    return p;
                }
            }
            """);
        SemanticTests.Valid(rawZero);

        var objZero = SemanticTests.Bind("""
            class Thing {}
            class[static] C {
                public function bad(): Thing {
                    return ((0 as usize) as address) as Thing;
                }
            }
            """);
        Assert.False(objZero.Success);
    }

    private static async Task<string> Run(ToolchainReport toolchain, string name, params string[] arguments)
    {
        var tool = toolchain.Tools.Single(item => item.Name == name).Path!;
        var result = await ToolProcess.RunAsync(tool, arguments, Cancellation);
        Assert.True(result.Diagnostic is null, $"{name}: {result.Diagnostic}{Environment.NewLine}{result.StandardError}");
        return result.StandardOutput;
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
