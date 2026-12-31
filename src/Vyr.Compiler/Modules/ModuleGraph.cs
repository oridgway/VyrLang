// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Modules;

public sealed record ModuleImport(ImportSyntax Syntax, string TargetPath);

public sealed record SourceModule(string CanonicalPath, SyntaxTree Syntax, ImmutableArray<ModuleImport> Imports);

public sealed record ModuleGraph(ImmutableArray<SourceModule> Modules, ImmutableArray<SourceDiagnostic> Diagnostics)
{
    public static ModuleGraph Discover(
        IEnumerable<string> sources, IEnumerable<KeyValuePair<string, string>> roots,
        CancellationToken cancellationToken = default) =>
        DiscoverCore(sources, roots, null, FileSystemSourceProvider.Instance, cancellationToken);

    public static ModuleGraph Discover(
        IEnumerable<string> sources, IEnumerable<KeyValuePair<string, string>> roots,
        ISourceProvider sourceProvider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);
        return DiscoverCore(sources, roots, null, sourceProvider, cancellationToken);
    }

    internal static ModuleGraph Discover(
        SourceText source, IEnumerable<KeyValuePair<string, string>> roots, CancellationToken cancellationToken) =>
        DiscoverCore([], roots, source, FileSystemSourceProvider.Instance, cancellationToken);

    internal static ModuleGraph Discover(
        SourceText source, IEnumerable<KeyValuePair<string, string>> roots,
        ISourceProvider sourceProvider, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);
        return DiscoverCore([], roots, source, sourceProvider, cancellationToken);
    }

    private static ModuleGraph DiscoverCore(
        IEnumerable<string> sources, IEnumerable<KeyValuePair<string, string>> roots,
        SourceText? snapshot, ISourceProvider sourceProvider, CancellationToken cancellationToken)
    {
        var diagnostics = ImmutableArray.CreateBuilder<SourceDiagnostic>();
        var modules = ImmutableArray.CreateBuilder<SourceModule>();
        var pending = new Queue<(string Path, SourceText? Snapshot, SourceLocation? Import)>();
        var scheduled = new HashSet<string>(StringComparer.Ordinal);
        ModulePathResolver resolver;
        try
        {
            resolver = new(roots);
        }
        catch (Exception error) when (IsResolutionError(error))
        {
            Report(error.Message, new SourceIdentity());
            return new([], diagnostics.ToImmutable());
        }

        if (snapshot is not null)
        {
            try
            {
                string key = snapshot.Path is { } path && File.Exists(path)
                    ? ModulePathResolver.ResolveSource(path) : snapshot.Path ?? "";
                Schedule(key, snapshot);
            }
            catch (Exception error) when (IsResolutionError(error))
            {
                Report(error.Message, snapshot.Identity);
            }
        }
        foreach (var selected in sources.Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                string key = File.Exists(selected)
                    ? ModulePathResolver.ResolveSource(selected)
                    : sourceProvider is OverlaySourceProvider overlay &&
                      overlay.Contains(Path.GetFullPath(selected)) &&
                      Path.GetExtension(selected).Equals(".vyr", StringComparison.Ordinal)
                        ? Path.GetFullPath(selected)
                        : ModulePathResolver.ResolveSource(selected);
                Schedule(key);
            }
            catch (Exception error) when (IsResolutionError(error))
            {
                Report(error.Message, new SourceIdentity(selected));
            }
        }
        if (pending.Count == 0 && diagnostics.Count == 0)
            Report("Select at least one .vyr source file.", new SourceIdentity());

        while (pending.TryDequeue(out var item))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = item.Snapshot;
            if (source is null)
            {
                var loaded = sourceProvider.LoadSource(item.Path);
                if (loaded.Diagnostic is { } diagnostic)
                {
                    diagnostics.Add(diagnostic);
                    if (item.Import is { } location)
                        Report($"Could not read imported module '{item.Path}'.", location.Source.Identity, location);
                    continue;
                }
                source = loaded.Source!;
            }

            var syntax = SyntaxTree.Parse(source);
            var imports = ImmutableArray.CreateBuilder<ModuleImport>();
            foreach (var import in syntax.Root.Imports)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (import.Path.DecodedText is not { } decoded)
                    continue;
                var location = new SourceLocation(source, import.Path.Span);
                try
                {
                    string target = resolver.ResolveImport(decoded);
                    if (string.Equals(item.Path, target, StringComparison.Ordinal))
                    {
                        Report("A module cannot directly import itself.", source.Identity, location);
                        continue;
                    }
                    imports.Add(new(import, target));
                    Schedule(target, import: location);
                }
                catch (Exception error) when (IsResolutionError(error))
                {
                    Report(error.Message, source.Identity, location);
                }
            }

            modules.Add(new(item.Path, syntax, imports.ToImmutable()));
        }

        return new([.. modules.OrderBy(module => module.CanonicalPath, StringComparer.Ordinal)], diagnostics.ToImmutable());

        void Schedule(string path, SourceText? text = null, SourceLocation? import = null)
        {
            if (scheduled.Add(path))
                pending.Enqueue((path, text, import));
        }

        void Report(string message, SourceIdentity identity, SourceLocation? location = null) =>
            diagnostics.Add(new("VYR2501", DiagnosticSeverity.Error, DiagnosticCategory.Semantic, message, identity, location));
    }

    private static bool IsResolutionError(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException;
}
