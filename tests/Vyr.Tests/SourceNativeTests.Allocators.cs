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
    public async Task AllocatorWitnessExercisesRequestsFailuresAndCleanup(OptimizationLevel level)
    {
        // §§10.1–10.7, 11.5. CV-24–25, CV-36, CV-38 and CV-60.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "allocators.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(fixture).Source);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = level, Output = OutputKind.Firmware, ArtifactDirectory = _workspace.FullName,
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
        Assert.Contains("AAPCS VFP", await Run(report, "llvm-readelf", "-A", Path.Combine(directory, "output.o")));
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Contains("@vyr.Pool.region = hidden global [1024 x i8] zeroinitializer, section \".vyr.noinit.pool\", align 16", raw);
        Assert.Contains("@vyr.Main.persistent.storage.0 = private global", raw);
        Assert.Contains("@vyr.Main.counter.storage.0 = private global", raw);
        Assert.Contains("define hidden i1 @vyr.Pool.allocate(ptr %out, i32 %p0, i32 %p1)", raw);
        Assert.Matches(@"call i1 @vyr\.Pool\.allocate\(ptr %t\d+, i32 4, i32 16\)", raw);
        Assert.Matches(@"call i1 @vyr\.Pool\.allocate\(ptr %t\d+, i32 6, i32 2\)", raw);
        Assert.Contains("ret i1 false", raw);
        Assert.Contains("ret i1 true", raw);
        Assert.Contains("call void @vyr.Pool.deallocate(i32", raw);
        Assert.DoesNotContain("@vyr.Small.descriptor =", raw);
        Assert.DoesNotContain("@malloc(", raw);
        await RunThinReferenceHost(report, level, raw);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task PanicBypassesIncompleteAcquisitionCleanup(OptimizationLevel level)
    {
        var source = SourceText.Decode(Encoding.UTF8.GetBytes("""
            allocator[static] Pool {
                private var[alignment: 4] buffer: Storage[32];
                public var releases: u32 = 0;
                public function[failable: AllocationError] allocate(size: usize, alignment: usize): address {
                    if (size > Pool.buffer.SIZE) { fail AllocationError.OutOfMemory(size); }
                    return addr Pool.buffer;
                }
                public function deallocate(base: address): void { Pool.releases = Pool.releases + 1; }
            }
            class Item { public constructor(value: u32) {} }
            class[static] Test {
                private function argument(zero: u32): u32 { return 1 / zero; }
                public function run(zero: u32): u32 {
                    var instance = new Item(Test.argument(zero)) on Pool failed { return 99; };
                    release instance on Pool;
                    return Pool.releases;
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
            extern uint32_t run(uint32_t) __asm__("vyr.Test.run");
            extern uint32_t releases __asm__("vyr.Pool.releases");
            _Noreturn void __vyr_panic(uint32_t reason, uint32_t at) {
                _Exit(releases == 0 ? 64 + reason : 99);
            }
            int main(int argc, char **argv) { return run(argv[1][0] == 'p' ? 0 : 1); }
            """);
        Assert.Equal(66, (await ToolProcess.RunAsync(executable, ["p"], Cancellation)).ExitCode);
        Assert.Equal(1, (await ToolProcess.RunAsync(executable, ["s"], Cancellation)).ExitCode);
    }
}
