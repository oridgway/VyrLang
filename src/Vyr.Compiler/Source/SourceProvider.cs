// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Modules;

namespace Vyr.Compiler.Source;

/// <summary>
/// Loads Vyr source text by canonical path, allowing callers to supply
/// in-memory editor snapshots with fallback to disk-backed sources.
/// </summary>
public interface ISourceProvider
{
    SourceLoadResult LoadSource(string canonicalPath);
}

/// <summary>Default disk-backed <see cref="ISourceProvider"/>.</summary>
public sealed class FileSystemSourceProvider : ISourceProvider
{
    public static FileSystemSourceProvider Instance { get; } = new();

    private FileSystemSourceProvider() { }

    public SourceLoadResult LoadSource(string canonicalPath) => SourceText.ReadFile(canonicalPath);
}

/// <summary>
/// Immutable point-in-time overlay of in-memory <see cref="SourceText"/>
/// snapshots that takes precedence over a fallback <see cref="ISourceProvider"/>.
/// </summary>
public sealed class OverlaySourceProvider : ISourceProvider
{
    private readonly ImmutableDictionary<string, SourceText> _snapshots;
    private readonly ISourceProvider _fallback;

    public OverlaySourceProvider(
        IEnumerable<KeyValuePair<string, SourceText>> snapshots,
        ISourceProvider? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        _snapshots = snapshots.ToImmutableDictionary(StringComparer.Ordinal);
        _fallback = fallback ?? FileSystemSourceProvider.Instance;
    }

    public IReadOnlyDictionary<string, SourceText> Snapshots => _snapshots;

    public bool Contains(string canonicalPath) => _snapshots.ContainsKey(canonicalPath);

    public SourceLoadResult LoadSource(string canonicalPath) =>
        _snapshots.TryGetValue(canonicalPath, out var snapshot)
            ? new(snapshot, null)
            : _fallback.LoadSource(canonicalPath);

    /// <summary>
    /// Computes the canonical key for a source path, matching
    /// <see cref="ModulePathResolver.ResolveSource"/> for existing files and
    /// falling back to <see cref="Path.GetFullPath(string)"/> for unsaved paths.
    /// </summary>
    public static string NormalizeKey(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (File.Exists(path))
            return ModulePathResolver.ResolveSource(path);
        return Path.GetFullPath(path);
    }
}
