// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Vyr.Compiler;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;
using Vyr.LanguageServer;
using Xunit;

namespace Vyr.LanguageServer.Tests;

/// <summary>
/// C-017E regression tests for canonical member identity, C-017D workspace/diagnostic
/// follow-ups, context-aware completion, import completion and signature help.
/// </summary>
public sealed class IntelliSenseAndRegressionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("vyr-c017e-");
    private static CancellationToken CT => TestContext.Current.CancellationToken;

    private string Write(string relative, string content)
    {
        string full = Path.Combine(_root.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static SourceText Snap(string text, string path) =>
        SourceText.Decode(Encoding.UTF8.GetBytes(text), new SourceIdentity(path)).Source!;

    private sealed class Harness : IAsyncDisposable
    {
        private readonly Pipe _c2s = new();
        private readonly Pipe _s2c = new();
        private readonly JsonRpcTransport _client;
        private readonly JsonRpcTransport _serverTransport;
        private readonly LanguageServer _server;
        private readonly Task<int> _serverTask;
        private int _nextId = 1;

        public Harness()
        {
            _client = new JsonRpcTransport(_s2c.Reader.AsStream(), _c2s.Writer.AsStream());
            _serverTransport = new JsonRpcTransport(_c2s.Reader.AsStream(), _s2c.Writer.AsStream());
            _server = new LanguageServer(_serverTransport, TimeSpan.FromMilliseconds(15), TextWriter.Null);
            _serverTask = _server.RunAsync();
        }

        public Task NotifyAsync<T>(string method, T @params) =>
            _client.SendNotificationAsync(method, @params, CT);

        public async Task<JsonElement> RequestAsync<T>(string method, T @params)
        {
            int id = _nextId++;
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream))
            {
                w.WriteStartObject();
                w.WriteString("jsonrpc", "2.0");
                w.WriteNumber("id", id);
                w.WriteString("method", method);
                w.WritePropertyName("params");
                JsonSerializer.Serialize(w, @params, JsonRpcTransport.JsonOptions);
                w.WriteEndObject();
            }
            byte[] payload = stream.ToArray();
            byte[] header = Encoding.UTF8.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");
            var outStream = _c2s.Writer.AsStream();
            await outStream.WriteAsync(header, CT);
            await outStream.WriteAsync(payload, CT);
            await outStream.FlushAsync(CT);

            while (true)
            {
                using var msg = await _client.ReadMessageAsync(CT);
                Assert.NotNull(msg);
                if (msg!.RootElement.TryGetProperty("id", out var respId) && respId.GetInt32() == id)
                    return msg.RootElement.Clone();
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await RequestAsync<object?>("shutdown", null);
                await NotifyAsync<object?>("exit", null);
            }
            catch { }
            _c2s.Writer.Complete();
            _s2c.Writer.Complete();
            try { await _serverTask.WaitAsync(TimeSpan.FromSeconds(2), CT); } catch { }
            _client.Dispose();
            _server.Dispose();
        }
    }

    [Fact]
    public async Task SameNamedTypesAcrossModulesKeepDistinctCanonicalMembers()
    {
        string modA = Write("same/a.vyr", """
            export class Node {
                public function fromA(): i32 { return 1; }
                private function secretA(): i32 { return 2; }
            }
            """);
        string modB = Write("same/b.vyr", """
            export class Node {
                public function fromB(): i32 { return 3; }
                protected function protB(): i32 { return 4; }
            }
            """);
        string main = Write("same/main.vyr", """
            import { Node as NodeA } from "Same/a.vyr";
            import { Node as NodeB } from "Same/b.vyr";

            class[static] App {
                public function test(a: NodeA, b: NodeB): i32 {
                    return a.fromA() + b.fromB();
                }
            }
            """);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("same", new CompilationConfiguration
        {
            Sources = [main],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Same"] = Path.Combine(_root.FullName, "same") },
            Output = OutputKind.Check,
        });

        var snapshot = await ws.AnalyzeProjectAsync(project.Id, CT);
        Assert.True(snapshot.Success);
        var model = snapshot.Semantics.Model!;

        var symA = model.GetDocumentSymbols(modA).Single(s => s.Name == "Node" && s.Kind == SemanticSymbolKind.Class);
        var symB = model.GetDocumentSymbols(modB).Single(s => s.Name == "Node" && s.Kind == SemanticSymbolKind.Class);
        Assert.False(ReferenceEquals(symA.Identity, symB.Identity));

        var membersA = model.GetMembersByIdentity(symA.Identity);
        var membersB = model.GetMembersByIdentity(symB.Identity);
        Assert.Contains(membersA, m => m.Name == "fromA");
        Assert.DoesNotContain(membersA, m => m.Name == "fromB");
        Assert.DoesNotContain(membersA, m => m.Name == "secretA");

        Assert.Contains(membersB, m => m.Name == "fromB");
        Assert.DoesNotContain(membersB, m => m.Name == "fromA");
        Assert.DoesNotContain(membersB, m => m.Name == "protB");
    }

    [Fact]
    public async Task WorkspaceDoesNotInvalidateUnrelatedProjectAfterDiscovery()
    {
        string aPath = Write("iso/a.vyr", "const A: i32 = 1;\n");
        string bPath = Write("iso/b.vyr", "const B: i32 = 2;\n");

        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(aPath);
        ws.AddStandaloneDocument(bPath);

        var snapA = await ws.AnalyzeProjectAsync(aPath, CT);
        var snapB = await ws.AnalyzeProjectAsync(bPath, CT);
        Assert.True(ws.IsCurrent(snapA));
        Assert.True(ws.IsCurrent(snapB));

        ws.OpenOrUpdateDocument(aPath, Snap("const A: i32 = 99;\n", aPath));
        Assert.False(ws.IsCurrent(snapA));
        Assert.True(ws.IsCurrent(snapB));
    }

    [Fact]
    public async Task DiagnosticPublisherRejectsStaleOutOfOrderVersion()
    {
        var published = new List<(string Uri, int Count)>();
        var publisher = new DiagnosticPublisher((uri, list) =>
        {
            published.Add((uri, list.Count));
            return Task.CompletedTask;
        });

        string path = Write("race/main.vyr", "const X: i32 = 1;\n");
        var dummyDiag = new SourceDiagnostic("VYR2301", DiagnosticSeverity.Error, DiagnosticCategory.Semantic, "old", new SourceIdentity(path));

        Assert.True(await publisher.ReplaceProjectDiagnosticsAsync("p", 10, [], [path]));
        Assert.False(await publisher.ReplaceProjectDiagnosticsAsync("p", 9, [dummyDiag], [path]));
        Assert.Single(published);
        Assert.Equal(0, published[0].Count);
    }

    [Fact]
    public async Task CompletionCoversScopeAliasesTypesModifiersMembersAndImports()
    {
        string libPath = Write("intelli/lib.vyr", """
            /** Exported helper class. */
            export class Motor {
                public function start(speed: i32): void { }
                private function secret(): void { }
            }
            export const MaxSpeed: i32 = 100;
            """);
        string mainText = """
            import { Motor as Drive, MaxSpeed as Top } from "Intelli/lib.vyr";

            class[static] Demo {
                public function run(m: Drive, count: i32): void {
                    var localValue: i32 = Top;
                    m.
                }
            }
            """;
        string mainPath = Write("intelli/main.vyr", mainText);
        Write("intelli/vyr.config.json", """{ "target": "teensy41", "sources": ["main.vyr"], "sourceRoots": { "Intelli": "." }, "output": "Check" }""");

        await using var harness = new Harness();
        var init = await harness.RequestAsync("initialize", new InitializeParams(
            RootUri: DocumentPositionConverter.PathToUri(Path.Combine(_root.FullName, "intelli"))));
        Assert.True(init.GetProperty("result").GetProperty("capabilities").TryGetProperty("completionProvider", out _));
        Assert.True(init.GetProperty("result").GetProperty("capabilities").TryGetProperty("signatureHelpProvider", out _));

        string mainUri = DocumentPositionConverter.PathToUri(mainPath);
        await harness.NotifyAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(mainUri, "vyr", 1, mainText)));

        // 1. Instance member completion on `m.` includes `start` and excludes `secret`.
        var memberResp = await harness.RequestAsync("textDocument/completion", new CompletionParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(5, 10),
            new CompletionContext(2, ".")));
        var memberList = memberResp.GetProperty("result").Deserialize<CompletionList>(JsonRpcTransport.JsonOptions)!;
        Assert.Contains(memberList.Items, i => i.Label == "start");
        Assert.DoesNotContain(memberList.Items, i => i.Label == "secret");

        // 2. General scope completion includes alias `Drive`/`Top`, param `count`, local `localValue` and keyword `return`.
        var scopeResp = await harness.RequestAsync("textDocument/completion", new CompletionParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(4, 30)));
        var scopeList = scopeResp.GetProperty("result").Deserialize<CompletionList>(JsonRpcTransport.JsonOptions)!;
        Assert.Contains(scopeList.Items, i => i.Label == "Drive");
        Assert.Contains(scopeList.Items, i => i.Label == "Top");
        Assert.Contains(scopeList.Items, i => i.Label == "count");
        Assert.Contains(scopeList.Items, i => i.Label == "return" && i.Kind == LspConstants.CompletionKindKeyword);

        // 3. Definition list completion inside `[static]`.
        var defResp = await harness.RequestAsync("textDocument/completion", new CompletionParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(2, 7)));
        var defList = defResp.GetProperty("result").Deserialize<CompletionList>(JsonRpcTransport.JsonOptions)!;
        Assert.Contains(defList.Items, i => i.Label == "static");
        Assert.Contains(defList.Items, i => i.Label == "entry");

        // 4. Import exported symbol completion inside `{ ... }`.
        var importResp = await harness.RequestAsync("textDocument/completion", new CompletionParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(0, 10)));
        var importList = importResp.GetProperty("result").Deserialize<CompletionList>(JsonRpcTransport.JsonOptions)!;
        Assert.Contains(importList.Items, i => i.Label == "Motor");
        Assert.Contains(importList.Items, i => i.Label == "MaxSpeed");

        _ = libPath;
    }

    [Fact]
    public async Task SignatureHelpTracksActiveParameterAndNestedCalls()
    {
        string text = """
            class[static] Math {
                /** Adds three integers. */
                public function add3(a: i32, b: i32, c: i32): i32 {
                    return a + b + c;
                }
                public function run(): i32 {
                    return Math.add3(1, Math.add3(2, 3, 4), );
                }
            }
            """;
        string path = Write("sig/main.vyr", text);
        string uri = DocumentPositionConverter.PathToUri(path);

        await using var harness = new Harness();
        await harness.RequestAsync("initialize", new InitializeParams());
        await harness.NotifyAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(uri, "vyr", 1, text)));

        // Cursor after the outer call's second comma -> activeParameter == 2.
        int outerPos = text.IndexOf("), );", StringComparison.Ordinal) + 2;
        var src = Snap(text, path);
        var pos = src.GetLinePosition(outerPos);
        var resp = await harness.RequestAsync("textDocument/signatureHelp", new SignatureHelpParams(
            new TextDocumentIdentifier(uri),
            new LspPosition(pos.Line, pos.Column)));
        var sig = resp.GetProperty("result").Deserialize<SignatureHelp>(JsonRpcTransport.JsonOptions)!;
        Assert.NotNull(sig);
        Assert.Equal(2, sig.ActiveParameter);
        Assert.Contains("add3(a: i32, b: i32, c: i32): i32", sig.Signatures[0].Label);
        Assert.Equal("Adds three integers.", sig.Signatures[0].Documentation?.Value);

        // Cursor inside nested call's second argument -> activeParameter == 1.
        int innerPos = text.IndexOf("3, 4", StringComparison.Ordinal);
        var ipos = src.GetLinePosition(innerPos);
        var innerResp = await harness.RequestAsync("textDocument/signatureHelp", new SignatureHelpParams(
            new TextDocumentIdentifier(uri),
            new LspPosition(ipos.Line, ipos.Column)));
        var innerSig = innerResp.GetProperty("result").Deserialize<SignatureHelp>(JsonRpcTransport.JsonOptions)!;
        Assert.Equal(1, innerSig.ActiveParameter);
    }

    public void Dispose()
    {
        if (_root.Exists)
            _root.Delete(true);
    }
}
