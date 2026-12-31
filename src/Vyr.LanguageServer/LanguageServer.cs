// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;
using Vyr.Compiler;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;

namespace Vyr.LanguageServer;

/// <summary>
/// Vyr Language Server Protocol implementation (C-017D).
/// Reuses <see cref="CompilerWorkspace"/> and never invokes lowering, LLVM emission,
/// native compilation or external toolchains.
/// </summary>
public sealed class LanguageServer : IDisposable
{
    private readonly JsonRpcTransport _transport;
    private readonly CompilerWorkspace _workspace = new();
    private readonly ProjectDiscoveryService _discovery;
    private readonly DiagnosticPublisher _diagnostics;
    private readonly TimeSpan _debounceDelay;
    private readonly TextWriter _log;

    private readonly Lock _scheduleLock = new();
    private readonly Dictionary<string, CancellationTokenSource> _pendingAnalyses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _requestCts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AnalysisSnapshot> _snapshotCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _documentVersions = new(StringComparer.Ordinal);

    private bool _initialized;
    private bool _shutdownRequested;
    private bool _exitRequested;

    public LanguageServer(JsonRpcTransport transport, TimeSpan? debounceDelay = null, TextWriter? log = null)
    {
        _transport = transport;
        _debounceDelay = debounceDelay ?? TimeSpan.FromMilliseconds(150);
        _log = log ?? Console.Error;
        _discovery = new ProjectDiscoveryService(_workspace);
        _diagnostics = new DiagnosticPublisher((uri, list) =>
            _transport.SendNotificationAsync("textDocument/publishDiagnostics", new PublishDiagnosticsParams(uri, list)));
    }

    public int ExitCode => _shutdownRequested ? 0 : 1;

    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        while (!_exitRequested && !cancellationToken.IsCancellationRequested)
        {
            JsonDocument? message;
            try
            {
                message = await _transport.ReadMessageAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"Protocol read error: {ex.Message}");
                break;
            }

            if (message is null)
                break;

