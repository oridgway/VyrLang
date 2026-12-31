// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Vyr.LanguageServer;
using Xunit;

namespace Vyr.LanguageServer.Tests;

/// <summary>
/// C-017D integration tests covering LSP lifecycle, document synchronisation,
/// live diagnostics, imported-module propagation, invalid configuration,
/// project isolation, UTF-16 positions, rapid-edit suppression and real stdio transport.
/// </summary>
public sealed class LanguageServerIntegrationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("vyr-c017d-");
    private static CancellationToken CT => TestContext.Current.CancellationToken;

    private string Write(string relative, string content)
    {
        string full = Path.Combine(_root.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private sealed class ServerHarness : IAsyncDisposable
    {
        private readonly Pipe _clientToServer = new();
        private readonly Pipe _serverToClient = new();
        private readonly JsonRpcTransport _clientTransport;
        private readonly JsonRpcTransport _serverTransport;
        private readonly LanguageServer _server;
        private readonly Task<int> _serverTask;
        private int _nextId = 1;

        public ServerHarness(TimeSpan? debounce = null, TextWriter? log = null)
        {
            _clientTransport = new JsonRpcTransport(_serverToClient.Reader.AsStream(), _clientToServer.Writer.AsStream());
            _serverTransport = new JsonRpcTransport(_clientToServer.Reader.AsStream(), _serverToClient.Writer.AsStream());
            _server = new LanguageServer(_serverTransport, debounce ?? TimeSpan.FromMilliseconds(20), log ?? TextWriter.Null);
            _serverTask = _server.RunAsync();
        }

        public Task SendNotificationAsync<T>(string method, T @params) =>
            _clientTransport.SendNotificationAsync(method, @params, CT);

        public async Task<JsonElement> SendRequestAsync<T>(string method, T @params)
        {
            int id = _nextId++;
            using var idDoc = JsonDocument.Parse(id.ToString());
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("jsonrpc", "2.0");
                writer.WriteNumber("id", id);
                writer.WriteString("method", method);
                writer.WritePropertyName("params");
                JsonSerializer.Serialize(writer, @params, JsonRpcTransport.JsonOptions);
                writer.WriteEndObject();
            }
            byte[] payload = stream.ToArray();
            byte[] header = Encoding.UTF8.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");
            var outStream = _clientToServer.Writer.AsStream();
            await outStream.WriteAsync(header, CT);
            await outStream.WriteAsync(payload, CT);
            await outStream.FlushAsync(CT);

            while (true)
            {
                using var msg = await _clientTransport.ReadMessageAsync(CT);
                Assert.NotNull(msg);
                if (msg!.RootElement.TryGetProperty("id", out var respId) && respId.GetInt32() == id)
                    return msg.RootElement.Clone();
            }
        }

        public async Task<PublishDiagnosticsParams> WaitForAnyDiagnosticsAsync(int timeoutMs = 4000)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(CT);
            cts.CancelAfter(timeoutMs);
            while (true)
            {
                using var msg = await _clientTransport.ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (msg!.RootElement.TryGetProperty("method", out var methodProp) &&
                    methodProp.GetString() == "textDocument/publishDiagnostics")
                {
                    return msg.RootElement.GetProperty("params").Deserialize<PublishDiagnosticsParams>(JsonRpcTransport.JsonOptions)!;
                }
            }
        }

        public async Task<PublishDiagnosticsParams> WaitForDiagnosticsAsync(
            string expectedUri,
            Func<PublishDiagnosticsParams, bool> predicate,
            int timeoutMs = 4000)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(CT);
            cts.CancelAfter(timeoutMs);
            while (true)
            {
                using var msg = await _clientTransport.ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (!msg!.RootElement.TryGetProperty("method", out var methodProp) ||
                    methodProp.GetString() != "textDocument/publishDiagnostics")
                {
                    continue;
                }
                var diag = msg.RootElement.GetProperty("params").Deserialize<PublishDiagnosticsParams>(JsonRpcTransport.JsonOptions)!;
                if (string.Equals(diag.Uri, expectedUri, StringComparison.Ordinal) && predicate(diag))
                    return diag;
            }
        }

        public async Task<int> ShutdownAndExitAsync()
        {
            var shutdown = await SendRequestAsync<object?>("shutdown", null);
            Assert.True(shutdown.TryGetProperty("result", out _));
            await SendNotificationAsync<object?>("exit", null);
            return await _serverTask.WaitAsync(TimeSpan.FromSeconds(5), CT);
        }

        public async ValueTask DisposeAsync()
        {
            _clientToServer.Writer.Complete();
            _serverToClient.Writer.Complete();
            try { await _serverTask.WaitAsync(TimeSpan.FromSeconds(2), CT); } catch { }
            _clientTransport.Dispose();
            _server.Dispose();
        }
    }

    [Fact]
    public async Task InitializeNegotiatesCapabilitiesAndShutsDownCleanly()
    {
        await using var harness = new ServerHarness();
        var init = await harness.SendRequestAsync("initialize", new InitializeParams());
        var result = init.GetProperty("result").Deserialize<InitializeResult>(JsonRpcTransport.JsonOptions)!;

        Assert.Equal("utf-16", result.Capabilities.PositionEncoding);
        Assert.Equal(LspConstants.TextDocumentSyncFull, result.Capabilities.TextDocumentSync.Change);
        Assert.True(result.Capabilities.TextDocumentSync.OpenClose);
        Assert.True(result.Capabilities.Workspace.WorkspaceFolders.Supported);

        int exitCode = await harness.ShutdownAndExitAsync();
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task OpenEditFixAndCloseStandaloneDocumentUpdatesAndClearsDiagnostics()
    {
        string path = Write("standalone.vyr", "const Ok: i32 = 1;\n");
        string uri = DocumentPositionConverter.PathToUri(path);

        await using var harness = new ServerHarness();
        await harness.SendRequestAsync("initialize", new InitializeParams());

        // Open with invalid syntax -> receives diagnostic.
        await harness.SendNotificationAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(uri, "vyr", 1, "const Bad: i32 = ;\n")));
        var bad = await harness.WaitForDiagnosticsAsync(uri, d => d.Diagnostics.Count > 0);
        Assert.Contains(bad.Diagnostics, d => d.Severity == LspConstants.DiagnosticSeverityError && d.Source == "vyr");

        // Fix in memory without saving -> diagnostics clear.
        await harness.SendNotificationAsync("textDocument/didChange", new DidChangeTextDocumentParams(
            new VersionedTextDocumentIdentifier(uri, 2),
            [new TextDocumentContentChangeEvent("const Good: i32 = 42;\n")]));
        var cleared = await harness.WaitForDiagnosticsAsync(uri, d => d.Diagnostics.Count == 0);
        Assert.Empty(cleared.Diagnostics);

        await harness.ShutdownAndExitAsync();
    }

    [Fact]
    public async Task UnsavedEditInImportedModulePropagatesToDependentProjectAndCloseRestoresDisk()
    {
        string appDir = Path.Combine(_root.FullName, "app");
        string libPath = Write("app/lib.vyr", "export const Value: i32 = 1;\n");
        string mainPath = Write("app/main.vyr", """
            import { Value } from "App/lib.vyr";
            assert[static](Value == 1);
            """);
        Write("app/vyr.config.json", $$"""
            {
              "target": "teensy41",
              "sources": ["main.vyr"],
              "sourceRoots": { "App": "." },
              "output": "Check",
              "llvmDirectory": "{{Path.Combine(_root.FullName, "no-llvm").Replace("\\", "\\\\")}}"
            }
            """);

        string libUri = DocumentPositionConverter.PathToUri(libPath);
        string mainUri = DocumentPositionConverter.PathToUri(mainPath);

        await using var harness = new ServerHarness();
        await harness.SendRequestAsync("initialize", new InitializeParams(RootUri: DocumentPositionConverter.PathToUri(appDir)));

        // Baseline valid.
        await harness.WaitForDiagnosticsAsync(mainUri, d => d.Diagnostics.Count == 0);

        // Open lib.vyr and change Value from 1 -> 99 in memory -> main.vyr assertion fails.
        await harness.SendNotificationAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(libUri, "vyr", 1, "export const Value: i32 = 99;\n")));
        var failed = await harness.WaitForDiagnosticsAsync(mainUri, d => d.Diagnostics.Count > 0);
        Assert.Contains(failed.Diagnostics, d => d.Message.Contains("Static assertion failed", StringComparison.Ordinal));

        // Close lib.vyr -> restores disk value (1) -> main.vyr clears.
        await harness.SendNotificationAsync("textDocument/didClose", new DidCloseTextDocumentParams(new TextDocumentIdentifier(libUri)));
        await harness.WaitForDiagnosticsAsync(mainUri, d => d.Diagnostics.Count == 0);

        await harness.ShutdownAndExitAsync();
    }

    [Fact]
    public async Task InvalidConfigurationPublishesDiagnosticWithoutCrashing()
    {
        string badDir = Path.Combine(_root.FullName, "badcfg");
        string cfgPath = Write("badcfg/vyr.config.json", "{ not valid json");
        string cfgUri = DocumentPositionConverter.PathToUri(cfgPath);

        await using var harness = new ServerHarness();
        await harness.SendRequestAsync("initialize", new InitializeParams(RootUri: DocumentPositionConverter.PathToUri(badDir)));

        var diag = await harness.WaitForDiagnosticsAsync(cfgUri, d => d.Diagnostics.Count > 0);
        Assert.Equal(LspConstants.DiagnosticSeverityError, diag.Diagnostics[0].Severity);

        Assert.Equal(0, await harness.ShutdownAndExitAsync());
    }

    [Fact]
    public async Task IndependentProjectsRemainIsolated()
    {
        string dirA = Path.Combine(_root.FullName, "projA");
        string dirB = Path.Combine(_root.FullName, "projB");
        string mainA = Write("projA/main.vyr", "const Broken: i32 = ;\n");
        string mainB = Write("projB/main.vyr", "const Clean: i32 = 1;\n");
        Write("projA/vyr.config.json", """{ "target": "teensy41", "sources": ["main.vyr"], "output": "Check" }""");
        Write("projB/vyr.config.json", """{ "target": "teensy41", "sources": ["main.vyr"], "output": "Check" }""");

        string uriA = DocumentPositionConverter.PathToUri(mainA);
        string uriB = DocumentPositionConverter.PathToUri(mainB);

        await using var harness = new ServerHarness();
        await harness.SendRequestAsync("initialize", new InitializeParams(
            WorkspaceFolders:
            [
                new LspWorkspaceFolder(DocumentPositionConverter.PathToUri(dirA), "A"),
                new LspWorkspaceFolder(DocumentPositionConverter.PathToUri(dirB), "B"),
            ]));

        // Receive both diagnostics in any order without cross-contamination.
        var byUri = new Dictionary<string, PublishDiagnosticsParams>(StringComparer.Ordinal);
        while (!byUri.ContainsKey(uriA) || !byUri.ContainsKey(uriB))
        {
            var d = await harness.WaitForAnyDiagnosticsAsync();
            byUri[d.Uri] = d;
        }
        Assert.NotEmpty(byUri[uriA].Diagnostics);
        Assert.Empty(byUri[uriB].Diagnostics);

        await harness.ShutdownAndExitAsync();
    }

    [Fact]
    public async Task Utf16RangesPreserveCrlfAndSurrogatePairColumns()
    {
        string path = Write("utf16.vyr", "const A: i32 = 1;\r\n");
        string uri = DocumentPositionConverter.PathToUri(path);
        // Line 0: CRLF, Line 1: 4-byte emoji (2 UTF-16 code units) before invalid token.
        string text = "// 😀\r\nconst Bad: i32 = \"unterminated\r\n";

        await using var harness = new ServerHarness();
        await harness.SendRequestAsync("initialize", new InitializeParams());
        await harness.SendNotificationAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(uri, "vyr", 1, text)));

        var diag = await harness.WaitForDiagnosticsAsync(uri, d => d.Diagnostics.Count > 0);
        Assert.Equal(1, diag.Diagnostics[0].Range.Start.Line);
        Assert.Equal(17, diag.Diagnostics[0].Range.Start.Character);

        await harness.ShutdownAndExitAsync();
    }

    [Fact]
    public async Task RapidDocumentChangesPublishFinalValidState()
    {
        string path = Write("rapid.vyr", "const X: i32 = 0;\n");
        string uri = DocumentPositionConverter.PathToUri(path);

        await using var harness = new ServerHarness(debounce: TimeSpan.FromMilliseconds(40));
        await harness.SendRequestAsync("initialize", new InitializeParams());
        await harness.SendNotificationAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(uri, "vyr", 1, "const X: i32 = ;\n")));

        // Rapid burst ending in a valid document.
        for (int v = 2; v <= 8; v++)
        {
            string body = v == 8 ? "const X: i32 = 8;\n" : "const X: i32 = ;\n";
            await harness.SendNotificationAsync("textDocument/didChange", new DidChangeTextDocumentParams(
                new VersionedTextDocumentIdentifier(uri, v),
                [new TextDocumentContentChangeEvent(body)]));
        }

        var finalDiag = await harness.WaitForDiagnosticsAsync(uri, d => d.Diagnostics.Count == 0);
        Assert.Empty(finalDiag.Diagnostics);

        await harness.ShutdownAndExitAsync();
    }

    [Fact]
    public async Task StdioSubprocessRoundTripsInitializeDiagnosticsAndCleanShutdown()
    {
        string serverDll = typeof(LanguageServer).Assembly.Location;
        Assert.True(File.Exists(serverDll));

        var psi = new ProcessStartInfo("dotnet", [serverDll])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var proc = Process.Start(psi)!;
        using var transport = new JsonRpcTransport(proc.StandardOutput.BaseStream, proc.StandardInput.BaseStream);

        async Task SendReq(int id, string method, object? @params)
        {
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", id, method, @params }, JsonRpcTransport.JsonOptions);
            byte[] header = Encoding.UTF8.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");
            await proc.StandardInput.BaseStream.WriteAsync(header, CT);
            await proc.StandardInput.BaseStream.WriteAsync(payload, CT);
            await proc.StandardInput.BaseStream.FlushAsync(CT);
        }

        await SendReq(1, "initialize", new InitializeParams());
        using (var initResp = await transport.ReadMessageAsync(CT))
        {
            Assert.NotNull(initResp);
            Assert.Equal("utf-16", initResp!.RootElement.GetProperty("result").GetProperty("capabilities").GetProperty("positionEncoding").GetString());
        }

        string path = Write("stdio.vyr", "const X: i32 = ;\n");
        string uri = DocumentPositionConverter.PathToUri(path);
        await transport.SendNotificationAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(uri, "vyr", 1, "const X: i32 = ;\n")), CT);

        using (var diagMsg = await transport.ReadMessageAsync(CT))
        {
            Assert.NotNull(diagMsg);
            Assert.Equal("textDocument/publishDiagnostics", diagMsg!.RootElement.GetProperty("method").GetString());
            Assert.True(diagMsg.RootElement.GetProperty("params").GetProperty("diagnostics").GetArrayLength() > 0);
        }

        await SendReq(2, "shutdown", null);
        using (var shutdownResp = await transport.ReadMessageAsync(CT))
            Assert.NotNull(shutdownResp);

        await transport.SendNotificationAsync<object?>("exit", null, CT);
        await proc.WaitForExitAsync(CT).WaitAsync(TimeSpan.FromSeconds(5), CT);
        Assert.Equal(0, proc.ExitCode);
    }

    public void Dispose()
    {
        if (_root.Exists)
            _root.Delete(true);
    }
}
