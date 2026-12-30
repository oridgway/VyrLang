// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Source;
using Xunit;

namespace Vyr.Tests;

public sealed partial class SourceNativeTests
{
    public static TheoryData<string, OptimizationLevel> AspectSignalWitnesses { get; } = MakeCases();

    private static TheoryData<string, OptimizationLevel> MakeCases()
    {
        var cases = new TheoryData<string, OptimizationLevel>();
        foreach (string witness in new[] { "aspects", "signals", "aspect-panic", "signal-panic", "signal-depth" })
        {
            cases.Add(witness, OptimizationLevel.O0);
            cases.Add(witness, OptimizationLevel.O2);
        }
        return cases;
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [MemberData(nameof(AspectSignalWitnesses))]
    public async Task AspectSignalWitnessesLinkReproducibly(string witness, OptimizationLevel optimization)
    {
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", $"{witness}.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(input).Source);
        string linker = Path.Combine(platform, "smoke.ld");
        if (witness == "signal-depth")
        {
            string overrideScript = Path.Combine(_workspace.FullName, "depth.ld");
            await File.WriteAllTextAsync(overrideScript, $"__vyr_stack_size = 128K;\nINCLUDE \"{linker}\"\n", Cancellation);
            linker = overrideScript;
        }

        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = linker,
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        });
        var first = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(first.Semantics);
        var native = Assert.IsType<IrBuildResult>(first.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var image = Assert.IsType<FirmwareImage>(native.Firmware);
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var elf = Path.Combine(directory, "firmware.elf");
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.Contains("Machine:                           ARM", await Run(toolchain, "llvm-readelf", "-h", elf));
        Assert.EndsWith(":00000001FF", image.Hex.TrimEnd());
        var map = await File.ReadAllTextAsync(Path.Combine(directory, "firmware.map"), Cancellation);
        Assert.Contains("__vyr_entry", map);
        var second = await driver.BuildSourceAsync(source, Cancellation);
        var repeated = Assert.IsType<FirmwareImage>(second.Native?.Firmware);
        Assert.Equal(image.Elf, repeated.Elf);
        Assert.Equal(image.Hex, repeated.Hex);
    }
}
