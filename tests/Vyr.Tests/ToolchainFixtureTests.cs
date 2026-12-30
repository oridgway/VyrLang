// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using Vyr.Compiler;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed class ToolchainFixtureTests : IDisposable
{
    public static bool Enabled => Environment.GetEnvironmentVariable("VYR_TEST_TOOLCHAIN") == "1";
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-probes-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task RuntimeDiscoveryAcceptsAnExplicitCopyAndRejectsIncompatibleArchives()
    {
        var configuration = new CompilationConfiguration();
        var discovered = await ToolchainDiscovery.InspectAsync(configuration, Cancellation);
        Assert.True(discovered.Success, string.Join(Environment.NewLine, discovered.Diagnostics));
        Assert.Equal("LLVM compiler-rt builtins", discovered.Runtime.Provider);
        Assert.DoesNotContain(discovered.Tools, tool => tool.Name == "arm-none-eabi-gcc");

        var explicitArchive = Path.Combine(_workspace.FullName, "explicit builtins.a");
        File.Copy(discovered.Runtime.Archive!, explicitArchive);
        var explicitReport = await ToolchainDiscovery.InspectAsync(configuration with { RuntimeArchive = explicitArchive }, Cancellation);
        Assert.True(explicitReport.Success, string.Join(Environment.NewLine, explicitReport.Diagnostics));
        Assert.Equal(explicitArchive, explicitReport.Runtime.Archive);
        Assert.Equal(discovered.Runtime.Sha256, explicitReport.Runtime.Sha256);

        async Task Run(string name, params string[] arguments)
        {
            var path = discovered.Tools.Single(tool => tool.Name == name).Path!;
            var result = await ToolProcess.RunAsync(path, arguments, Cancellation);
            Assert.Null(result.Diagnostic);
        }

        var source = Path.Combine(_workspace.FullName, "marker.c");
        await File.WriteAllTextAsync(source, "void __compilerrt_abort_impl(void) {}\n", Cancellation);
        var obj = Path.Combine(_workspace.FullName, "marker.o");
        foreach (var target in new[] { "host", "soft", "hard" })
        {
            var flags = target == "host" ? Array.Empty<string>() :
                new[] { "--target=thumbv7em-unknown-none-eabihf", "-mcpu=cortex-m7", "-mfpu=fpv5-d16",
                    $"-mfloat-abi={target}" };
            await Run("clang", [.. flags, "-ffreestanding", "-c", source, "-o", obj]);
            var invalidArchive = Path.Combine(_workspace.FullName, target + ".a");
            await Run("llvm-ar", "rcs", invalidArchive, obj);
            var invalid = await ToolchainDiscovery.InspectAsync(configuration with { RuntimeArchive = invalidArchive }, Cancellation);
            Assert.False(invalid.Runtime.Valid);
            Assert.Equal(invalidArchive, invalid.Runtime.Archive);
            Assert.Contains(invalid.Diagnostics, error => error.Message.Contains("does not export '__aeabi_ldivmod'", StringComparison.Ordinal));
            Assert.Equal(target != "hard", invalid.Diagnostics.Any(error =>
                error.Message.Contains("Expected ELF32", StringComparison.Ordinal)));

            if (target == "soft")
            {
                var mixed = Path.Combine(_workspace.FullName, "mixed.a");
                File.Copy(discovered.Runtime.Archive!, mixed);
                await Run("llvm-ar", "r", mixed, obj);
                var mixedReport = await ToolchainDiscovery.InspectAsync(configuration with { RuntimeArchive = mixed }, Cancellation);
                Assert.False(mixedReport.Runtime.Valid);
                Assert.Equal(discovered.Runtime.Helpers, mixedReport.Runtime.Helpers);
                Assert.Contains(mixedReport.Diagnostics, error => error.Message.Contains("Expected ELF32", StringComparison.Ordinal));
            }
        }
    }

    // Host-side ABI and instruction probes for LANGUAGE §§14.6–14.10.
    // CV-03, CV-52 and CV-59 provide related language vectors for later phases.
    [Theory(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task FixturesProduceExpectedArmObjects(OptimizationLevel optimization)
    {
        var configuration = new CompilationConfiguration
        {
            Optimization = optimization,
            ArtifactDirectory = _workspace.FullName,
        };
        var driver = new CompilationDriver(configuration);
        var report = await driver.InspectToolchainAsync(Cancellation);
        Assert.True(report.Success, string.Join(Environment.NewLine, report.Diagnostics));
        Assert.Equal(["__aeabi_ldivmod", "__aeabi_uldivmod"], report.Runtime.Helpers);

        var target = configuration.Target;
        var reference = Path.Combine(_workspace.FullName, "target.o");
        await Run("clang", $"--target={target.ClangTarget}", $"-mcpu={target.Cpu}",
            $"-mfpu={target.Fpu}", $"-mfloat-abi={target.FloatAbi}", "-ffreestanding",
            $"-{optimization}", "-c", Fixture("target.c"), "-o", reference);
        await AssertElfAbi(reference);

        var smoke = await Build("vyr-smoke.ll");
        await AssertElfAbi(smoke);
        var assembly = await Disassemble(smoke);
        Assert.Matches(@"\bvadd\.f32\b", assembly);
        Assert.Matches(@"\bvadd\.f64\b", assembly);
        Assert.Matches(@"(?m)^\s*[a-f0-9]+:.*\bb(?:\.n)?\s+.*<vyr_infinite_loop", assembly);

        var hardware = await Build("vyr-hardware-nounwind.ll");
        assembly = await Disassemble(hardware);
        foreach (var instruction in new[] { "ldrb", "ldrh", "ldr", "str", "ldrexb", "strexb",
                     "ldrexh", "strexh", "ldrex", "strex", "dmb", "rev" })
            Assert.Matches($@"\b{instruction}\b", assembly);
        if (optimization == OptimizationLevel.O2)
        {
            Assert.Matches(@"\bclrex\b", assembly);
            var reads = assembly.Split("<vyr_volatile_reads>:")[1].Split("\n\n")[0];
            Assert.Equal(2, Regex.Matches(reads, @"\bldr(\.w)?\s").Count);
        }
        Assert.Matches(@"(?m)\.dma\s+PROGBITS\s+(?:\S+\s+){2}0*20\s+\S+\s+\S+\s+0\s+0\s+32\s*$",
            await Run("llvm-readelf", "-SW", hardware));
        Assert.Empty((await Run("llvm-nm", "--undefined-only", hardware)).Trim());

        var extra = await Build("vyr-hardware-extra.ll");
        assembly = await Disassemble(extra);
        var standalone = await Run("llvm-objdump", "-d", "-j", ".vyr_asm", extra);
        Assert.Matches(@"\badds?\b", standalone);
        Assert.Matches(@"\bbx\s+lr\b", standalone);
        Assert.Equal(2, Regex.Matches(standalone, @"(?m)^\s*[a-f0-9]+:").Count);
        Assert.Matches(@"\bvadd\.f32\b", assembly);
        Assert.Matches(@"\bldrex\b", assembly);
        Assert.Matches(@"\bstrex\b", assembly);
        Assert.Empty((await Run("llvm-nm", "--undefined-only", extra)).Trim());

        var helpers = await Build("vyr-helpers.ll");
        var undefined = await Run("llvm-nm", "--undefined-only", helpers);
        foreach (var helper in report.Runtime.Helpers)
            Assert.Contains(helper, undefined);
        var relocatable = Path.Combine(_workspace.FullName, "helper-probe.o");
        await Run("ld.lld", "-r", helpers, report.Runtime.Archive!, "-o", relocatable);
        Assert.Empty((await Run("llvm-nm", "--undefined-only", relocatable)).Trim());

        async Task<string> Build(string fixture)
        {
            var result = await driver.BuildIrAsync(await File.ReadAllTextAsync(Fixture(fixture), Cancellation), Cancellation);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var directory = Assert.IsType<string>(result.ArtifactDirectory);
            Assert.All(new[] { "raw.ll", "optimized.ll", "target.s", "output.o" },
                name => Assert.True(File.Exists(Path.Combine(directory, name)), name));
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(directory, "output.o"), Cancellation), result.ObjectCode);
            return Path.Combine(directory, "output.o");
        }

        Task<string> Disassemble(string file) =>
            Run("llvm-objdump", "-d", $"--mcpu={target.Cpu}", "--mattr=+fp-armv8d16", file);

        async Task AssertElfAbi(string file)
        {
            var elf = await Run("llvm-readelf", "-h", "-A", file);
            foreach (var fact in new[] { "ELF32", "little endian", "ARM v7E-M", "Thumb-2",
                         "ARMv8-a FP-D16", "AAPCS VFP", "8-byte alignment" })
                Assert.Contains(fact, elf);
        }

        async Task<string> Run(string name, params string[] arguments)
        {
            var path = report.Tools.Single(tool => tool.Name == name).Path!;
            var result = await ToolProcess.RunAsync(path, arguments, Cancellation);
            Assert.True(result.Diagnostic is null, result.Diagnostic?.ToString());
            return result.StandardOutput;
        }
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task VerifiedIrOnlyAndInvalidIrStopBeforeObjectEmission()
    {
        var config = new CompilationConfiguration { Output = OutputKind.Ir };
        var ir = await File.ReadAllTextAsync(Fixture("vyr-smoke.ll"), Cancellation);
        var good = await new CompilationDriver(config).BuildIrAsync(ir, Cancellation);
        Assert.True(good.Success, string.Join(Environment.NewLine, good.Diagnostics));
        Assert.Equal(ir, good.Ir);
        Assert.Null(good.ObjectCode);
        Assert.Null(good.ArtifactDirectory);

        var bad = await new CompilationDriver(config with
        {
            Output = OutputKind.Object,
            ArtifactDirectory = _workspace.FullName,
        }).BuildIrAsync("invalid LLVM IR", Cancellation);
        Assert.False(bad.Success);
        Assert.Null(bad.ObjectCode);
        Assert.Single(bad.Diagnostics);
        Assert.Contains("opt", bad.Diagnostics[0].Path);
        Assert.Equal(["raw.ll"], Directory.GetFiles(bad.ArtifactDirectory!).Select(Path.GetFileName));
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "toolchain", name);
    public void Dispose() => _workspace.Delete(recursive: true);
}
