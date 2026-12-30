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
    public async Task CircularModuleWitnessLinksForArmAndExecutesWhenRetargetedToHost(OptimizationLevel optimization)
    {
        // MOD-07/08/14/15/20/21/23/24; sections 3.1–3.5 and 13.3.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var sources = Path.Combine(AppContext.BaseDirectory, "fixtures", "modules");
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            Sources = [Path.Combine(sources, "main.vyr")],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["App"] = sources,
                ["Lib"] = Path.Combine(sources, "lib"),
            },
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        });
        var result = await driver.BuildProjectAsync(Cancellation);
        SemanticTests.Valid(result.Semantics);
        Assert.Equal(4, result.Semantics.Modules.Length);
        Assert.Equal(2, result.Semantics.Program.Fields.Length);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());
        string directory = Assert.IsType<string>(native.ArtifactDirectory);
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        var inlined = await File.ReadAllTextAsync(Path.Combine(directory, "inlined.ll"), Cancellation);
        Assert.Matches(@"\bcall i32 @vyr\.m\d+\.Shared\.increment\(", raw);
        Assert.DoesNotMatch(@"\bcall[^\n]*\.Shared\.increment\(", inlined);
        Assert.Matches(@"\bcall i32 %\w+\(i32 %\w+\)", inlined);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(inlined,
            @"(?m)^define hidden i32 @vyr\.m\d+\.SharedCheck\.confirm\(").Count);

        var tools = await driver.InspectToolchainAsync(Cancellation);
        var arm = Path.Combine(directory, "firmware.elf");
        var armObject = Path.Combine(directory, "output.o");
        Assert.Contains("AAPCS VFP", await Run(tools, "llvm-readelf", "-A", armObject));
        Assert.Empty((await Run(tools, "llvm-nm", "--undefined-only", arm)).Trim());
        Assert.Contains("__vyr_entry", await Run(tools, "llvm-nm", "--defined-only", arm));

        var hostIr = Path.Combine(directory, "host.ll");
        var glue = Path.Combine(directory, "host.c");
        var executable = Path.Combine(directory, "module-checks");
        await File.WriteAllTextAsync(hostIr,
            string.Join('\n', inlined.Split('\n').Where(line => !line.StartsWith("target ", StringComparison.Ordinal))),
            Cancellation);
        await File.WriteAllTextAsync(glue, """
            #include <unistd.h>
            extern int __vyr_entry(void);
            int main(void) { alarm(4); return __vyr_entry(); }
            """, Cancellation);
        await Run(tools, "clang", $"-{optimization}", "-Wno-override-module", hostIr, glue, "-o", executable);
        var execution = await ToolProcess.RunAsync(executable, [], Cancellation);
        Assert.True(execution.ExitCode == 0, execution.Diagnostic?.ToString());
    }
}
