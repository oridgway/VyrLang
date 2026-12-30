// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vyr.Compiler.Diagnostics;

namespace Vyr.Compiler.Toolchain;

public sealed record ToolStatus(string Name, string? Path, string? Version, bool Valid);
public sealed record RuntimeStatus(string? Archive, string? Version, IReadOnlyList<string> Helpers, bool Valid)
{
    public string Provider => "LLVM compiler-rt builtins";
    public string? Source { get; init; }
    public string? Configuration { get; init; }
    public string? Sha256 { get; init; }
}
public sealed record ToolchainReport(
    IReadOnlyList<ToolStatus> Tools, RuntimeStatus Runtime, IReadOnlyList<DriverDiagnostic> Diagnostics)
{
    public bool Success => Diagnostics.Count == 0;
}

public static class ToolchainDiscovery
{
    public const string LlvmVersion = "21.1.8";
    private const string BuiltinsName = "libclang_rt.builtins-armv7em.a";
    private const string SetupHint = "Run scripts/setup-compiler-rt.sh or configure runtimeArchive with a compatible compiler-rt archive.";
    private static readonly string[] RequiredHelpers = ["__aeabi_ldivmod", "__aeabi_uldivmod"];

    public static IReadOnlyList<string> LlvmTools { get; } = Array.AsReadOnly<string>(
        ["opt", "clang", "llc", "ld.lld", "llvm-as", "llvm-dis", "llvm-nm", "llvm-objdump",
         "llvm-readelf", "llvm-objcopy", "llvm-ar"]);

