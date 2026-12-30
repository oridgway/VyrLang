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
    public async Task ClassWitnessRunsWithThinReferencesAndLinksForArm(OptimizationLevel level)
    {
        // §§9.1–9.5, 9.9, 10.6. The retargeted witness keeps the target's
        // four-byte object references and uses a low-address stack.
        var platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "semantic", "classes.vyr");
        var source = Assert.IsType<SourceText>(SourceText.ReadFile(path).Source);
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
        Assert.Contains(".vyr.descriptors", await Run(report, "llvm-readelf", "-SW", elf));
        var raw = await File.ReadAllTextAsync(Path.Combine(directory, "raw.ll"), Cancellation);
        Assert.Contains("@vyr.Counter.descriptor = private constant [4 x i32]", raw);
        Assert.DoesNotContain("@vyr.Cell.descriptor", raw);
        Assert.Contains("alloca [12 x i8], align 4", raw);
        Assert.Contains("alloca [1 x i8], align 1", raw);
        Assert.Contains("store i32 ptrtoint (ptr getelementptr (i32, ptr @vyr.Counter.descriptor, i32 3) to i32)", raw);
        Assert.Matches(@"call void %x\d+\(i32 ", raw);
        Assert.Matches(@"load volatile i32, ptr .+, align 4", raw);
        Assert.Matches(@"store volatile i32 .+, align 4", raw);
        Assert.DoesNotContain("malloc", raw);
        var machine = await Run(report, "llvm-objdump", "-d", elf);
        Assert.Matches(@"\bblx\s+r\d+", machine);

        await RunThinReferenceHost(report, level, raw);
    }

    private async Task RunThinReferenceHost(ToolchainReport report, OptimizationLevel level, string raw)
    {
        var executable = await CompileCollectionHost(report, level, raw, """
            #define _GNU_SOURCE
            #include <pthread.h>
            #include <stdint.h>
            #include <sys/mman.h>
            #include <unistd.h>
            extern int __vyr_entry(void);
            static void *run(void *ignored) { return (void *)(intptr_t)__vyr_entry(); }
            int main(void) {
                alarm(4);
                const size_t length = 512 * 1024;
                void *stack = mmap(0, length, PROT_READ | PROT_WRITE,
                    MAP_PRIVATE | MAP_ANONYMOUS | MAP_32BIT, -1, 0);
                pthread_attr_t attributes;
                pthread_t thread;
                void *status;
                if (stack == MAP_FAILED || pthread_attr_init(&attributes) ||
                    pthread_attr_setstack(&attributes, stack, length) ||
                    pthread_create(&thread, &attributes, run, 0) || pthread_join(thread, &status))
                    return 100;
                return (int)(intptr_t)status;
            }
            """);
        Assert.Equal(0, (await ToolProcess.RunAsync(executable, [], Cancellation)).ExitCode);
    }
}
