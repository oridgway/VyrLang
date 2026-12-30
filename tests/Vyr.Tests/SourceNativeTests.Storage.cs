// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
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
    public async Task StorageWitnessPreservesVolatileAccessWidthsAndCounts(OptimizationLevel level)
    {
        // §§7.7–7.9, 10.4, 14.2 and 14.9. CV-58 and CV-60.1/.3.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var input = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "storage.vyr");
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
        var elf = Path.Combine(directory, "firmware.elf");
        Assert.Empty((await Run(report, "llvm-nm", "--undefined-only", elf)).Trim());
        Assert.Matches(@"\.vyr\.noinit\s+NOBITS", await Run(report, "llvm-readelf", "-SW", elf));

        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Contains("section \".vyr.noinit.storage\", align 4", raw);
        Assert.Contains("section \".data.storage\"", raw);
        Assert.DoesNotContain("noalias", raw);
        Assert.DoesNotContain("getelementptr inbounds", raw);
        Assert.Contains("null_pointer_is_valid", raw);
        Assert.Matches(@"@vyr\.Main\.alias = hidden global i32 ptrtoint", raw);
        Assert.Contains("@\"__data_start\" = external global i8", raw);
        Assert.Contains("ptrtoint (ptr getelementptr (i8, ptr @\"__data_start\"", raw);
        var optimized = await File.ReadAllTextAsync(Path.Combine(directory, "optimized.ll"), Cancellation);
        foreach (var ir in new[] { raw, optimized })
        {
            foreach (var (bits, align, loads, stores) in new[] { (8, 1, 2, 1), (16, 2, 2, 1), (32, 4, 5, 2) })
            {
                Assert.Equal(loads, Regex.Matches(ir, $@"load volatile i{bits}, ptr .*align {align}\b").Count);
                Assert.Equal(stores, Regex.Matches(ir, $@"store volatile i{bits} .*align {align}\b").Count);
            }
        }
        var machine = await Run(report, "llvm-objdump", "-d", elf);
        Assert.Matches(@"\bldrb(?:\.w)?\s", machine);
        Assert.Matches(@"\bldrh(?:\.w)?\s", machine);
        Assert.Matches(@"\bldr(?:\.w)?\s", machine);
        Assert.Matches(@"\bstrb(?:\.w)?\s", machine);
        Assert.Matches(@"\bstrh(?:\.w)?\s", machine);
        Assert.Matches(@"\bstr(?:\.w)?\s", machine);

        // Exercise the RAM path using low-address static storage on the host.
        // The physical GPIO direction read stays in the Teensy entry wrapper.
        var executable = await CompileCollectionHost(report, level, raw, """
            #include <stdint.h>
            extern int exercise(uint32_t) __asm__("vyr.Main.exercise");
            _Alignas(4) static unsigned char storage[8];
            int main(void) {
                return exercise((uint32_t)(uintptr_t)storage);
            }
            """);
        Assert.Equal(0, (await ToolProcess.RunAsync(executable, [], Cancellation)).ExitCode);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task MappedSliceChecksRepresentationBeforeAnyElementAccess(OptimizationLevel level)
    {
        var source = SourceText.Decode(Encoding.UTF8.GetBytes("""
            class[static] Test {
                public function lengthOf(base: address, count: i64): usize {
                    var mapped: view Slice<u32> = view Slice<u32> at base length count;
                    return mapped.LENGTH;
                }
            }
            """)).Source!;
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = level, Output = OutputKind.Object, ArtifactDirectory = _workspace.FullName,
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
            extern uint32_t lengthOf(uint32_t, int64_t) __asm__("vyr.Test.lengthOf");
            _Noreturn void __vyr_panic(uint32_t reason, uint32_t location) { _Exit(64 + reason); }
            int main(int argc, char **argv) {
                switch (argv[1][0]) {
                case 'n': return lengthOf(0, -1);
                case 'w': return lengthOf(0, INT64_C(4294967296));
                case 's': return lengthOf(0, INT64_C(1073741824));
                case 'a': return lengthOf(3, 1);
                case 'e': return lengthOf(UINT32_C(0xfffffffc), 1);
                default: return lengthOf(3, 0);
                }
            }
            """);
        foreach (var (argument, code) in new (string, int)[] { ("n", 71), ("w", 71), ("s", 71), ("a", 71), ("e", 71), ("v", 0) })
            Assert.Equal(code, (await ToolProcess.RunAsync(executable, [argument], Cancellation)).ExitCode);
    }
}
