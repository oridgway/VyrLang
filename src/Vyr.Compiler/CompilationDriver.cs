using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Toolchain;

namespace Vyr.Compiler;

public sealed record IrBuildResult(
    string? Ir, byte[]? ObjectCode, string? ArtifactDirectory, IReadOnlyList<DriverDiagnostic> Diagnostics)
{
    public bool Success => Diagnostics.Count == 0;
}

// The IR entry point exercises the backend boundary before the Vyr frontend exists.
public sealed class CompilationDriver(CompilationConfiguration configuration)
{
    public Task<ToolchainReport> InspectToolchainAsync(CancellationToken cancellationToken = default) =>
        ToolchainDiscovery.InspectAsync(configuration, cancellationToken);

    public async Task<IrBuildResult> BuildIrAsync(string ir, CancellationToken cancellationToken = default)
    {
        var toolchain = await InspectToolchainAsync(cancellationToken);
        if (!toolchain.Success)
            return new(null, null, null, toolchain.Diagnostics);

        string? workspace = null;
        string? retained = null;
        byte[]? objectCode = null;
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

            var input = Path.Combine(workspace, "raw.ll");
            await File.WriteAllTextAsync(input, ir, cancellationToken);
            var verified = await Run("opt", "-passes=verify", "-disable-output", input);
            if (verified && configuration.Output == OutputKind.Object)
            {
                var opt = $"-{configuration.Optimization}";
                var output = Path.Combine(workspace, "output.o");
                var flags = configuration.Target.ClangFlags;
                if (await Run("clang", [.. flags, opt, "-x", "ir", "-c", input, "-o", output]))
                {
                    objectCode = await File.ReadAllBytesAsync(output, cancellationToken);
                    if (retained is not null &&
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
            success ? objectCode : null, retained, diagnostics.AsReadOnly());
    }

    private static DriverDiagnostic ArtifactError(Exception error, string? path) =>
        new("VYR1201", DiagnosticSeverity.Error, DiagnosticCategory.Artifact, error.Message, path);
}
