// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed class DriverTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-test-");

    [Fact]
    public void ManifestResolvesPathsRelativeToItsDirectory()
    {
        var result = Load("""
            {
              "target": "teensy41",
              "sources": ["src/main.vyr", "lib other.vyr"],
              "optimization": "Oz",
              "output": "Firmware",
              "linkerScript": "platform/link.ld",
              "nativeInputs": ["platform/reset.S", "lib native.a"],
              "artifactDirectory": "build/probe",
              "llvmDirectory": "llvm/bin",
              "tools": { "clang": "somewhere/clang" },
              "runtimeArchive": "runtime/libclang_rt.builtins.a"
            }
            """);
        Assert.Null(result.Diagnostic);
        var config = Assert.IsType<CompilationConfiguration>(result.Configuration);
        Assert.Equal(OptimizationLevel.Oz, config.Optimization);
        Assert.Equal(OutputKind.Firmware, config.Output);
        Assert.Equal(At("platform/link.ld"), config.LinkerScript);
        Assert.Equal([At("platform/reset.S"), At("lib native.a")], config.NativeInputs);
        Assert.Equal([At("src/main.vyr"), At("lib other.vyr")], config.Sources);
        Assert.Equal(At("build/probe"), config.ArtifactDirectory);
        Assert.Equal(At("llvm/bin"), config.LlvmDirectory);
        Assert.Equal(At("somewhere/clang"), config.ToolPaths["clang"]);
        Assert.Equal(At("runtime/libclang_rt.builtins.a"), config.RuntimeArchive);
    }

    [Theory]
    [InlineData("""{"target":"host"}""")]
    [InlineData("""{"target":null}""")]
    [InlineData("""{"dataLayout":"host"}""")]
    [InlineData("""{"optimization":"2"}""")]
    [InlineData("""{"output":"Firmware"}""")]
    [InlineData("""{"output":"Firmware","linkerScript":" "}""")]
    [InlineData("""{"nativeInputs":["script.sh"]}""")]
    [InlineData("""{"sources":[null]}""")]
    [InlineData("""{"tools":{"clang":" "}}""")]
    [InlineData("""{"tools":{"clang":"one","clang":"two"}}""")]
    [InlineData("""{"tools":{"sh":"bin/sh"}}""")]
    [InlineData("""{"tools":{"arm-none-eabi-gcc":"bin/arm-none-eabi-gcc"}}""")]
    [InlineData("""{"target":"host","target":"teensy41"}""")]
    [InlineData("""{"target": """)]
    public void InvalidManifestProducesAConfigurationDiagnostic(string json)
    {
        var result = Load(json);
        Assert.Null(result.Configuration);
        var error = Assert.IsType<DriverDiagnostic>(result.Diagnostic);
        Assert.Equal("VYR1001", error.Code);
        Assert.Equal(DiagnosticCategory.Configuration, error.Category);
        Assert.Equal(At(ProjectConfiguration.FileName), error.Path);
    }

    [Fact]
    public async Task ToolProcessPreservesArgumentBoundariesAndReportsFailures()
    {
        var argument = "two words; $(literal)";
        var result = await ToolProcess.RunAsync("/bin/sh",
            ["-c", """printf '%s' "$1"; printf 'failure' >&2; exit 7""", "probe", argument], TestContext.Current.CancellationToken);
        Assert.Equal(7, result.ExitCode);
        Assert.Equal(argument, result.StandardOutput);
        Assert.Equal("failure", result.StandardError);
        Assert.Equal("VYR1102", result.Diagnostic?.Code);
        var missing = await ToolProcess.RunAsync(At("missing"), [], TestContext.Current.CancellationToken);
        Assert.Null(missing.ExitCode);
        Assert.Equal("VYR1102", missing.Diagnostic?.Code);
    }

    [Fact]
    public async Task DiscoveryReportsWrongVersionAndDoesNotFallBackFromConfiguredPaths()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var opt = At("opt override");
        File.WriteAllText(opt, "#!/bin/sh\nprintf '  LLVM version 21.1.80\\n'\n");
        File.SetUnixFileMode(opt, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var config = new CompilationConfiguration
        {
            LlvmDirectory = At("missing LLVM"),
            ToolPaths = new Dictionary<string, string> { ["opt"] = opt },
            RuntimeArchive = At("wrong builtins.a"),
        };
        File.WriteAllText(config.RuntimeArchive, "not an archive");
        var report = await new CompilationDriver(config).InspectToolchainAsync(TestContext.Current.CancellationToken);
        Assert.False(report.Success);
        Assert.False(report.Runtime.Valid);
        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Path == config.RuntimeArchive &&
            diagnostic.Code == "VYR1101");
        Assert.Contains(report.Tools, tool => tool is { Name: "opt", Version: "21.1.80", Valid: false } && tool.Path == opt);
        Assert.Contains(report.Tools, tool => tool.Name == "clang" && !tool.Valid && tool.Path == At("missing LLVM/clang"));
    }

    [Fact]
    public async Task MissingCompilerRtDoesNotDiscoverGcc()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var missing = At("missing builtins.a");
        var gcc = At("gcc");
        File.WriteAllText(gcc, "#!/bin/sh\nexit 99\n");
        File.SetUnixFileMode(gcc, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var config = new CompilationConfiguration
        {
            LlvmDirectory = _workspace.FullName,
            ToolPaths = new Dictionary<string, string> { ["arm-none-eabi-gcc"] = gcc },
            RuntimeArchive = missing,
        };
        var report = await ToolchainDiscovery.InspectAsync(config, TestContext.Current.CancellationToken);
        Assert.False(report.Runtime.Valid);
        Assert.DoesNotContain(report.Tools, tool => tool.Name == "arm-none-eabi-gcc");
        Assert.DoesNotContain(report.Diagnostics, diagnostic => diagnostic.Path == gcc);
        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Path == missing &&
            diagnostic.Message.Contains("setup-compiler-rt.sh", StringComparison.Ordinal));
    }

    private string At(string name) => Path.Combine(_workspace.FullName, name);
    private ConfigurationResult Load(string text)
    {
        var path = At(ProjectConfiguration.FileName);
        File.WriteAllText(path, text);
        return ProjectConfiguration.Load(path);
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