            using (message)
            {
                await HandleMessageAsync(message.RootElement).ConfigureAwait(false);
            }
        }

        CancelAllPending();
        return ExitCode;
    }

    private async Task HandleMessageAsync(JsonElement root)
    {
        if (!root.TryGetProperty("method", out var methodProp) || methodProp.ValueKind != JsonValueKind.String)
            return;
        string method = methodProp.GetString()!;
        bool hasId = root.TryGetProperty("id", out var idElement);
        JsonElement? paramsElement = root.TryGetProperty("params", out var p) ? p : null;

        if (!_initialized && method is not ("initialize" or "exit"))
        {
            if (hasId)
                await _transport.SendErrorAsync(idElement, LspConstants.ErrorServerNotInitialized, "Server not initialized.").ConfigureAwait(false);
            return;
        }

        try
        {
            switch (method)
            {
                case "initialize":
                    await HandleInitializeAsync(idElement, paramsElement).ConfigureAwait(false);
                    break;
                case "initialized":
                    Log("Vyr language server initialized.");
                    break;
                case "shutdown":
                    CancelAllPending();
                    _shutdownRequested = true;
                    if (hasId)
                        await _transport.SendResponseAsync(idElement, null).ConfigureAwait(false);
                    break;
                case "exit":
                    CancelAllPending();
                    _exitRequested = true;
                    break;
                case "$/cancelRequest":
                    HandleCancelRequest(paramsElement);
                    break;
                case "textDocument/completion":
                    DispatchCancellableRequest(idElement, paramsElement, HandleCompletionAsync);
                    break;
                case "textDocument/signatureHelp":
                    DispatchCancellableRequest(idElement, paramsElement, HandleSignatureHelpAsync);
                    break;
                case "textDocument/definition":
                    DispatchCancellableRequest(idElement, paramsElement, HandleDefinitionAsync);
                    break;
                case "textDocument/references":
                    DispatchCancellableRequest(idElement, paramsElement, HandleReferencesAsync);
                    break;
                case "textDocument/hover":
                    DispatchCancellableRequest(idElement, paramsElement, HandleHoverAsync);
                    break;
                case "textDocument/documentSymbol":
                    DispatchCancellableRequest(idElement, paramsElement, HandleDocumentSymbolAsync);
                    break;
                case "textDocument/semanticTokens/full":
                    DispatchCancellableRequest(idElement, paramsElement, HandleSemanticTokensFullAsync);
                    break;
                case "textDocument/didOpen":
                    HandleDidOpen(paramsElement);
                    break;
                case "textDocument/didChange":
                    HandleDidChange(paramsElement);
                    break;
                case "textDocument/didSave":
                    HandleDidSave(paramsElement);
                    break;
                case "textDocument/didClose":
                    HandleDidClose(paramsElement);
                    break;
                case "workspace/didChangeWatchedFiles":
                    await HandleWatchedFilesAsync(paramsElement).ConfigureAwait(false);
                    break;
                case "workspace/didChangeWorkspaceFolders":
                    await HandleWorkspaceFoldersAsync(paramsElement).ConfigureAwait(false);
                    break;
                default:
                    if (hasId)
                        await _transport.SendErrorAsync(idElement, -32601, $"Method not implemented: {method}").ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log($"Unhandled error in '{method}': {ex}");
            if (hasId)
                await _transport.SendErrorAsync(idElement, LspConstants.ErrorInternalError, ex.Message).ConfigureAwait(false);
        }
    }

    private async Task HandleInitializeAsync(JsonElement id, JsonElement? paramsElement)
    {
        var folders = new List<string>();
        if (paramsElement is { } p)
        {
            var init = p.Deserialize<InitializeParams>(JsonRpcTransport.JsonOptions);
            if (init?.WorkspaceFolders is { Count: > 0 } wsFolders)
            {
                foreach (var folder in wsFolders)
                {
                    if (DocumentPositionConverter.UriToPath(folder.Uri) is { } path)
                        folders.Add(path);
                }
            }
            else if (DocumentPositionConverter.UriToPath(init?.RootUri) is { } rootUriPath)
            {
                folders.Add(rootUriPath);
            }
            else if (!string.IsNullOrWhiteSpace(init?.RootPath))
            {
                folders.Add(Path.GetFullPath(init.RootPath));
            }
        }

        _initialized = true;
        var result = new InitializeResult(
            Capabilities: new ServerCapabilities(
                TextDocumentSync: new TextDocumentSyncOptions(
                    OpenClose: true,
                    Change: LspConstants.TextDocumentSyncFull,
                    Save: new SaveOptions(IncludeText: true)),
                PositionEncoding: "utf-16",
                Workspace: new WorkspaceServerCapabilities(
                    new WorkspaceFoldersServerCapabilities(Supported: true, ChangeNotifications: true)),
                CompletionProvider: new CompletionOptions(TriggerCharacters: [".", "[", "\"", "/", ":"]),
                SignatureHelpProvider: new SignatureHelpOptions(TriggerCharacters: ["(", ","]),
                DefinitionProvider: true,
                ReferencesProvider: true,
                HoverProvider: true,
                DocumentSymbolProvider: true,
                SemanticTokensProvider: new SemanticTokensOptions(NavigationProvider.Legend, Full: true)),
            ServerInfo: new ServerInfo("Vyr Language Server", CompilerInfo.Version));

        await _transport.SendResponseAsync(id, result).ConfigureAwait(false);

        foreach (string folder in folders)
        {
            var projectIds = _discovery.AddWorkspaceFolder(folder);
            foreach (var (cfgPath, diag) in _discovery.GetConfigurationDiagnostics())
                await _diagnostics.ReplaceConfigurationDiagnosticAsync(cfgPath, diag).ConfigureAwait(false);
            foreach (string projectId in projectIds)
                ScheduleAnalysis(projectId, immediate: true);
        }
    }

    private void HandleDidOpen(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p)
            return;
        var open = p.Deserialize<DidOpenTextDocumentParams>(JsonRpcTransport.JsonOptions);
        if (open?.TextDocument is null)
            return;
        string? path = DocumentPositionConverter.UriToPath(open.TextDocument.Uri);
        if (path is null)
            return;

        UpdateDocumentAndSchedule(path, open.TextDocument.Version, open.TextDocument.Text, immediate: true);
    }

    private void HandleDidChange(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p)
            return;
        var change = p.Deserialize<DidChangeTextDocumentParams>(JsonRpcTransport.JsonOptions);
        if (change?.TextDocument is null || change.ContentChanges.Count == 0)
            return;
        string? path = DocumentPositionConverter.UriToPath(change.TextDocument.Uri);
        if (path is null)
            return;

        // Full-document synchronization: last change carries the complete text.
        string text = change.ContentChanges[^1].Text;
        UpdateDocumentAndSchedule(path, change.TextDocument.Version, text, immediate: false);
    }

    private void HandleDidSave(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p)
            return;
        var save = p.Deserialize<DidSaveTextDocumentParams>(JsonRpcTransport.JsonOptions);
        if (save?.TextDocument is null)
            return;
        string? path = DocumentPositionConverter.UriToPath(save.TextDocument.Uri);
        if (path is null)
            return;

        if (save.Text is not null)
        {
            // Preserve the client-supplied document version; never invent synthetic versions on didSave.
            int currentVersion;
            lock (_scheduleLock)
                currentVersion = _documentVersions.GetValueOrDefault(path);
            UpdateDocumentAndSchedule(path, currentVersion, save.Text, immediate: true, isSave: true);
        }
        else
        {
            foreach (string projectId in _discovery.EnsureProjectsForDocument(path))
                ScheduleAnalysis(projectId, immediate: true);
        }
    }

    private void HandleDidClose(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p)
            return;
        var close = p.Deserialize<DidCloseTextDocumentParams>(JsonRpcTransport.JsonOptions);
        if (close?.TextDocument is null)
            return;
        string? path = DocumentPositionConverter.UriToPath(close.TextDocument.Uri);
        if (path is null)
            return;

        lock (_scheduleLock)
            _documentVersions.Remove(path);
        _workspace.CloseDocument(path);

        if (_discovery.RemoveStandaloneProject(path))
        {
            CancelPending(path);
            _ = _diagnostics.ClearProjectAsync(path);
            return;
        }

        foreach (string projectId in _discovery.GetProjectsForDocument(path))
            ScheduleAnalysis(projectId, immediate: true);
    }

    private async Task HandleWatchedFilesAsync(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p)
            return;
        var watched = p.Deserialize<DidChangeWatchedFilesParams>(JsonRpcTransport.JsonOptions);
        if (watched is null)
            return;

        var affectedProjects = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in watched.Changes)
        {
            string? path = DocumentPositionConverter.UriToPath(change.Uri);
            if (path is null)
                continue;

            if (string.Equals(Path.GetFileName(path), ProjectDiscoveryService.ConfigFileName, StringComparison.Ordinal))
            {
                if (change.Type == LspConstants.FileChangeDeleted)
                {
                    _discovery.RemoveConfig(path);
                    CancelPending(path);
                    await _diagnostics.ReplaceConfigurationDiagnosticAsync(path, null).ConfigureAwait(false);
                    await _diagnostics.ClearProjectAsync(path).ConfigureAwait(false);
                }
                else
                {
                    string? reloaded = _discovery.LoadOrReloadConfig(path);
                    var cfgDiag = _discovery.GetConfigurationDiagnostics().GetValueOrDefault(path);
                    await _diagnostics.ReplaceConfigurationDiagnosticAsync(path, cfgDiag).ConfigureAwait(false);
                    if (reloaded is not null)
                        affectedProjects.Add(reloaded);
                    else
                        await _diagnostics.ClearProjectAsync(path).ConfigureAwait(false);
                }
            }
            else if (path.EndsWith(".vyr", StringComparison.Ordinal))
            {
                foreach (string projectId in _discovery.GetProjectsForDocument(path))
                {
                    _workspace.InvalidateProject(projectId);
                    affectedProjects.Add(projectId);
                }
            }
        }

        foreach (string projectId in affectedProjects)
            ScheduleAnalysis(projectId, immediate: true);
    }

    private async Task HandleWorkspaceFoldersAsync(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p)
            return;
        var changed = p.Deserialize<DidChangeWorkspaceFoldersParams>(JsonRpcTransport.JsonOptions);
        if (changed?.Event is null)
            return;

        foreach (var removed in changed.Event.Removed)
        {
            if (DocumentPositionConverter.UriToPath(removed.Uri) is not { } path)
                continue;
            foreach (string projectId in _discovery.RemoveWorkspaceFolder(path))
            {
                CancelPending(projectId);
                await _diagnostics.ClearProjectAsync(projectId).ConfigureAwait(false);
            }
        }

        foreach (var added in changed.Event.Added)
        {
            if (DocumentPositionConverter.UriToPath(added.Uri) is not { } path)
                continue;
            foreach (string projectId in _discovery.AddWorkspaceFolder(path))
                ScheduleAnalysis(projectId, immediate: true);
        }
    }

    private void UpdateDocumentAndSchedule(string path, int version, string text, bool immediate, bool isSave = false)
    {
        lock (_scheduleLock)
        {
            if (!isSave && _documentVersions.TryGetValue(path, out int existing) && version < existing)
                return;
            _documentVersions[path] = version;
        }

        var loaded = SourceText.Decode(Encoding.UTF8.GetBytes(text), new SourceIdentity(path));
        if (loaded.Source is not null)
            _workspace.OpenOrUpdateDocument(path, loaded.Source);

        foreach (string projectId in _discovery.EnsureProjectsForDocument(path))
            ScheduleAnalysis(projectId, immediate);
    }

    private void HandleCancelRequest(JsonElement? paramsElement)
    {
        if (paramsElement is not { } p || !p.TryGetProperty("id", out var idProp))
            return;
        string key = idProp.ToString();
        lock (_scheduleLock)
        {
            if (_requestCts.TryGetValue(key, out var cts))
                cts.Cancel();
        }
    }

    private void DispatchCancellableRequest(
        JsonElement idElement,
        JsonElement? paramsElement,
        Func<JsonElement?, CancellationToken, Task<object?>> handler)
    {
        var idClone = idElement.Clone();
        var paramsClone = paramsElement?.Clone();
        string key = idClone.ToString();
        var cts = new CancellationTokenSource();
        lock (_scheduleLock)
            _requestCts[key] = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                object? result = await handler(paramsClone, cts.Token).ConfigureAwait(false);
                if (cts.Token.IsCancellationRequested)
                {
                    await _transport.SendErrorAsync(idClone, LspConstants.ErrorRequestCancelled, "Request cancelled.").ConfigureAwait(false);
                    return;
                }
                await _transport.SendResponseAsync(idClone, result).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await _transport.SendErrorAsync(idClone, LspConstants.ErrorRequestCancelled, "Request cancelled.").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log($"Request error: {ex}");
                await _transport.SendErrorAsync(idClone, LspConstants.ErrorInternalError, ex.Message).ConfigureAwait(false);
            }
            finally
            {
                lock (_scheduleLock)
                    _requestCts.Remove(key);
                cts.Dispose();
            }
        });
    }

    private async Task<object?> HandleCompletionAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return new CompletionList(false, []);
        var request = p.Deserialize<CompletionParams>(JsonRpcTransport.JsonOptions);
        if (request?.TextDocument is null)
            return new CompletionList(false, []);
        string? path = DocumentPositionConverter.UriToPath(request.TextDocument.Uri);
        if (path is null)
            return new CompletionList(false, []);

        string projectId = SelectProjectForDocument(path);
        var snapshot = await GetOrAnalyzeSnapshotAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
            return new CompletionList(false, []);

        int offset = PositionToOffset(snapshot, path, request.Position);
        return IntelliSenseProvider.GetCompletions(snapshot, path, offset, request.Context?.TriggerCharacter);
    }

    private async Task<object?> HandleSignatureHelpAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return null;
        var request = p.Deserialize<SignatureHelpParams>(JsonRpcTransport.JsonOptions);
        if (request?.TextDocument is null)
            return null;
        string? path = DocumentPositionConverter.UriToPath(request.TextDocument.Uri);
        if (path is null)
            return null;

        string projectId = SelectProjectForDocument(path);
        var snapshot = await GetOrAnalyzeSnapshotAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
            return null;

        int offset = PositionToOffset(snapshot, path, request.Position);
        return IntelliSenseProvider.GetSignatureHelp(snapshot, path, offset);
    }

    /// <summary>
    /// Deterministic project selection: configured projects take precedence over
    /// standalone projects; ties break lexicographically by canonical project ID.
    /// </summary>
    private string SelectProjectForDocument(string canonicalPath)
    {
        var projects = _discovery.EnsureProjectsForDocument(canonicalPath);
        return projects
            .OrderBy(id => _discovery.IsStandaloneProject(id) ? 1 : 0)
            .ThenBy(id => id, StringComparer.Ordinal)
            .First();
    }

    private async Task<object?> HandleDefinitionAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return null;
        var req = p.Deserialize<TextDocumentPositionParams>(JsonRpcTransport.JsonOptions);
        if (req?.TextDocument is null)
            return null;
        string? path = DocumentPositionConverter.UriToPath(req.TextDocument.Uri);
        if (path is null)
            return null;
        var snapshot = await GetOrAnalyzeSnapshotAsync(SelectProjectForDocument(path), cancellationToken).ConfigureAwait(false);
        return snapshot is null ? null : NavigationProvider.GetDefinition(snapshot, path, PositionToOffset(snapshot, path, req.Position));
    }

    private async Task<object?> HandleReferencesAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return Array.Empty<LspLocation>();
        var req = p.Deserialize<ReferenceParams>(JsonRpcTransport.JsonOptions);
        if (req?.TextDocument is null)
            return Array.Empty<LspLocation>();
        string? path = DocumentPositionConverter.UriToPath(req.TextDocument.Uri);
        if (path is null)
            return Array.Empty<LspLocation>();
        var snapshot = await GetOrAnalyzeSnapshotAsync(SelectProjectForDocument(path), cancellationToken).ConfigureAwait(false);
        return snapshot is null
            ? Array.Empty<LspLocation>()
            : NavigationProvider.GetReferences(snapshot, path, PositionToOffset(snapshot, path, req.Position), req.Context.IncludeDeclaration);
    }

    private async Task<object?> HandleHoverAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return null;
        var req = p.Deserialize<TextDocumentPositionParams>(JsonRpcTransport.JsonOptions);
        if (req?.TextDocument is null)
            return null;
        string? path = DocumentPositionConverter.UriToPath(req.TextDocument.Uri);
        if (path is null)
            return null;
        var snapshot = await GetOrAnalyzeSnapshotAsync(SelectProjectForDocument(path), cancellationToken).ConfigureAwait(false);
        return snapshot is null ? null : NavigationProvider.GetHover(snapshot, path, PositionToOffset(snapshot, path, req.Position));
    }

    private async Task<object?> HandleDocumentSymbolAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return Array.Empty<DocumentSymbol>();
        var req = p.Deserialize<DocumentSymbolParams>(JsonRpcTransport.JsonOptions);
        if (req?.TextDocument is null)
            return Array.Empty<DocumentSymbol>();
        string? path = DocumentPositionConverter.UriToPath(req.TextDocument.Uri);
        if (path is null)
            return Array.Empty<DocumentSymbol>();
        var snapshot = await GetOrAnalyzeSnapshotAsync(SelectProjectForDocument(path), cancellationToken).ConfigureAwait(false);
        return snapshot is null ? Array.Empty<DocumentSymbol>() : NavigationProvider.GetDocumentSymbols(snapshot, path);
    }

    private async Task<object?> HandleSemanticTokensFullAsync(JsonElement? paramsElement, CancellationToken cancellationToken)
    {
        if (paramsElement is not { } p)
            return new SemanticTokens([]);
        var req = p.Deserialize<SemanticTokensParams>(JsonRpcTransport.JsonOptions);
        if (req?.TextDocument is null)
            return new SemanticTokens([]);
        string? path = DocumentPositionConverter.UriToPath(req.TextDocument.Uri);
        if (path is null)
            return new SemanticTokens([]);
        var snapshot = await GetOrAnalyzeSnapshotAsync(SelectProjectForDocument(path), cancellationToken).ConfigureAwait(false);
        return snapshot is null ? new SemanticTokens([]) : NavigationProvider.GetSemanticTokensFull(snapshot, path);
    }

    private async Task<AnalysisSnapshot?> GetOrAnalyzeSnapshotAsync(string projectId, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_scheduleLock)
            {
                if (_snapshotCache.TryGetValue(projectId, out var cached) && _workspace.IsCurrent(cached))
                    return cached;
            }

            try
            {
                var snapshot = await _workspace.AnalyzeProjectAsync(projectId, cancellationToken).ConfigureAwait(false);
                if (_workspace.IsCurrent(snapshot))
                {
                    lock (_scheduleLock)
                        _snapshotCache[projectId] = snapshot;
                    return snapshot;
                }
                // Superseded while analyzing; retry with latest workspace state.
            }
            catch (KeyNotFoundException)
            {
                return null;
            }
        }
    }

    private static int PositionToOffset(AnalysisSnapshot snapshot, string canonicalPath, LspPosition position)
    {
        var module = snapshot.Graph.Modules.FirstOrDefault(m =>
            string.Equals(m.Syntax.Source.Path, canonicalPath, StringComparison.Ordinal));
        if (module is null)
            return 0;
        var source = module.Syntax.Source;
        int line = Math.Clamp(position.Line, 0, source.LineStarts.Length - 1);
        int lineStart = source.LineStarts[line];
        int lineEnd = line + 1 < source.LineStarts.Length ? source.LineStarts[line + 1] : source.Length;
        return Math.Clamp(lineStart + Math.Max(0, position.Character), lineStart, lineEnd);
    }

    private void ScheduleAnalysis(string projectId, bool immediate)
    {
        CancellationTokenSource cts;
        lock (_scheduleLock)
        {
            if (_pendingAnalyses.TryGetValue(projectId, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }
            cts = new CancellationTokenSource();
            _pendingAnalyses[projectId] = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (!immediate && _debounceDelay > TimeSpan.Zero)
                    await Task.Delay(_debounceDelay, cts.Token).ConfigureAwait(false);

                cts.Token.ThrowIfCancellationRequested();
                var snapshot = await _workspace.AnalyzeProjectAsync(projectId, cts.Token).ConfigureAwait(false);
                if (cts.Token.IsCancellationRequested || !_workspace.IsCurrent(snapshot))
                    return;

                lock (_scheduleLock)
                    _snapshotCache[projectId] = snapshot;

                var participants = snapshot.Graph.Modules
                    .Select(m => m.Syntax.Source.Path)
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Cast<string>()
                    .ToList();
                _discovery.UpdateParticipants(projectId, participants);

                await _diagnostics.ReplaceProjectDiagnosticsAsync(projectId, snapshot.Version, snapshot.Semantics.Diagnostics, participants)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer edit or shutdown; discard silently.
            }
            catch (KeyNotFoundException)
            {
                // Project removed while analysis was queued.
            }
            catch (Exception ex)
            {
                Log($"Analysis error for project '{projectId}': {ex}");
            }
        });
    }

    private void CancelPending(string projectId)
    {
        lock (_scheduleLock)
        {
            if (_pendingAnalyses.Remove(projectId, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
            }
        }
    }

    private void CancelAllPending()
    {
        lock (_scheduleLock)
        {
            foreach (var cts in _pendingAnalyses.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _pendingAnalyses.Clear();
            foreach (var cts in _requestCts.Values)
                cts.Cancel();
        }
    }

    private void Log(string message) =>
        _log.WriteLine($"[vyr-ls] {message}");

    public void Dispose()
    {
        CancelAllPending();
        _transport.Dispose();
    }
}
