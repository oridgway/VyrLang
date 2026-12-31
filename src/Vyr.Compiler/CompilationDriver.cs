// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Toolchain;

namespace Vyr.Compiler;

public sealed record IrBuildResult(
    string? Ir, byte[]? ObjectCode, string? ArtifactDirectory, IReadOnlyList<DriverDiagnostic> Diagnostics)
{
    public FirmwareImage? Firmware { get; init; }
    public bool Success => Diagnostics.Count == 0;
}

public sealed record FirmwareImage(byte[] Elf, string Hex);

public sealed record SourceBuildResult(SemanticResult Semantics, LoweredProgram? Lowered, IrBuildResult? Native)
{
    public bool Success => Semantics.Success && (Native?.Success ?? true);
}
public sealed class CompilationDriver(CompilationConfiguration configuration)
{
    public Task<ToolchainReport> InspectToolchainAsync(CancellationToken cancellationToken = default) =>
        ToolchainDiscovery.InspectAsync(configuration, cancellationToken);

    public Task<SourceBuildResult> BuildSourceAsync(SourceText source, CancellationToken cancellationToken = default) =>
        BuildModulesAsync(ModuleGraph.Discover(source, configuration.SourceRoots, cancellationToken), cancellationToken);

    public Task<SourceBuildResult> BuildProjectAsync(CancellationToken cancellationToken = default) =>
        BuildModulesAsync(ModuleGraph.Discover(configuration.Sources, configuration.SourceRoots, cancellationToken), cancellationToken);

    /// <summary>
    /// Performs frontend and semantic analysis only without invoking lowering,
    /// LLVM emission, or any external toolchain, while preserving target,
    /// floating-point and firmware-specific executable checks from the configuration.
    /// </summary>
    public Task<SourceBuildResult> AnalyzeProjectAsync(
        ISourceProvider? sourceProvider = null, CancellationToken cancellationToken = default)
    {
        var graph = ModuleGraph.Discover(configuration.Sources, configuration.SourceRoots,
            sourceProvider ?? FileSystemSourceProvider.Instance, cancellationToken);
        return Task.FromResult(AnalyzeGraph(graph, cancellationToken));
    }

    /// <summary>
    /// Performs frontend and semantic analysis for a single source snapshot
    /// with optional overlay snapshots for imported modules, without invoking
    /// lowering or any external toolchain.
    /// </summary>
    public Task<SourceBuildResult> AnalyzeSourceAsync(
        SourceText source, ISourceProvider? sourceProvider = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var graph = ModuleGraph.Discover(source, configuration.SourceRoots,
            sourceProvider ?? FileSystemSourceProvider.Instance, cancellationToken);
        return Task.FromResult(AnalyzeGraph(graph, cancellationToken));
    }

    private SourceBuildResult AnalyzeGraph(ModuleGraph graph, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var semantics = SemanticAnalysis.Bind(graph, configuration.Target,
            executable: configuration.Output == OutputKind.Firmware, floatingPoint: configuration.FloatingPoint,
            cancellationToken: cancellationToken);
        return new(semantics, null, null);
    }

    private async Task<SourceBuildResult> BuildModulesAsync(ModuleGraph graph, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var semantics = SemanticAnalysis.Bind(graph, configuration.Target,
            executable: configuration.Output == OutputKind.Firmware, floatingPoint: configuration.FloatingPoint,
            cancellationToken: cancellationToken);
        if (!semantics.Success || configuration.Output == OutputKind.Check)
            return new(semantics, null, null);

        var lowered = SemanticLowering.Lower(semantics);
        var ir = LlvmEmission.Emit(lowered, configuration.Lto && configuration.Output == OutputKind.Firmware);
        var requiredInlining = lowered.Methods.Where(method => method.Symbol.Inline)
            .Select(method => method.Symbol.LinkName).ToArray();
        var native = await BuildIrCoreAsync(ir, generated: true, requiredInlining, cancellationToken);
        return new(semantics, lowered, native);
    }

    public Task<IrBuildResult> BuildIrAsync(string ir, CancellationToken cancellationToken = default) =>
        BuildIrCoreAsync(ir, generated: false, [], cancellationToken);

