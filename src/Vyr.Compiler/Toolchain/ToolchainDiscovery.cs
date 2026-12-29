using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Vyr.Compiler.Diagnostics;

namespace Vyr.Compiler.Toolchain;

public sealed record ToolStatus(string Name, string? Path, string? Version, bool Valid);
public sealed record RuntimeStatus(string? Archive, string? Version, IReadOnlyList<string> Helpers, bool Valid);
public sealed record ToolchainReport(
    IReadOnlyList<ToolStatus> Tools, RuntimeStatus Runtime, IReadOnlyList<DriverDiagnostic> Diagnostics)
{
    public bool Success => Diagnostics.Count == 0;
}

public static class ToolchainDiscovery
{
    public const string LlvmVersion = "21.1.8";
    public const string RuntimeVersion = "15.2.0";
    public const string ArmGcc = "arm-none-eabi-gcc";
    private const string Multilib = "thumb/v7e-m+dp/hard";
    private const string VerifiedArchiveSha256 = "7774915784680f6be61d950c6495a3f6c3e2b99948f8e70938dcf55279193a7a";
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
            if (name != ArmGcc && configuration.LlvmDirectory is { } directory)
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

        var runtime = configuration.RuntimeArchive is { } explicitArchive
            ? await InspectExplicitAsync(explicitArchive)
            : await DiscoverRuntimeAsync();
        return new(tools.AsReadOnly(), runtime, diagnostics.AsReadOnly());

        async Task<RuntimeStatus> InspectExplicitAsync(string archive)
        {
            try
            {
                using var file = File.OpenRead(archive);
                var digest = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
                if (digest.Equals(VerifiedArchiveSha256, StringComparison.OrdinalIgnoreCase))
                    return await CheckArchiveAsync(archive, RuntimeVersion);
                diagnostics.Add(Error("Explicit archive does not match the verified ARM libgcc 15.2.0 archive.", archive));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(Error(error.Message, archive));
            }

            return new(archive, null, [], false);
        }

        async Task<RuntimeStatus> DiscoverRuntimeAsync()
        {
            var gcc = Resolve(ArmGcc);
            if (gcc is null)
            {
                tools.Add(new(ArmGcc, null, null, false));
                return new(null, null, [], false);
            }

            var result = await Run(gcc, "-dumpfullversion");
            var version = result.Diagnostic is null ? result.StandardOutput.Trim() : null;
            tools.Add(new(ArmGcc, gcc, version, version == RuntimeVersion));
            if (version != RuntimeVersion)
            {
                if (version is not null)
                    diagnostics.Add(Error($"ARM GCC {RuntimeVersion} is required; reported '{version}'.", gcc));
                return new(null, version, [], false);
            }

            result = await Run(gcc, [.. configuration.Target.GccFlags, "-print-libgcc-file-name"]);
            if (result.Diagnostic is not null)
                return new(null, version, [], false);

            var archive = result.StandardOutput.Trim();
            if (!Path.IsPathFullyQualified(archive) || !archive.EndsWith($"/{Multilib}/libgcc.a", StringComparison.Ordinal) ||
                !File.Exists(archive))
            {
                diagnostics.Add(Error($"ARM GCC did not locate an installed '{Multilib}' libgcc.a.", archive));
                return new(archive, version, [], false);
            }

            return await CheckArchiveAsync(archive, version);
        }

        async Task<RuntimeStatus> CheckArchiveAsync(string archive, string version)
        {
            var readelf = tools.Single(tool => tool.Name == "llvm-readelf");
            var nm = tools.Single(tool => tool.Name == "llvm-nm");
            bool abiValid = false;
            if (readelf.Valid)
            {
                var result = await Run(readelf.Path!, "-h", "-A", archive);
                if (result.Diagnostic is null)
                {
                    var members = result.StandardOutput.Split("ELF Header:", StringSplitOptions.None).Skip(1).ToArray();
                    abiValid = members.Length > 0 && members.All(member =>
                        Regex.IsMatch(member, @"^\s*Class:\s+ELF32\s*$", RegexOptions.Multiline) &&
                        Regex.IsMatch(member, @"^\s*Data:.*little endian\s*$", RegexOptions.Multiline) &&
                        Regex.IsMatch(member, @"^\s*Machine:\s+ARM\s*$", RegexOptions.Multiline) &&
                        member.Contains("Description: Microcontroller", StringComparison.Ordinal) &&
                        (member.Contains("Description: ARM v7E-M", StringComparison.Ordinal) ||
                         member.Contains("Description: ARM v6-M", StringComparison.Ordinal))) &&
                        members.Any(member => member.Contains("Description: ARMv8-a FP-D16", StringComparison.Ordinal) &&
                                              member.Contains("Description: AAPCS VFP", StringComparison.Ordinal)) &&
                        !members.Any(member => member.Contains("Description: AAPCS Base", StringComparison.Ordinal));
                    if (!abiValid)
                        diagnostics.Add(Error("Archive does not report the expected ARM Thumb hard-float multilib attributes.", archive));
                }
            }

            string[] helpers = [];
            if (nm.Valid)
            {
                var result = await Run(nm.Path!, "--defined-only", "--extern-only", "--format=posix", archive);
                if (result.Diagnostic is null)
                {
                    helpers = RequiredHelpers.Where(helper =>
                        Regex.IsMatch(result.StandardOutput, $@"^{helper} [TW] ", RegexOptions.Multiline)).ToArray();
                    foreach (var missing in RequiredHelpers.Except(helpers))
                        diagnostics.Add(Error($"Archive does not export '{missing}'.", archive));
                }
            }

            return new(archive, version, Array.AsReadOnly(helpers), abiValid && helpers.Length == RequiredHelpers.Length);
        }
    }

    private static DriverDiagnostic Error(string message, string? path = null) =>
        new("VYR1101", DiagnosticSeverity.Error, DiagnosticCategory.Toolchain, message, path);
}
