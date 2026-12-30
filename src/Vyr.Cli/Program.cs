// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;

namespace Vyr.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args is ["--help"] or ["-h"] or ["doctor", "--help"] or ["build-ir", "--help"] or ["build", "--help"] or ["emit-ir", "--help"])
        {
            Console.WriteLine("vyrc — Vyr compiler");
            Console.WriteLine("Usage: vyrc [--help | --version | doctor [--config PATH] [--llvm-dir PATH] [--runtime-archive PATH]]");
            Console.WriteLine("       vyrc build-ir INPUT [--config PATH]");
            Console.WriteLine("       vyrc build [INPUT] [--config PATH]");
            Console.WriteLine("       vyrc emit-ir [INPUT] [--config PATH]");
            return 0;
        }

        if (args is ["--version"])
        {
            Console.WriteLine($"{CompilerInfo.Name} {CompilerInfo.Version}");
            return 0;
        }

        if (args[0] == "doctor")
            return await DoctorAsync(args[1..]);

        if (args is ["build-ir", var input])
            return await BuildIrAsync(input, File.Exists(ProjectConfiguration.FileName) ? ProjectConfiguration.FileName : null);
        if (args is ["build-ir", var configuredInput, "--config", var manifest])
            return await BuildIrAsync(configuredInput, manifest);

        if (args[0] is "build" or "emit-ir")
        {
            bool emit = args[0] == "emit-ir";
            var fallbackManifest = File.Exists(ProjectConfiguration.FileName) ? ProjectConfiguration.FileName : null;
            return args[1..] switch
            {
                [] => await BuildSourceAsync(null, fallbackManifest, emit),
                ["--config", var sourceManifest] => await BuildSourceAsync(null, sourceManifest, emit),
                [var sourceInput] => await BuildSourceAsync(sourceInput, fallbackManifest, emit),
                [var sourceInput, "--config", var sourceManifest] => await BuildSourceAsync(sourceInput, sourceManifest, emit),
                _ => InvalidCommand(),
            };
        }

        return InvalidCommand();
    }

    private static int InvalidCommand()
    {
        Console.Error.WriteLine("Unknown command or invalid arguments. Use --help.");
        return 2;
    }

    private static async Task<int> BuildSourceAsync(string? input, string? manifest, bool emit)
    {
        var configuration = new CompilationConfiguration();
        if (manifest is not null)
        {
            var loaded = ProjectConfiguration.Load(manifest);
            if (loaded.Diagnostic is { } error)
            {
                PrintDiagnostic(error);
                return 2;
            }
            configuration = loaded.Configuration!;
        }
        if (input is null && configuration.Sources.Count == 0)
        {
            Console.Error.WriteLine("Select a .vyr input or list sources in the project manifest.");
            return 2;
        }

        configuration = configuration with
        {
            Sources = input is null ? configuration.Sources : [input],
            Output = emit ? OutputKind.Ir : configuration.Output,
            ArtifactDirectory = emit ? null : configuration.ArtifactDirectory ?? "build/driver",
        };
        var result = await new CompilationDriver(configuration).BuildProjectAsync();
        foreach (var error in result.Semantics.Diagnostics)
            PrintDiagnostic(error);
        if (result.Native is { } native)
        {
            foreach (var error in native.Diagnostics)
                PrintDiagnostic(error);
            if (native.ArtifactDirectory is { } directory)
                Console.WriteLine(directory);
            if (emit && native.Ir is { } ir)
                Console.Write(ir);
        }
        return result.Success ? 0 : 1;
    }

    private static void PrintDiagnostic(SourceDiagnostic diagnostic)
    {
        var path = diagnostic.Identity.Path;
        if (diagnostic.Location is { } location)
            path = $"{path}:{location.Start.Line + 1}:{location.Start.Column + 1}";
        else if (diagnostic.ByteOffset is { } offset)
            path = $"{path} (byte {offset})";
        Console.Error.WriteLine($"{path} {diagnostic.Code} {diagnostic.Category} {diagnostic.Severity}: {diagnostic.Message}");
    }

    private static async Task<int> BuildIrAsync(string input, string? manifest)
    {
        var configuration = new CompilationConfiguration();
        if (manifest is not null)
        {
            var result = ProjectConfiguration.Load(manifest);
            if (result.Diagnostic is { } diagnostic)
            {
                PrintDiagnostic(diagnostic);
                return 2;
            }
            configuration = result.Configuration!;
        }

        configuration = configuration with { ArtifactDirectory = configuration.ArtifactDirectory ?? "build/driver" };
        string ir;
        try
        {
            ir = await File.ReadAllTextAsync(input);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            PrintDiagnostic(new DriverDiagnostic("VYR1001", DiagnosticSeverity.Error, DiagnosticCategory.Configuration, error.Message, input));
            return 2;
        }

        var build = await new CompilationDriver(configuration).BuildIrAsync(ir);
        if (build.ArtifactDirectory is { } directory)
            Console.WriteLine(directory);
        foreach (var diagnostic in build.Diagnostics)
            PrintDiagnostic(diagnostic);
        return build.Success ? 0 : 1;
    }

    private static async Task<int> DoctorAsync(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 0; index < args.Length; index += 2)
        {
            var option = args[index];
            if (option is not ("--config" or "--llvm-dir" or "--runtime-archive") ||
                index + 1 == args.Length || string.IsNullOrWhiteSpace(args[index + 1]) ||
                args[index + 1].StartsWith("--", StringComparison.Ordinal) ||
                !options.TryAdd(option, args[index + 1]))
            {
                Console.Error.WriteLine($"Invalid doctor option '{option}'. Use doctor --help.");
                return 2;
            }
        }

        var path = options.GetValueOrDefault("--config");
        if (path is null && File.Exists(ProjectConfiguration.FileName))
            path = ProjectConfiguration.FileName;

        var configuration = new CompilationConfiguration();
        if (path is not null)
        {
            var result = ProjectConfiguration.Load(path);
            if (result.Diagnostic is { } diagnostic)
            {
                PrintDiagnostic(diagnostic);
                return 2;
            }

            configuration = result.Configuration!;
        }

        try
        {
            if (options.TryGetValue("--llvm-dir", out var llvm))
                configuration = configuration with { LlvmDirectory = Path.GetFullPath(llvm) };
            if (options.TryGetValue("--runtime-archive", out var archive))
                configuration = configuration with { RuntimeArchive = Path.GetFullPath(archive) };
        }
        catch (ArgumentException error)
        {
            PrintDiagnostic(new DriverDiagnostic("VYR1001", DiagnosticSeverity.Error, DiagnosticCategory.Configuration, error.Message));
            return 2;
        }

        var target = configuration.Target;
        Console.WriteLine($"Target: {target.Id} ({target.Board})");
        Console.WriteLine($"LLVM: {target.Triple}, {target.Cpu}, {target.Fpu}");
        Console.WriteLine($"Data layout: {target.DataLayout}");
        Console.WriteLine($"ABI: {target.NativeAbi}, {target.FloatAbi}-float, {target.ObjectFormat}, little-endian, freestanding");
        Console.WriteLine($"Pointer size: {target.PointerSize} bytes. Public stack alignment: {target.PublicStackAlignment} bytes.");
        Console.WriteLine($"Volatile widths: {string.Join(", ", target.VolatileWidths)} bits");
        Console.WriteLine($"Atomic operand types: {string.Join(", ", target.AtomicOperandWidths.Keys)}. Hardware RAM qualification pending.");

        var report = await new CompilationDriver(configuration).InspectToolchainAsync();
        Console.WriteLine($"Required LLVM version: {ToolchainDiscovery.LlvmVersion}");
        foreach (var tool in report.Tools)
            Console.WriteLine($"{tool.Name}: {tool.Version ?? "unknown version"} ({tool.Path ?? "missing"}) [{(tool.Valid ? "OK" : "unavailable or incompatible")}]");

        var runtime = report.Runtime;
        Console.WriteLine($"Runtime: {runtime.Provider} {runtime.Version ?? "(version unrecorded)"} ({runtime.Archive ?? "missing"}) [{(runtime.Valid ? "OK" : "unavailable or incompatible")}]");
        if (runtime.Source is { } source)
            Console.WriteLine($"Runtime source: {source}");
        if (runtime.Configuration is { } buildConfiguration)
            Console.WriteLine($"Runtime build: {buildConfiguration}");
        if (runtime.Sha256 is { } sha256)
            Console.WriteLine($"Runtime SHA-256: {sha256}");
        Console.WriteLine($"Runtime helper exports: {(runtime.Helpers.Count == 0 ? "none verified" : string.Join(", ", runtime.Helpers))}");
        foreach (var diagnostic in report.Diagnostics)
            PrintDiagnostic(diagnostic);
        return report.Success ? 0 : 1;
    }

    private static void PrintDiagnostic(DriverDiagnostic diagnostic)
    {
        var location = diagnostic.Line is { } line ? $"{diagnostic.Path}:{line}:{diagnostic.Column}" : diagnostic.Path;
        Console.Error.WriteLine($"{diagnostic.Code} {diagnostic.Category} {diagnostic.Severity}: {diagnostic.Message}");
        if (location is not null)
            Console.Error.WriteLine($"  {location}");
        if (diagnostic.Detail is { Length: > 0 } detail)
            Console.Error.WriteLine(detail);
    }
}
