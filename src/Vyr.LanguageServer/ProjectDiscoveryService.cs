// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;

namespace Vyr.LanguageServer;

/// <summary>
/// Discovers <c>vyr.config.json</c> manifests within workspace folders and maps
/// participating or standalone <c>.vyr</c> files to isolated <see cref="CompilerWorkspace"/>
/// projects without merging independent compilation graphs.
/// </summary>
public sealed class ProjectDiscoveryService(CompilerWorkspace workspace)
{
    public const string ConfigFileName = "vyr.config.json";

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "node_modules",
        "bin",
        "obj",
        "build",
        "out",
        "TestResults",
    };

    private readonly Lock _gate = new();
    private readonly HashSet<string> _workspaceFolders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _projectParticipants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _standaloneProjects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DriverDiagnostic> _configDiagnostics = new(StringComparer.Ordinal);

    public IReadOnlyList<string> AddWorkspaceFolder(string folderPath)
    {
        string normalized = Path.GetFullPath(folderPath);
        lock (_gate)
            _workspaceFolders.Add(normalized);

        var loaded = new List<string>();
        foreach (string configPath in FindConfigFiles(normalized))
        {
            var projectId = LoadOrReloadConfig(configPath);
            if (projectId is not null)
                loaded.Add(projectId);
        }
        return loaded;
    }

    public IReadOnlyList<string> RemoveWorkspaceFolder(string folderPath)
    {
        string normalized = Path.GetFullPath(folderPath);
        var removedProjects = new List<string>();
        lock (_gate)
        {
            _workspaceFolders.Remove(normalized);
            var toRemove = workspace.GetProjects()
                .Where(p => p.ConfigurationPath is { } cfg && IsUnderFolder(cfg, normalized))
                .Select(p => p.Id)
                .ToList();
            foreach (string id in toRemove)
            {
                workspace.RemoveProject(id);
                _projectParticipants.Remove(id);
                _configDiagnostics.Remove(id);
                removedProjects.Add(id);
            }
        }
        return removedProjects;
    }

    public string? LoadOrReloadConfig(string configPath)
    {
        string normalized = Path.GetFullPath(configPath);
        var (project, diagnostic) = workspace.AddProjectFromConfiguration(normalized);
        lock (_gate)
        {
            if (diagnostic is not null || project is null)
            {
                workspace.RemoveProject(normalized);
                _projectParticipants.Remove(normalized);
                if (diagnostic is not null)
                    _configDiagnostics[normalized] = diagnostic;
                return null;
            }

            _configDiagnostics.Remove(normalized);
            var participants = new HashSet<string>(
                project.Configuration.Sources.Select(OverlaySourceProvider.NormalizeKey),
                StringComparer.Ordinal);
            _projectParticipants[project.Id] = participants;
            foreach (string src in participants)
            {
                if (_standaloneProjects.Remove(src))
                    workspace.RemoveProject(src);
            }
            return project.Id;
        }
    }

    public bool RemoveConfig(string configPath)
    {
        string normalized = Path.GetFullPath(configPath);
        lock (_gate)
        {
            _configDiagnostics.Remove(normalized);
            _projectParticipants.Remove(normalized);
            return workspace.RemoveProject(normalized);
        }
    }

    public IReadOnlyDictionary<string, DriverDiagnostic> GetConfigurationDiagnostics()
    {
        lock (_gate)
            return new Dictionary<string, DriverDiagnostic>(_configDiagnostics, StringComparer.Ordinal);
    }

    public void UpdateParticipants(string projectId, IEnumerable<string> canonicalPaths)
    {
        lock (_gate)
        {
            if (_standaloneProjects.Contains(projectId))
                return;
            var set = new HashSet<string>(canonicalPaths, StringComparer.Ordinal);
            _projectParticipants[projectId] = set;
            foreach (string path in set)
            {
                if (_standaloneProjects.Remove(path))
                    workspace.RemoveProject(path);
            }
        }
    }

    /// <summary>
    /// Returns all project IDs that participate in <paramref name="canonicalPath"/>.
    /// If no configured project claims the file, creates an isolated standalone project.
    /// </summary>
    public IReadOnlyList<string> EnsureProjectsForDocument(string canonicalPath)
    {
        lock (_gate)
        {
            var matches = _projectParticipants
                .Where(kvp => kvp.Value.Contains(canonicalPath))
                .Select(kvp => kvp.Key)
                .ToList();

            if (matches.Count > 0)
                return matches;

            // Also check configured projects whose explicit source roots match the document directory.
            foreach (var project in workspace.GetProjects())
            {
                if (_standaloneProjects.Contains(project.Id))
                    continue;
                if (project.Configuration.Sources.Any(s => string.Equals(OverlaySourceProvider.NormalizeKey(s), canonicalPath, StringComparison.Ordinal)))
                    matches.Add(project.Id);
            }
            if (matches.Count > 0)
                return matches;

            if (!_standaloneProjects.Contains(canonicalPath))
            {
                workspace.AddStandaloneDocument(canonicalPath);
                _standaloneProjects.Add(canonicalPath);
            }
            return [canonicalPath];
        }
    }

    public IReadOnlyList<string> GetProjectsForDocument(string canonicalPath)
    {
        lock (_gate)
        {
            var result = _projectParticipants
                .Where(kvp => kvp.Value.Contains(canonicalPath))
                .Select(kvp => kvp.Key)
                .ToList();
            if (_standaloneProjects.Contains(canonicalPath))
                result.Add(canonicalPath);
            return result;
        }
    }

    public bool IsStandaloneProject(string projectId)
    {
        lock (_gate)
            return _standaloneProjects.Contains(projectId);
    }

    public bool RemoveStandaloneProject(string canonicalPath)
    {
        lock (_gate)
        {
            if (!_standaloneProjects.Remove(canonicalPath))
                return false;
            return workspace.RemoveProject(canonicalPath);
        }
    }

    private static IEnumerable<string> FindConfigFiles(string root)
    {
        if (!Directory.Exists(root))
            yield break;

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            string candidate = Path.Combine(current, ConfigFileName);
            if (File.Exists(candidate))
                yield return candidate;

            IEnumerable<string> subdirs;
            try
            {
                subdirs = Directory.EnumerateDirectories(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string subdir in subdirs)
            {
                string name = Path.GetFileName(subdir);
                if (!IgnoredDirectories.Contains(name))
                    pending.Push(subdir);
            }
        }
    }

    private static bool IsUnderFolder(string path, string folder)
    {
        string normalizedFolder = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(normalizedFolder, StringComparison.Ordinal);
    }
}
