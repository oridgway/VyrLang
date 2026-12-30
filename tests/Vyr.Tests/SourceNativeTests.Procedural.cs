// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed partial class SourceNativeTests
{
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task ProceduralSourceLinksForArmAndExecutesWhenRetargetedToHost(OptimizationLevel optimization)
    {
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "procedural.vyr");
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
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        var inlined = await File.ReadAllTextAsync(Path.Combine(directory, "inlined.ll"), Cancellation);
        Assert.Matches(@"\bcall i32 @vyr\.Main\.bump\(", raw);
        Assert.DoesNotMatch(@"\bcall[^\n]*@vyr\.Main\.bump\(", inlined);
        Assert.Contains("alwaysinline", inlined);
        Assert.Contains("noinline", inlined);
        Assert.Contains("switch i32", inlined);
        Assert.Contains("global ptr @vyr.Main.adjust", inlined);
        Assert.Matches(@"\bcall i32 %\w+\(i32 %\w+\)", inlined);

        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var arm = Path.Combine(directory, "firmware.elf");
        var armObject = Path.Combine(directory, "output.o");
        Assert.Contains("AAPCS VFP", await Run(toolchain, "llvm-readelf", "-A", armObject));
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", arm)).Trim());
        string symbols = await Run(toolchain, "llvm-readelf", "-sW", arm);
        Assert.Matches(@"\b[0-9a-f]*[13579bdf]\s+\d+\s+FUNC[^\n]+vyr\.Main\.adjust", symbols);
        var assembly = await Run(toolchain, "llvm-objdump", "-d", "--mattr=+fp-armv8d16", arm);
        Assert.Contains("vfma.f32", assembly);
        Assert.Contains("vfma.f64", assembly);
        Assert.DoesNotMatch(@"\bb(?:l|\.w)?\s+[^\n]*<vyr\.Main\.bump>", assembly);
        Assert.Matches(@"\bbl\s+[^\n]*<vyr\.Main\.advance>", assembly);
        var indirect = await Run(toolchain, "llvm-objdump", "-d", "--disassemble-symbols=vyr.Main.invoke", arm);
        Assert.Matches(@"\bb(?:l)?x\s+r\d", indirect);

        var hostIr = Path.Combine(directory, "host.ll");
        var glue = Path.Combine(directory, "host.c");
        var executable = Path.Combine(directory, "procedural-checks");
        await File.WriteAllTextAsync(hostIr,
            string.Join('\n', inlined.Split('\n').Where(line => !line.StartsWith("target ", StringComparison.Ordinal))),
            Cancellation);
        await File.WriteAllTextAsync(glue, """
            #include <unistd.h>
            extern int __vyr_entry(void);
            int main(void) { alarm(4); return __vyr_entry(); }
            """, Cancellation);
        await Run(toolchain, "clang", $"-{optimization}", "-Wno-override-module", hostIr, glue, "-lm", "-o", executable);
        var execution = await ToolProcess.RunAsync(executable, [], Cancellation);
        Assert.True(execution.ExitCode == 0, execution.Diagnostic?.ToString());
    }
}
