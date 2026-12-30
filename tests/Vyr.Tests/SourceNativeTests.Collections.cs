// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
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
    public async Task CollectionWitnessRunsOnHostAndLinksForArm(OptimizationLevel level)
    {
        // CV-05, CV-06, CV-58. Retargeted slices point only into static sections
        // below 4 GiB, retaining the target's 32-bit descriptor representation.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "collections.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(input).Source);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = level,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = Path.Combine(platform, "smoke.ld"),
            NativeInputs = [Path.Combine(platform, "boot.S"), Path.Combine(platform, "startup.S")],
        });
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        Assert.EndsWith(":00000001FF", Assert.IsType<FirmwareImage>(native.Firmware).Hex.TrimEnd());
        var directory = Assert.IsType<string>(native.ArtifactDirectory);
        var report = await driver.InspectToolchainAsync(Cancellation);
        Assert.Empty((await Run(report, "llvm-nm", "--undefined-only", Path.Combine(directory, "firmware.elf"))).Trim());
        var sections = await Run(report, "llvm-readelf", "-SW", Path.Combine(directory, "firmware.elf"));
        Assert.Matches(@"\.vyr\.noinit\s+NOBITS", sections);
        Assert.Contains("AAPCS VFP", await Run(report, "llvm-readelf", "-A", Path.Combine(directory, "output.o")));
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Contains("icmp ule i64", raw);
        Assert.Contains("load i16, ptr", raw);
        Assert.Contains("align 1", raw);
        Assert.DoesNotContain("llvm.memcpy", raw);
        var executable = await CompileCollectionHost(report, level, raw, """
            #include <stdint.h>
            #include <string.h>
            #include <unistd.h>
            extern int __vyr_entry(void);
            extern void copyRow(int16_t *, const int16_t *) __asm__("vyr.Main.copyRow");

            int main(void) {
                alarm(4);
                int result = __vyr_entry();
                if (result != 0) return result;
                const int16_t initial[] = {3, 5, 7, 11};
                int16_t overlap[] = {3, 5, 7, 11, 0};
                copyRow(overlap + 1, overlap);
                return memcmp(overlap + 1, initial, sizeof initial) == 0 ? 0 : 10;
            }
            """);
        var execution = await ToolProcess.RunAsync(executable, [], Cancellation);
        Assert.Equal(0, execution.ExitCode);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task CheckedCollectionOperationsPanicBeforeInvalidMemoryAccess(OptimizationLevel level)
    {
        var source = SourceText.Decode(Encoding.UTF8.GetBytes("""
            class[static] Checks {
                private var values: Array<u32>[2] = [17, 29];
                public function indexed(index: i64): u32 { return Checks.values[index]; }
                public function range(start: i64, end: u64): usize {
                    var s: view Slice<u32> = view Checks.values[start..end];
                    return s.LENGTH;
                }
                private var text: String[4] = "abc";
                private function shrink(): usize { Checks.text = ""; return 0; }
                public function liveIndex(): char { return Checks.text[Checks.shrink()]; }
                public function liveRange(): usize {
                    var s: view Slice<char> = view Checks.text[Checks.shrink()..1];
                    return s.LENGTH;
                }
                private var tiny: String[3] = "ab";
                public function append(): usize {
                    Checks.tiny.append(Checks.tiny);
                    return Checks.tiny.LENGTH;
                }
                public function replace(): usize {
                    var bigger: String[6] = "abcdef";
                    Checks.tiny = bigger;
                    return Checks.tiny.LENGTH;
                }
            }
            """)).Source!;
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = level,
            Output = OutputKind.Object,
            ArtifactDirectory = _workspace.FullName,
        });
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var report = await driver.InspectToolchainAsync(Cancellation);
        var raw = await File.ReadAllTextAsync(Path.Combine(native.ArtifactDirectory!, "raw.ll"), Cancellation);
        var executable = await CompileCollectionHost(report, level, raw, """
            #include <stdint.h>
            #include <stdlib.h>
            extern uint32_t indexed(int64_t) __asm__("vyr.Checks.indexed");
            extern uint32_t range(int64_t, uint64_t) __asm__("vyr.Checks.range");
            extern uint32_t liveIndex(void) __asm__("vyr.Checks.liveIndex");
            extern uint32_t liveRange(void) __asm__("vyr.Checks.liveRange");
            extern uint32_t append(void) __asm__("vyr.Checks.append");
            extern uint32_t replace(void) __asm__("vyr.Checks.replace");
            extern uint32_t tiny[] __asm__("vyr.Checks.tiny");
            _Noreturn void __vyr_panic(uint32_t reason, uint32_t location) {
                if (reason == 8 && (tiny[0] != 2 || tiny[1] != 'a' || tiny[2] != 'b')) _Exit(10);
                _Exit(64 + reason);
            }
            int main(int argc, char **argv) {
                switch (argv[1][0]) {
                case 'n': return indexed(-1);
                case 'w': return indexed(INT64_C(4294967296));
                case 'b': return indexed(2);
                case 'r': return range(2, 1);
                case 'e': return range(0, UINT64_C(4294967296));
                case 'l': return liveIndex();
                case 't': return liveRange();
                case 'a': return append();
                case 'c': return replace();
                default: return !(range(2, 2) == 0 && indexed(1) == 29);
                }
            }
            """);
        foreach (var (arg, code) in new (string, int)[] { ("n", 69), ("w", 69), ("b", 69), ("r", 70), ("e", 70), ("a", 72), ("c", 72), ("l", 69), ("t", 70), ("v", 0) })
            Assert.Equal(code, (await ToolProcess.RunAsync(executable, [arg], Cancellation)).ExitCode);
    }

    private async Task<string> CompileCollectionHost(ToolchainReport report, OptimizationLevel level, string raw, string source)
    {
        var ir = Path.Combine(_workspace.FullName, "collections-host.ll");
        var glue = Path.Combine(_workspace.FullName, "collections-host.c");
        var executable = Path.Combine(_workspace.FullName, "collections-host");
        await File.WriteAllTextAsync(ir, string.Join('\n', raw.Split('\n')
            .Where(line => !line.StartsWith("target ", StringComparison.Ordinal))), Cancellation);
        await File.WriteAllTextAsync(glue, source, Cancellation);
        await Run(report, "clang", $"-{level}", "-no-pie", "-Wno-override-module", ir, glue, "-o", executable);
        return executable;
    }
}
