// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Workspace;

/// <summary>Immutable result of analyzing one isolated project context at a specific snapshot version.</summary>
public sealed record AnalysisSnapshot(
    string ProjectId,
    long Version,
    ModuleGraph Graph,
    SemanticResult Semantics,
    CompilationConfiguration Configuration)
{
    public bool Success => Semantics.Success;
}

/// <summary>Metadata describing a registered project context in a <see cref="CompilerWorkspace"/>.</summary>
public sealed record WorkspaceProject(
    string Id,
    string? ConfigurationPath,
    CompilationConfiguration Configuration);

/// <summary>
/// Manages isolated Vyr project contexts (configured via <c>vyr.config.json</c>
/// or standalone <c>.vyr</c> files) and versioned in-memory document snapshots
/// for editor-oriented analysis without requiring LLVM or LSP dependencies.
/// </summary>
public sealed class CompilerWorkspace
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SourceText> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProjectState> _projects = new(StringComparer.Ordinal);
    private long _nextVersion = 1;

    private sealed class ProjectState(string id, string? configPath, CompilationConfiguration configuration, long version)
    {
        public string Id { get; } = id;
        public string? ConfigurationPath { get; } = configPath;
        public CompilationConfiguration Configuration { get; set; } = configuration;
        public long Version { get; set; } = version;
        /// <summary>Known participating canonical paths after discovery; null before first analysis.</summary>
        public HashSet<string>? Participants { get; set; }
    }

    /// <summary>
    /// Registers or updates an unsaved editor document snapshot, invalidating
    /// only projects whose known participants include the document (or whose
    /// participants have not yet been discovered).
    /// </summary>
    public string OpenOrUpdateDocument(string path, SourceText source)
    {
        ArgumentNullException.ThrowIfNull(source);
        string key = OverlaySourceProvider.NormalizeKey(path);
        lock (_gate)
        {
            _documents[key] = source;
            InvalidateProjectsForPath(key);
        }
        return key;
    }

    /// <summary>Removes an in-memory document snapshot so subsequent analyses fall back to disk.</summary>
    public bool CloseDocument(string path)
    {
        string key = OverlaySourceProvider.NormalizeKey(path);
        lock (_gate)
        {
            if (!_documents.Remove(key))
                return false;
            InvalidateProjectsForPath(key);
            return true;
        }
    }

    private void InvalidateProjectsForPath(string canonicalPath)
    {
        foreach (var project in _projects.Values)
        {
            if (project.Participants is null || project.Participants.Contains(canonicalPath))
                project.Version = _nextVersion++;
        }
    }

    /// <summary>Captures an immutable point-in-time overlay over all currently open documents.</summary>
    public OverlaySourceProvider CreateSourceSnapshot()
    {
        lock (_gate)
            return new OverlaySourceProvider(_documents);
    }

    /// <summary>Loads and registers a configured project from <c>vyr.config.json</c>.</summary>
    public (WorkspaceProject? Project, DriverDiagnostic? Diagnostic) AddProjectFromConfiguration(string configPath)
    {
        var loaded = ProjectConfiguration.Load(configPath);
        if (loaded.Diagnostic is not null || loaded.Configuration is null)
            return (null, loaded.Diagnostic);
        string id = Path.GetFullPath(configPath);
        var project = AddOrReplaceProject(id, id, loaded.Configuration);
        return (project, null);
    }

    /// <summary>Registers or replaces an isolated project context with an explicit configuration.</summary>
    public WorkspaceProject AddProject(string id, CompilationConfiguration configuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(configuration);
        return AddOrReplaceProject(id, null, configuration);
    }

    /// <summary>Registers a standalone <c>.vyr</c> document as its own isolated check-only project context.</summary>
    public WorkspaceProject AddStandaloneDocument(string path, OutputKind output = OutputKind.Check)
    {
        string key = OverlaySourceProvider.NormalizeKey(path);
        var configuration = new CompilationConfiguration
        {
            Sources = [key],
            Output = output,
        };
        return AddOrReplaceProject(key, null, configuration);
    }

    private WorkspaceProject AddOrReplaceProject(string id, string? configPath, CompilationConfiguration configuration)
    {
        lock (_gate)
        {
            if (_projects.TryGetValue(id, out var existing))
            {
                existing.Configuration = configuration;
                existing.Version = _nextVersion++;
            }
            else
            {
                _projects.Add(id, new ProjectState(id, configPath, configuration, _nextVersion++));
            }
            return new WorkspaceProject(id, configPath, configuration);
        }
    }

    public bool RemoveProject(string id)
    {
        lock (_gate)
            return _projects.Remove(id);
    }

    /// <summary>Bumps a project's version (e.g. when a relevant disk-backed source file changes).</summary>
    public void InvalidateProject(string id)
    {
        lock (_gate)
        {
            if (_projects.TryGetValue(id, out var state))
                state.Version = _nextVersion++;
        }
    }

    public IReadOnlyList<WorkspaceProject> GetProjects()
    {
        lock (_gate)
            return [.. _projects.Values.Select(p => new WorkspaceProject(p.Id, p.ConfigurationPath, p.Configuration))];
    }

    public long GetProjectVersion(string projectId)
    {
        lock (_gate)
            return _projects.TryGetValue(projectId, out var state) ? state.Version : 0;
    }

    /// <summary>Returns true iff <paramref name="snapshot"/> matches the latest version of its project.</summary>
    public bool IsCurrent(AnalysisSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
            return _projects.TryGetValue(snapshot.ProjectId, out var state) && state.Version == snapshot.Version;
    }

    /// <summary>
    /// Runs coherent, versioned, analysis-only compilation for one project context
    /// using a frozen snapshot of open editor documents with disk fallback.
    /// Does not invoke lowering, LLVM emission, or any external toolchain.
    /// </summary>
    public Task<AnalysisSnapshot> AnalyzeProjectAsync(string projectId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CompilationConfiguration configuration;
        long version;
        OverlaySourceProvider provider;
        lock (_gate)
        {
            if (!_projects.TryGetValue(projectId, out var state))
                throw new KeyNotFoundException($"Unknown workspace project '{projectId}'.");
            configuration = state.Configuration;
            version = state.Version;
            provider = new OverlaySourceProvider(_documents);
        }

        var graph = ModuleGraph.Discover(configuration.Sources, configuration.SourceRoots, provider, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var semantics = SemanticAnalysis.Bind(graph, configuration.Target,
            executable: configuration.Output == OutputKind.Firmware,
            floatingPoint: configuration.FloatingPoint,
            cancellationToken: cancellationToken);

        var participants = new HashSet<string>(
            configuration.Sources.Select(OverlaySourceProvider.NormalizeKey),
            StringComparer.Ordinal);
        foreach (var module in graph.Modules)
        {
            if (!string.IsNullOrWhiteSpace(module.Syntax.Source.Path))
                participants.Add(OverlaySourceProvider.NormalizeKey(module.Syntax.Source.Path));
        }
        lock (_gate)
        {
            if (_projects.TryGetValue(projectId, out var current) && current.Version == version)
                current.Participants = participants;
        }

        return Task.FromResult(new AnalysisSnapshot(projectId, version, graph, semantics, configuration));
    }
}
