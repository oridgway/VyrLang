// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Targets;
using Vyr.Compiler.Toolchain;

namespace Vyr.Compiler;

public enum OptimizationLevel { O0, O1, O2, O3, Os, Oz }
public sealed record FloatingPointOptions
{
    public bool FlushToZero { get; init; }
    public bool Contract { get; init; }
    public bool Reassociate { get; init; }
}

public enum OutputKind { Check, Ir, Object, Firmware }

public sealed record CompilationConfiguration
{
    public TargetProfile Target => TargetProfile.Teensy41;
    public IReadOnlyList<string> Sources { get; init; } = [];
    public IReadOnlyDictionary<string, string> SourceRoots { get; init; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));
    public OptimizationLevel Optimization { get; init; } = OptimizationLevel.O0;
    public FloatingPointOptions FloatingPoint { get; init; } = new();
    public bool Lto { get; init; }
    public OutputKind Output { get; init; } = OutputKind.Object;
    public string? LinkerScript { get; init; }
    public IReadOnlyList<string> NativeInputs { get; init; } = [];
    public string? ArtifactDirectory { get; init; }
    public string? LlvmDirectory { get; init; }
    public IReadOnlyDictionary<string, string> ToolPaths { get; init; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
    public string? RuntimeArchive { get; init; }
}

public sealed record ConfigurationResult(CompilationConfiguration? Configuration, DriverDiagnostic? Diagnostic);

public static class ProjectConfiguration
{
    public const string FileName = "vyr.config.json";

    public static ConfigurationResult Load(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            using var stream = File.OpenRead(path);
            var manifest = JsonSerializer.Deserialize<Manifest>(stream, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                AllowDuplicateProperties = false,
                RespectNullableAnnotations = true,
            }) ?? throw new FormatException("Expected a JSON object.");

            if (manifest.Target != TargetProfile.Teensy41Id)
                throw new FormatException($"Unknown target '{manifest.Target}'.");
            var directory = Path.GetDirectoryName(path)!;
            string Resolve(string? value, string property)
            {
                if (string.IsNullOrWhiteSpace(value) || value.Contains('\0'))
                    throw new FormatException($"'{property}' must contain a valid path.");
                return Path.GetFullPath(value, directory);
            }

            var tools = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in manifest.Tools)
            {
                if (!ToolchainDiscovery.LlvmTools.Contains(name))
                    throw new FormatException($"Unknown tool '{name}'.");
                tools.Add(name, Resolve(value, $"tools.{name}"));
            }

            var sourceRoots = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in manifest.SourceRoots)
                sourceRoots.Add(name, Resolve(value, $"sourceRoots.{name}"));
            // Validate configuration even when no import uses a registered root.
            _ = new ModulePathResolver(sourceRoots);

            var output = ParseOption<OutputKind>(manifest.Output, "output");
            if (output == OutputKind.Firmware && manifest.LinkerScript is null)
                throw new FormatException("'linkerScript' is required for Firmware output.");
            var nativeInputs = manifest.NativeInputs.Select(input => Resolve(input, "nativeInputs")).ToArray();
            if (nativeInputs.Any(input => !IsNativeInput(input)))
                throw new FormatException("'nativeInputs' accepts .S, .s, .o and .a files.");

            return new(new CompilationConfiguration
            {
                Sources = Array.AsReadOnly(manifest.Sources.Select(source => Resolve(source, "sources")).ToArray()),
                SourceRoots = new ReadOnlyDictionary<string, string>(sourceRoots),
                Optimization = ParseOption<OptimizationLevel>(manifest.Optimization, "optimization"),
                Output = output,
                FloatingPoint = manifest.FloatingPoint,
                Lto = manifest.Lto,
                LinkerScript = manifest.LinkerScript is null ? null : Resolve(manifest.LinkerScript, "linkerScript"),
                NativeInputs = Array.AsReadOnly(nativeInputs),
                ArtifactDirectory = manifest.ArtifactDirectory is null ? null : Resolve(manifest.ArtifactDirectory, "artifactDirectory"),
                LlvmDirectory = manifest.LlvmDirectory is null ? null : Resolve(manifest.LlvmDirectory, "llvmDirectory"),
                RuntimeArchive = manifest.RuntimeArchive is null ? null : Resolve(manifest.RuntimeArchive, "runtimeArchive"),
                ToolPaths = new ReadOnlyDictionary<string, string>(tools),
            }, null);
        }
        catch (JsonException error)
        {
            return new(null, new("VYR1001", DiagnosticSeverity.Error, DiagnosticCategory.Configuration,
                error.Message, path, (int?)error.LineNumber + 1, (int?)error.BytePositionInLine + 1));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            return new(null, new("VYR1001", DiagnosticSeverity.Error, DiagnosticCategory.Configuration, error.Message, path));
        }
    }

    internal static bool IsNativeInput(string path) => Path.GetExtension(path) is ".S" or ".s" or ".o" or ".a";

    private static T ParseOption<T>(string value, string property) where T : struct, Enum
    {
        foreach (var option in Enum.GetValues<T>())
        {
            if (value == option.ToString())
                return option;
        }

        throw new FormatException($"Invalid '{property}' value '{value}'. Expected {string.Join(", ", Enum.GetNames<T>())}.");
    }

    private sealed class Manifest
    {
        public string Target { get; init; } = TargetProfile.Teensy41Id;
        public string[] Sources { get; init; } = [];
        public Dictionary<string, string?> SourceRoots { get; init; } = new(StringComparer.Ordinal);
        public string Optimization { get; init; } = "O0";
        public FloatingPointOptions FloatingPoint { get; init; } = new();
        public bool Lto { get; init; }
        public string Output { get; init; } = "Object";
        public string? LinkerScript { get; init; }
        public string[] NativeInputs { get; init; } = [];
        public string? ArtifactDirectory { get; init; }
        public string? LlvmDirectory { get; init; }
        public string? RuntimeArchive { get; init; }
        public Dictionary<string, string?> Tools { get; init; } = new();
    }
}