    private async Task<IrBuildResult> BuildIrCoreAsync(string ir, bool generated, IReadOnlyList<string> requiredInlining, CancellationToken cancellationToken)
    {
        if (configuration.Output == OutputKind.Firmware &&
            (string.IsNullOrWhiteSpace(configuration.LinkerScript) ||
             configuration.NativeInputs.Any(input => !ProjectConfiguration.IsNativeInput(input))))
        {
            return new(null, null, null, [new("VYR1001", DiagnosticSeverity.Error, DiagnosticCategory.Configuration,
                "Firmware requires a linker script and accepts .S, .s, .o and .a native inputs.")]);
        }

        var toolchain = await InspectToolchainAsync(cancellationToken);
        if (!toolchain.Success)
            return new(null, null, null, toolchain.Diagnostics);

        string? workspace = null;
        string? retained = null;
        byte[]? objectCode = null;
        FirmwareImage? firmware = null;
        var diagnostics = new List<DriverDiagnostic>();
        try
        {
            if (configuration.ArtifactDirectory is { } root)
            {
                workspace = Directory.CreateDirectory(Path.Combine(root, $"vyr-{Guid.NewGuid():N}")).FullName;
                retained = workspace;
            }
            else
            {
                workspace = Directory.CreateTempSubdirectory("vyr-").FullName;
            }

            async Task<bool> Run(string name, params string[] args)
            {
                var tool = toolchain.Tools.Single(tool => tool.Name == name);
                var result = await ToolProcess.RunAsync(tool.Path!, args, cancellationToken);
                if (result.Diagnostic is { } diagnostic)
                    diagnostics.Add(diagnostic);
                return result.Diagnostic is null;
            }

            async Task<FirmwareImage?> LinkFirmwareAsync(string obj)
            {
                var inputs = new List<string> { obj };
                foreach (var nativeInput in configuration.NativeInputs)
                {
                    var path = Path.GetFullPath(nativeInput);
                    var extension = Path.GetExtension(path);
                    if (extension is ".S" or ".s")
                    {
                        var assembled = Path.Combine(workspace, $"native-{inputs.Count}.o");
                        if (!await Run("clang", [.. configuration.Target.ClangFlags,
                            "-x", extension == ".S" ? "assembler-with-cpp" : "assembler",
                            "-c", path, "-o", assembled]))
                            return null;
                        inputs.Add(assembled);
                    }
                    else
                    {
                        inputs.Add(path);
                    }
                }

                var elf = Path.Combine(workspace, "firmware.elf");
                var hex = Path.Combine(workspace, "firmware.hex");
                string[] map = retained is null ? [] : ["-Map", Path.Combine(workspace, "firmware.map")];
                string[] lto = configuration.Lto ? [configuration.Optimization == OptimizationLevel.O0 ? "--lto-O0" : "--lto-O2"] : [];
                if (!await Run("ld.lld", ["-static", "--no-undefined", "--fatal-warnings", .. lto, "-T",
                    Path.GetFullPath(configuration.LinkerScript!), .. map, "-o", elf,
                    .. inputs, toolchain.Runtime.Archive!]))
                    return null;

                if (!await Run("llvm-objcopy", "-O", "ihex", elf, hex))
                    return null;

                return new(await File.ReadAllBytesAsync(elf, cancellationToken),
                    await File.ReadAllTextAsync(hex, cancellationToken));
            }

            var input = Path.Combine(workspace, "raw.ll");
            await File.WriteAllTextAsync(input, ir, cancellationToken);
            var verified = await Run("opt", "-passes=verify", "-disable-output", input);
            if (!verified && generated && diagnostics.Count != 0)
            {
                var verifier = diagnostics[^1];
                diagnostics[^1] = verifier with
                {
                    Code = "VYR2401",
                    Category = DiagnosticCategory.Internal,
                    Message = $"Generated IR verification failed. {verifier.Message}",
                };
            }
            if (verified && requiredInlining.Count > 0)
            {
                var inlined = Path.Combine(workspace, "inlined.ll");
                verified = await Run("opt", "-passes=always-inline,verify", "-S", input, "-o", inlined);
                if (verified)
                {
                    input = inlined;
                    ir = await File.ReadAllTextAsync(inlined, cancellationToken);
                    foreach (var symbol in requiredInlining)
                    {
                        if (!Regex.IsMatch(ir, $@"\b(?:call|invoke|callbr)\b[^\r\n]*@{Regex.Escape(symbol)}\s*\("))
                            continue;
                        diagnostics.Add(new("VYR2402", DiagnosticSeverity.Error, DiagnosticCategory.Toolchain,
                            $"Required inlining left a direct call to '{symbol}'.", inlined));
                        verified = false;
                    }
                }
            }
            if (verified && configuration.Output is OutputKind.Object or OutputKind.Firmware)
            {
                var opt = $"-{configuration.Optimization}";
                var output = Path.Combine(workspace, "output.o");
                var flags = configuration.Target.ClangFlags;
                string[] lto = configuration.Lto && configuration.Output == OutputKind.Firmware ? ["-flto"] : [];
                if (await Run("clang", [.. flags, .. lto, opt, "-x", "ir", "-c", input, "-o", output]))
                {
                    if (configuration.Output == OutputKind.Object)
                        objectCode = await File.ReadAllBytesAsync(output, cancellationToken);
                    else
                        firmware = await LinkFirmwareAsync(output);
                    if (diagnostics.Count == 0 && retained is not null &&
                        await Run("clang", [.. flags, opt, "-x", "ir", "-S", "-emit-llvm", input,
                            "-o", Path.Combine(workspace, "optimized.ll")]))
                    {
                        await Run("clang", [.. flags, opt, "-x", "ir", "-S", input,
                            "-o", Path.Combine(workspace, "target.s")]);
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            diagnostics.Add(ArtifactError(error, workspace ?? configuration.ArtifactDirectory));
        }
        finally
        {
            if (workspace is not null && retained is null)
            {
                try
                {
                    Directory.Delete(workspace, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    diagnostics.Add(ArtifactError(error, workspace));
                }
            }
        }

        var success = diagnostics.Count == 0;
        return new(success && configuration.Output == OutputKind.Ir ? ir : null,
            success ? objectCode : null, retained, diagnostics.AsReadOnly())
        {
            Firmware = success ? firmware : null,
        };
    }

    private static DriverDiagnostic ArtifactError(Exception error, string? path) =>
        new("VYR1201", DiagnosticSeverity.Error, DiagnosticCategory.Artifact, error.Message, path);
}
