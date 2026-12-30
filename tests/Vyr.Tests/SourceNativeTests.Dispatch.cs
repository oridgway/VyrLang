// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed partial class SourceNativeTests
{
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task MultiModuleDispatchWitnessUsesThinReferencesAndFixedSlots(OptimizationLevel level)
    {
        // §§9.6–9.9; CV-31–35 and CV-37–38.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "dispatch");
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Sources = [Path.Combine(fixtures, "main.vyr")],
            SourceRoots = new Dictionary<string, string> { ["App"] = fixtures },
            Optimization = level, Output = OutputKind.Firmware, ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        });
        var result = await driver.BuildProjectAsync(Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        Assert.EndsWith(":00000001FF", Assert.IsType<FirmwareImage>(native.Firmware).Hex.TrimEnd());
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var report = await driver.InspectToolchainAsync(Cancellation);
        var elf = Path.Combine(directory, "firmware.elf");
        Assert.Empty((await Run(report, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.Contains("AAPCS VFP", await Run(report, "llvm-readelf", "-A", Path.Combine(directory, "output.o")));
        var relocations = await Run(report, "llvm-readelf", "-r", Path.Combine(directory, "output.o"));
        Assert.Contains(".rel.vyr.descriptors", relocations);
        Assert.Contains(".rel.vyr.interface_tables", relocations);
        Assert.Matches(@"R_ARM_ABS32\s+\S+\s+vyr\.m\d+\.Leaf\.read", relocations);
        var sections = await Run(report, "llvm-readelf", "-SW", elf);
        Assert.Matches(@"\.vyr\.descriptors\s+PROGBITS", sections);
        Assert.Matches(@"\.vyr\.interface_tables\s+PROGBITS", sections);
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Matches(@"@vyr\.m\d+\.Leaf\.descriptor = private constant \[6 x i32\]", raw);
        Assert.Matches(@"@vyr\.m\d+\.Gauge\.descriptor = private constant \[1 x i32\]", raw);
        Assert.Matches(@"@vyr\.m\d+\.Leaf\.interfaces = private constant \[3 x i32\]", raw);
        Assert.DoesNotMatch(@"@vyr\.m\d+\.Base\.descriptor =", raw);
        Assert.Matches(@"getelementptr i32, ptr %x\d+, i32 -\d+", raw);
        Assert.Matches(@"getelementptr i32, ptr %x\d+, i32 [012]", raw);
        Assert.Matches(@"call i32 %x\d+\(i32 ", raw);
        Assert.Matches(@"call i32 @vyr\.m\d+\.Middle\.read\(i32 ", raw);
        Assert.DoesNotContain("malloc", raw);
        var machine = await Run(report, "llvm-objdump", "-d", elf);
        Assert.Matches(@"\bblx\s+r\d+", machine);
        await RunThinReferenceHost(report, level, raw);
    }
}
