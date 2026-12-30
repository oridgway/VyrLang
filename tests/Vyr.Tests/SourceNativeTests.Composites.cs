// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.RegularExpressions;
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
    public async Task CompositeWitnessPreservesPackedBytesOnHostAndInArmImage(OptimizationLevel optimization)
    {
        // §§5.2–5.6, L-004.3–16, CV-16 and CV-58. The C harness uses
        // compiler-private symbols solely to supply and inspect representation bytes.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "composites.vyr");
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
        Assert.Empty(result.Semantics.Diagnostics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var firmware = Assert.IsType<FirmwareImage>(native.Firmware);
        Assert.EndsWith(":00000001FF", firmware.Hex.TrimEnd());
        string directory = Assert.IsType<string>(native.ArtifactDirectory);
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Matches(@"load i32, ptr %\w+, align 1", raw);
        Assert.Contains("define hidden void @vyr.Main.clone(ptr %out, ptr %p0)", raw);
        Assert.Contains("call void @vyr.clear.padding", raw);
        Assert.Contains("switch i16", raw);
        Assert.DoesNotContain("llvm.memcpy", raw);

        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var arm = Path.Combine(directory, "firmware.elf");
        var armObject = Path.Combine(directory, "output.o");
        Assert.Contains("AAPCS VFP", await Run(toolchain, "llvm-readelf", "-A", armObject));
        Assert.Empty((await Run(toolchain, "llvm-nm", "--undefined-only", arm)).Trim());
        string symbols = await Run(toolchain, "llvm-nm", "--format=posix", arm);
        uint dataStart = Address("__data_start");
        uint stored = Address("vyr.Main.stored");
        string dataPath = Path.Combine(directory, "data.bin");
        await Run(toolchain, "llvm-objcopy", "--dump-section", $".data={dataPath}", arm, Path.Combine(directory, "dump.elf"));
        var data = await File.ReadAllBytesAsync(dataPath, Cancellation);
        var initial = data.AsSpan((int)(stored - dataStart), 16).ToArray();
        Assert.Equal(new byte[] { 7, 9, 0xdd, 0xcc, 0xbb, 0xaa, 0, 0, 0, 0xfe, 0xff }, initial[..11]);
        Assert.Equal(new byte[] { 42, 0, 0, 0 }, initial[12..]);

        var hostIr = Path.Combine(directory, "host.ll");
        var glue = Path.Combine(directory, "host.c");
        var executable = Path.Combine(directory, "composite-checks");
        await File.WriteAllTextAsync(hostIr,
            string.Join('\n', raw.Split('\n').Where(line => !line.StartsWith("target ", StringComparison.Ordinal))),
            Cancellation);
        await File.WriteAllTextAsync(glue, """
            #include <unistd.h>
            #include <string.h>
            extern int __vyr_entry(void);
            extern void copyWire(unsigned char *, const unsigned char *) __asm__("vyr.Main.copyWire");

            int main(void) {
                alarm(4);
                int witness = __vyr_entry();
                if (witness != 0) return witness;
                const unsigned char initial[10] = {9, 0xdd, 0xcc, 0xbb, 0xaa, 0xa1, 0xb2, 0xc3, 3, 0};
                unsigned char overlap[11];
                memcpy(overlap, initial, sizeof initial);
                copyWire(overlap + 1, overlap);
                return memcmp(initial, overlap + 1, sizeof initial) == 0 ? 0 : 10;
            }
            """, Cancellation);
        await Run(toolchain, "clang", $"-{optimization}", "-Wno-override-module", hostIr, glue, "-o", executable);
        var execution = await ToolProcess.RunAsync(executable, [], Cancellation);
        Assert.True(execution.ExitCode == 0, execution.Diagnostic?.ToString());

        uint Address(string name)
        {
            var match = Regex.Match(symbols, $@"(?m)^{Regex.Escape(name)}\s+\S\s+([0-9a-f]+)\b");
            Assert.True(match.Success, $"Missing symbol {name}.");
            return uint.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
    }
}