    public static async Task<ToolchainReport> InspectAsync(
        CompilationConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<DriverDiagnostic>();
        var tools = new List<ToolStatus>();

        async Task<ToolResult> Run(string path, params string[] args)
        {
            var result = await ToolProcess.RunAsync(path, args, cancellationToken);
            if (result.Diagnostic is { } diagnostic)
                diagnostics.Add(diagnostic);
            return result;
        }

        string? Resolve(string name)
        {
            if (configuration.ToolPaths.TryGetValue(name, out var configured))
                return configured;
            if (configuration.LlvmDirectory is { } directory)
                return Path.Combine(directory, name);

            foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var candidate = Path.GetFullPath(Path.Combine(entry, name));
                if (File.Exists(candidate) &&
                    (!OperatingSystem.IsLinux() || (File.GetUnixFileMode(candidate) &
                        (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0))
                    return candidate;
            }

            diagnostics.Add(Error($"Could not find '{name}' on PATH."));
            return null;
        }

        foreach (var name in LlvmTools)
        {
            var path = Resolve(name);
            string? version = null;
            if (path is not null)
            {
                var result = await Run(path, "--version");
                if (result.Diagnostic is null)
                {
                    var match = Regex.Match(result.StandardOutput,
                        @"^[ \t]*(?:LLVM version|(?:.* )?clang version|LLD)\s+(\S+)", RegexOptions.Multiline);
                    version = match.Success ? match.Groups[1].Value : null;
                    if (version != LlvmVersion)
                        diagnostics.Add(Error($"'{name}' requires LLVM {LlvmVersion}; reported {version ?? "an unrecognised version"}.", path));
                    else if (name is "llc" or "clang")
                    {
                        var targets = name == "llc" ? result : await Run(path, "--print-targets");
                        if (targets.Diagnostic is not null ||
                            !Regex.IsMatch(targets.StandardOutput, @"^\s+thumb\s+-", RegexOptions.Multiline))
                        {
                            if (targets.Diagnostic is null)
                                diagnostics.Add(Error($"'{name}' does not report Thumb backend support.", path));
                            tools.Add(new(name, path, version, false));
                            continue;
                        }
                    }
                }
            }

            tools.Add(new(name, path, version, version == LlvmVersion));
        }

        var archive = configuration.RuntimeArchive ?? await DiscoverRuntimeAsync();
        var runtime = archive is null ? new RuntimeStatus(null, null, [], false) : await CheckArchiveAsync(archive);
        return new(tools.AsReadOnly(), runtime, diagnostics.AsReadOnly());

        async Task<string?> DiscoverRuntimeAsync()
        {
            var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!Path.IsPathFullyQualified(dataHome ?? ""))
                dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");

            var local = Path.Combine(dataHome!, "vyr", "toolchains", $"llvm-{LlvmVersion}", configuration.Target.Id, BuiltinsName);
            if (File.Exists(local))
                return local;

            var clang = tools.Single(tool => tool.Name == "clang");
            string? reported = null;
            if (clang.Valid)
            {
                var result = await Run(clang.Path!, [.. configuration.Target.ClangFlags, "--rtlib=compiler-rt", "-print-libgcc-file-name"]);
                if (result.Diagnostic is null)
                {
                    reported = result.StandardOutput.Trim();
                    if (Path.IsPathFullyQualified(reported) && File.Exists(reported))
                        return Path.GetFullPath(reported);
                }
            }

            diagnostics.Add(Error($"Could not locate compiler-rt builtins. Checked '{local}' and Clang's candidate " +
                $"'{reported ?? "(unavailable)"}'. {SetupHint}"));
            return null;
        }

        async Task<RuntimeStatus> CheckArchiveAsync(string archive)
        {
            string digest;
            try
            {
                using var file = File.OpenRead(archive);
                var magic = new byte[8];
                if (await file.ReadAtLeastAsync(magic, magic.Length, false, cancellationToken) != magic.Length ||
                    !magic.AsSpan().SequenceEqual("!<arch>\n"u8))
                {
                    diagnostics.Add(Error($"Expected a regular static archive. {SetupHint}", archive));
                    return new(archive, null, [], false);
                }

                file.Position = 0;
                digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(Error($"Cannot read compiler-rt archive. {error.Message} {SetupHint}", archive));
                return new(archive, null, [], false);
            }

            var ar = tools.Single(tool => tool.Name == "llvm-ar");
            var readelf = tools.Single(tool => tool.Name == "llvm-readelf");
            var nm = tools.Single(tool => tool.Name == "llvm-nm");
            bool abiValid = false;
            if (ar.Valid && readelf.Valid)
            {
                var listing = await Run(ar.Path!, "t", archive);
                var result = await Run(readelf.Path!, "-h", "-A", archive);
                if (listing.Diagnostic is null && result.Diagnostic is null)
                {
                    var memberCount = listing.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
                    var members = result.StandardOutput.Split("ELF Header:", StringSplitOptions.None).Skip(1).ToArray();
                    abiValid = members.Length > 0 && members.Length == memberCount &&
                        members.All(member =>
                            Regex.IsMatch(member, @"^\s*Class:\s+ELF32\s*$", RegexOptions.Multiline) &&
                            Regex.IsMatch(member, @"^\s*Data:.*little endian\s*$", RegexOptions.Multiline) &&
                            Regex.IsMatch(member, @"^\s*Type:\s+REL\b", RegexOptions.Multiline) &&
                            Regex.IsMatch(member, @"^\s*Machine:\s+ARM\s*$", RegexOptions.Multiline) &&
                            member.Contains("Description: Microcontroller", StringComparison.Ordinal) &&
                            member.Contains("Description: ARM v7E-M", StringComparison.Ordinal) &&
                            member.Contains("Description: Thumb-2", StringComparison.Ordinal) &&
                            (!member.Contains("TagName: FP_arch", StringComparison.Ordinal) ||
                             member.Contains("Description: ARMv8-a FP-D16", StringComparison.Ordinal)) &&
                            // Handwritten assembly can omit the compiler's AAPCS conformance and VFP tags.
                            ((!member.Contains("TagName: conformance", StringComparison.Ordinal) &&
                              !member.Contains("TagName: ABI_VFP_args", StringComparison.Ordinal)) ||
                             member.Contains("Description: AAPCS VFP", StringComparison.Ordinal))) &&
                        members.Any(member => member.Contains("Description: ARMv8-a FP-D16", StringComparison.Ordinal) &&
                                              member.Contains("Description: AAPCS VFP", StringComparison.Ordinal));
                }

                if (!abiValid)
                    diagnostics.Add(Error($"Expected ELF32 little-endian Armv7E-M Thumb-2 objects with FPv5-D16 hard-float ABI. {SetupHint}", archive));
            }

            string[] helpers = [];
            bool providerValid = false;
            if (nm.Valid)
            {
                var result = await Run(nm.Path!, "--defined-only", "--extern-only", "--format=posix", archive);
                if (result.Diagnostic is null)
                {
                    helpers = RequiredHelpers.Where(helper =>
                        Regex.IsMatch(result.StandardOutput, $@"^{helper} [TW] ", RegexOptions.Multiline)).ToArray();
                    providerValid = Regex.IsMatch(result.StandardOutput,
                        @"^__compilerrt_abort_impl [TW] ", RegexOptions.Multiline);
                    if (!providerValid)
                        diagnostics.Add(Error($"Archive is missing the compiler-rt builtins marker '__compilerrt_abort_impl'. {SetupHint}", archive));
                    foreach (var missing in RequiredHelpers.Except(helpers))
                        diagnostics.Add(Error($"Archive does not export '{missing}'. {SetupHint}", archive));
                }
            }

            var status = new RuntimeStatus(archive, null, Array.AsReadOnly(helpers),
                abiValid && providerValid && helpers.Length == RequiredHelpers.Length) { Sha256 = digest };
            try
            {
                using var file = File.OpenRead(archive + ".json");
                using var metadata = await JsonDocument.ParseAsync(file, cancellationToken: cancellationToken);
                var root = metadata.RootElement;
                string? Read(string name) =>
                    root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (string.Equals(Read("sha256"), digest, StringComparison.OrdinalIgnoreCase))
                    return status with { Version = Read("version"), Source = Read("source"), Configuration = Read("configuration") };
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                // The sidecar is optional. Report provenance only when its digest matches the archive.
            }
            return status;
        }
    }

    private static DriverDiagnostic Error(string message, string? path = null) =>
        new("VYR1101", DiagnosticSeverity.Error, DiagnosticCategory.Toolchain, message, path);
}
