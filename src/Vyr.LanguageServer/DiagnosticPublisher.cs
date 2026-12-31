// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;

namespace Vyr.LanguageServer;

/// <summary>
/// Tracks published diagnostics per <c>(projectId, canonicalPath)</c> so independent
/// projects never clobber one another's diagnostics, and obsolete diagnostics are
/// cleared promptly when errors are fixed or projects/files are removed.
/// </summary>
public sealed class DiagnosticPublisher(Func<string, IReadOnlyList<LspDiagnostic>, Task> publishAsync)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Dictionary<string, List<LspDiagnostic>>> _byProject = new(StringComparer.Ordinal);

    public async Task ReplaceProjectDiagnosticsAsync(
        string projectId,
        IEnumerable<SourceDiagnostic> diagnostics,
        IEnumerable<string> participatingPaths)
    {
        var grouped = new Dictionary<string, List<LspDiagnostic>>(StringComparer.Ordinal);
        foreach (string path in participatingPaths)
            grouped.TryAdd(OverlaySourceProvider.NormalizeKey(path), []);

        foreach (var diagnostic in diagnostics)
        {
            string? rawPath = diagnostic.Location?.Source.Path ?? diagnostic.Identity.Path;
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;
            string key = OverlaySourceProvider.NormalizeKey(rawPath);
            if (!grouped.TryGetValue(key, out var list))
                grouped[key] = list = [];
            list.Add(DocumentPositionConverter.ToLspDiagnostic(diagnostic));
        }

        List<(string Uri, IReadOnlyList<LspDiagnostic> Diagnostics)> toPublish;
        lock (_gate)
        {
            var affected = new HashSet<string>(grouped.Keys, StringComparer.Ordinal);
            if (_byProject.TryGetValue(projectId, out var previous))
                affected.UnionWith(previous.Keys);

            _byProject[projectId] = grouped;
            toPublish = affected.Select(path => (DocumentPositionConverter.PathToUri(path), MergeForPath(path))).ToList();
        }

        foreach (var (uri, list) in toPublish)
            await publishAsync(uri, list).ConfigureAwait(false);
    }

    public async Task ReplaceConfigurationDiagnosticAsync(string configPath, DriverDiagnostic? diagnostic)
    {
        string key = Path.GetFullPath(configPath);
        string projectKey = $"config:{key}";
        List<(string Uri, IReadOnlyList<LspDiagnostic> Diagnostics)> toPublish;
        lock (_gate)
        {
            var grouped = new Dictionary<string, List<LspDiagnostic>>(StringComparer.Ordinal);
            if (diagnostic is not null)
                grouped[key] = [DocumentPositionConverter.ToLspDiagnostic(diagnostic)];
            _byProject[projectKey] = grouped;
            toPublish = [(DocumentPositionConverter.PathToUri(key), MergeForPath(key))];
        }

        foreach (var (uri, list) in toPublish)
            await publishAsync(uri, list).ConfigureAwait(false);
    }

    public async Task ClearProjectAsync(string projectId)
    {
        List<(string Uri, IReadOnlyList<LspDiagnostic> Diagnostics)> toPublish;
        lock (_gate)
        {
            if (!_byProject.Remove(projectId, out var previous))
                return;
            toPublish = previous.Keys
                .Select(path => (DocumentPositionConverter.PathToUri(path), MergeForPath(path)))
                .ToList();
        }

        foreach (var (uri, list) in toPublish)
            await publishAsync(uri, list).ConfigureAwait(false);
    }

    private IReadOnlyList<LspDiagnostic> MergeForPath(string canonicalPath)
    {
        var merged = new List<LspDiagnostic>();
        foreach (var projectMap in _byProject.Values)
        {
            if (projectMap.TryGetValue(canonicalPath, out var list))
                merged.AddRange(list);
        }
        return merged;
    }
}
