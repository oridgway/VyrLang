// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed partial class SourceNativeTests
{
    [Fact(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    public async Task NativeLinkRejectsSeparatelyGeneratedVyrSourceGraphs()
    {
        var driver = new CompilationDriver(new CompilationConfiguration { ArtifactDirectory = _workspace.FullName });
        var first = await driver.BuildSourceAsync(LexerTests.Decode("class[static] A { public function f(): void {} }"), Cancellation);
        var second = await driver.BuildSourceAsync(LexerTests.Decode("class[static] B { public function g(): void {} }"), Cancellation);
        Assert.True(first.Success);
        Assert.True(second.Success);
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var linker = toolchain.Tools.Single(tool => tool.Name == "ld.lld").Path!;
        var result = await ToolProcess.RunAsync(linker,
            ["-r", Path.Combine(first.Native!.ArtifactDirectory!, "output.o"),
             Path.Combine(second.Native!.ArtifactDirectory!, "output.o"), "-o", Path.Combine(_workspace.FullName, "invalid.o")],
            Cancellation);
        Assert.NotNull(result.Diagnostic);
        Assert.Contains("duplicate symbol: __vyr_source_graph", result.StandardError);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData("atomics", OptimizationLevel.O0, false, false)]
    [InlineData("atomics", OptimizationLevel.O2, false, false)]
    [InlineData("atomics", OptimizationLevel.O2, true, false)]
    [InlineData("atomic-irq", OptimizationLevel.O0, false, false)]
    [InlineData("atomic-irq", OptimizationLevel.O2, false, false)]
    [InlineData("atomic-irq", OptimizationLevel.O2, true, false)]
    [InlineData("native", OptimizationLevel.O0, false, false)]
    [InlineData("native", OptimizationLevel.O2, false, false)]
    [InlineData("native", OptimizationLevel.O2, true, false)]
    [InlineData("floating", OptimizationLevel.O0, false, false)]
    [InlineData("floating", OptimizationLevel.O2, false, false)]
    [InlineData("floating", OptimizationLevel.O0, false, true)]
    [InlineData("floating", OptimizationLevel.O2, false, true)]
    public async Task HardwareWitnessesLinkAndRetainTheExpectedInstructions(
        string witness, OptimizationLevel optimization, bool lto, bool ftz)
    {
        string platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        string fixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic");
        var config = new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
            Lto = lto,
            FloatingPoint = new() { FlushToZero = ftz },
        };
        var toolchain = await new CompilationDriver(config).InspectToolchainAsync(Cancellation);
        if (witness == "native")
        {
            string obj = Path.Combine(_workspace.FullName, "abi.o");
            await Run(toolchain, "clang", "--target=thumbv7em-unknown-none-eabihf", "-mcpu=cortex-m7",
                "-mthumb", "-mfpu=fpv5-d16", "-mfloat-abi=hard", "-ffreestanding", "-fno-unwind-tables",
                "-fno-asynchronous-unwind-tables", $"-{optimization}", "-c", Path.Combine(fixture, "native-abi.c"), "-o", obj);
            config = config with { NativeInputs = [.. config.NativeInputs, obj, Path.Combine(fixture, "native-abi.S")] };
        }
        var driver = new CompilationDriver(config);
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(Path.Combine(fixture, $"{witness}.vyr")).Source);
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        string elf = Path.Combine(directory, "firmware.elf");
        string disassembly = await Run(toolchain, "llvm-objdump", "-d", "--mcpu=cortex-m7", "--mattr=+fp-armv8d16", elf);
        string symbols = await Run(toolchain, "llvm-nm", "--defined-only", elf);
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.DoesNotContain("__atomic_", symbols);
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());
        if (witness == "atomics")
        {
            Assert.Matches(@"(?m)^200[0-7][0-9a-f]{4}\s+\w\s+atomic_dtcm$", symbols);
            Assert.Matches(@"(?m)^202[0-7][0-9a-f]{4}\s+\w\s+atomic_ocram$", symbols);
            foreach (var instruction in new[] { "ldrexb", "strexb", "ldrexh", "strexh", "ldrex", "strex", "clrex", "dmb" })
                Assert.Contains(instruction, disassembly);
        }
        if (witness == "atomic-irq")
            Assert.Contains("vyr_systick_handler", symbols);
        if (witness == "native")
        {
            foreach (var symbol in new[] { "vyr_narrow", "vyr_mix", "vyr_raw_bump", "c_mix", "vyr_abi_data" })
                Assert.Contains(symbol, symbols);
            var body = await Run(toolchain, "llvm-objdump", "-d", "--disassemble-symbols=vyr_raw_bump", elf);
            Assert.Contains("adds", body);
            Assert.Contains("bx", body);
            Assert.DoesNotContain("push", body);
        }

        var repeated = await driver.BuildSourceAsync(source, Cancellation);
        var copy = Assert.IsType<FirmwareImage>(repeated.Native?.Firmware);
        Assert.Equal(firmware.Elf, copy.Elf);
        Assert.Equal(firmware.Hex, copy.Hex);
    }
}
