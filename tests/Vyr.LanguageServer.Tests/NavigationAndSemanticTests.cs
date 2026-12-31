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
/// C-017F regression tests for forward-reference indexing, instance-scoped
/// accessibility, go-to-definition, find-references, hover, hierarchical
/// document symbols, semantic tokens, disk invalidation and async publish ordering.
/// </summary>
public sealed class NavigationAndSemanticTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("vyr-c017f-");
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
    public async Task ForwardReferenceIsIndexedForPositionBasedLookup()
    {
        string text = """
            class[static] Fwd {
                public function caller(): i32 {
                    return Fwd.target();
                }
                public function target(): i32 {
                    return 41;
                }
            }
            """;
        string path = Write("fwd/main.vyr", text);
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        var snapshot = await ws.AnalyzeProjectAsync(path, CT);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Semantics.Diagnostics.Select(d => d.Message)));

        int refOffset = text.IndexOf("target();", StringComparison.Ordinal) + 2;
        var resolved = snapshot.Semantics.Model!.GetSymbolAt(path, refOffset);
        Assert.NotNull(resolved);
        Assert.Equal("target", resolved!.Name);
        Assert.Equal(SemanticSymbolKind.Method, resolved.Kind);

        var def = NavigationProvider.GetDefinition(snapshot, path, refOffset);
        Assert.NotNull(def);
        Assert.Equal(4, def!.Range.Start.Line);
        Assert.Equal(20, def.Range.Start.Character);
        Assert.Equal(26, def.Range.End.Character);
    }

    [Fact]
    public async Task MemberAccessRespectsInstanceScopedPrivateAndProtectedRules()
    {
        string text = """
            class Base {
                protected function prot(): void { }
                private function priv(): void { }
                public function pub(): void { }

                public function check(other: Base): void {
                    this.pub();
                    other.pub();
                }

                public function[static] fromStatic(b: Base): void {
                    b.pub();
                }
            }
            """;
        string path = Write("access/main.vyr", text);
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        var snapshot = await ws.AnalyzeProjectAsync(path, CT);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Semantics.Diagnostics.Select(d => d.Message)));

        var model = snapshot.Semantics.Model!;
        var baseSym = model.GetDocumentSymbols(path).Single(s => s.Name == "Base" && s.Kind == SemanticSymbolKind.Class);
        int instanceBodyOffset = text.IndexOf("this.pub", StringComparison.Ordinal);
        int staticBodyOffset = text.IndexOf("b.pub", StringComparison.Ordinal);

        // Direct `this` inside instance method -> public, protected and private visible.
        var direct = model.GetMembersByIdentity(baseSym.Identity, path, instanceBodyOffset, staticOnly: false, isDirectInstanceReceiver: true);
        Assert.Contains(direct, m => m.Name == "pub");
        Assert.Contains(direct, m => m.Name == "prot");
        Assert.Contains(direct, m => m.Name == "priv");

        // Another instance `other` -> only public visible (instance-scoped privacy).
        var other = model.GetMembersByIdentity(baseSym.Identity, path, instanceBodyOffset, staticOnly: false, isDirectInstanceReceiver: false);
        Assert.Contains(other, m => m.Name == "pub");
        Assert.DoesNotContain(other, m => m.Name == "prot");
        Assert.DoesNotContain(other, m => m.Name == "priv");

        // Static method -> even with direct flag false/true, instance-private/protected excluded.
        var fromStatic = model.GetMembersByIdentity(baseSym.Identity, path, staticBodyOffset, staticOnly: false, isDirectInstanceReceiver: true);
        Assert.Contains(fromStatic, m => m.Name == "pub");
        Assert.DoesNotContain(fromStatic, m => m.Name == "prot");
        Assert.DoesNotContain(fromStatic, m => m.Name == "priv");
    }

    [Fact]
    public async Task DefinitionReferencesHoverOutlineAndSemanticTokensWorkEndToEnd()
    {
        string libText = """
            /** Shared scaling factor. */
            export const Factor: i32 = 10;
            """;
        string mainText = """
            import { Factor as Scale } from "Nav/lib.vyr";

            /** Utility class. */
            class[static] Calc {
                /** Scales the input value. */
                public function apply(v: i32): i32 {
                    return v * Scale;
                }
            }
            """;
        string libPath = Write("nav/lib.vyr", libText);
        string mainPath = Write("nav/main.vyr", mainText);
        Write("nav/vyr.config.json", """{ "target": "teensy41", "sources": ["main.vyr"], "sourceRoots": { "Nav": "." }, "output": "Check" }""");

        string libUri = DocumentPositionConverter.PathToUri(libPath);
        string mainUri = DocumentPositionConverter.PathToUri(mainPath);
        var mainSrc = Snap(mainText, mainPath);

        await using var harness = new Harness();
        var init = await harness.RequestAsync("initialize", new InitializeParams(
            RootUri: DocumentPositionConverter.PathToUri(Path.Combine(_root.FullName, "nav"))));
        var caps = init.GetProperty("result").GetProperty("capabilities");
        Assert.True(caps.GetProperty("definitionProvider").GetBoolean());
        Assert.True(caps.GetProperty("referencesProvider").GetBoolean());
        Assert.True(caps.GetProperty("hoverProvider").GetBoolean());
        Assert.True(caps.GetProperty("documentSymbolProvider").GetBoolean());
        Assert.True(caps.TryGetProperty("semanticTokensProvider", out _));

        await harness.NotifyAsync("textDocument/didOpen", new DidOpenTextDocumentParams(
            new TextDocumentItem(mainUri, "vyr", 1, mainText)));

        // Go to definition on `Scale` inside `return v * Scale;` -> identifier `Factor` in lib.vyr.
        int scaleUse = mainText.IndexOf("Scale;", StringComparison.Ordinal) + 2;
        var scalePos = mainSrc.GetLinePosition(scaleUse);
        var defResp = await harness.RequestAsync("textDocument/definition", new TextDocumentPositionParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(scalePos.Line, scalePos.Column)));
        var defLoc = defResp.GetProperty("result").Deserialize<LspLocation>(JsonRpcTransport.JsonOptions)!;
        Assert.Equal(libUri, defLoc.Uri);
        Assert.Equal(1, defLoc.Range.Start.Line);
        Assert.Equal(13, defLoc.Range.Start.Character);
        Assert.Equal(19, defLoc.Range.End.Character);

        // Find references (includeDeclaration = true vs false).
        var refsWithDecl = (await harness.RequestAsync("textDocument/references", new ReferenceParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(scalePos.Line, scalePos.Column),
            new ReferenceContext(true)))).GetProperty("result").Deserialize<List<LspLocation>>(JsonRpcTransport.JsonOptions)!;
        var refsNoDecl = (await harness.RequestAsync("textDocument/references", new ReferenceParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(scalePos.Line, scalePos.Column),
            new ReferenceContext(false)))).GetProperty("result").Deserialize<List<LspLocation>>(JsonRpcTransport.JsonOptions)!;
        Assert.True(refsWithDecl.Count > refsNoDecl.Count);
        Assert.Contains(refsWithDecl, r => r.Uri == libUri);
        Assert.DoesNotContain(refsNoDecl, r => r.Uri == libUri);

        // Hover on `Scale` shows const name, type and documentation comment.
        var hoverResp = await harness.RequestAsync("textDocument/hover", new TextDocumentPositionParams(
            new TextDocumentIdentifier(mainUri),
            new LspPosition(scalePos.Line, scalePos.Column)));
        var hover = hoverResp.GetProperty("result").Deserialize<Hover>(JsonRpcTransport.JsonOptions)!;
        Assert.Contains("const Factor: i32", hover.Contents.Value);
        Assert.Contains("Shared scaling factor.", hover.Contents.Value);

        // Document outline is hierarchical: Calc contains apply.
        var symbols = (await harness.RequestAsync("textDocument/documentSymbol", new DocumentSymbolParams(
            new TextDocumentIdentifier(mainUri)))).GetProperty("result").Deserialize<List<DocumentSymbol>>(JsonRpcTransport.JsonOptions)!;
        var calc = Assert.Single(symbols, s => s.Name == "Calc");
        Assert.NotNull(calc.Children);
        Assert.Contains(calc.Children!, c => c.Name == "apply");

        // Semantic tokens: multiple of 5, valid type indices, strictly ordered non-overlapping.
        var tokens = (await harness.RequestAsync("textDocument/semanticTokens/full", new SemanticTokensParams(
            new TextDocumentIdentifier(mainUri)))).GetProperty("result").Deserialize<SemanticTokens>(JsonRpcTransport.JsonOptions)!;
        Assert.NotEmpty(tokens.Data);
        Assert.Equal(0, tokens.Data.Count % 5);

        int line = 0;
        int col = 0;
        int prevEndLine = -1;
        int prevEndCol = -1;
        for (int i = 0; i < tokens.Data.Count; i += 5)
        {
            int dLine = tokens.Data[i];
            int dCol = tokens.Data[i + 1];
            int len = tokens.Data[i + 2];
            int typeIdx = tokens.Data[i + 3];
            Assert.True(dLine >= 0 && dCol >= 0 && len > 0);
            Assert.InRange(typeIdx, 0, NavigationProvider.TokenTypes.Length - 1);
            line += dLine;
            col = dLine == 0 ? col + dCol : dCol;
            Assert.True(line > prevEndLine || (line == prevEndLine && col >= prevEndCol));
            prevEndLine = line;
            prevEndCol = col + len;
        }
    }

    [Fact]
    public async Task AsyncDiagnosticPublisherNeverReordersStaleAfterNewer()
    {
        var delivered = new List<int>();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var publisher = new DiagnosticPublisher(async (_, list) =>
        {
            if (list.Count == 1)
            {
                firstEntered.SetResult();
                await releaseFirst.Task;
            }
            delivered.Add(list.Count);
        });

        string path = Write("order/main.vyr", "const X: i32 = 1;\n");
        var diag = new SourceDiagnostic("VYR2301", DiagnosticSeverity.Error, DiagnosticCategory.Semantic, "err", new SourceIdentity(path));

        var tNew = publisher.ReplaceProjectDiagnosticsAsync("p", 5, [diag], [path]);
        await firstEntered.Task;
        var tOld = publisher.ReplaceProjectDiagnosticsAsync("p", 4, [], [path]);
        releaseFirst.SetResult();

        Assert.True(await tNew);
        Assert.False(await tOld);
        Assert.Equal([1], delivered);
    }

    [Fact]
    public void InvalidateProjectBumpsVersionForDiskBackedChanges()
    {
        string path = Write("disk/main.vyr", "const X: i32 = 1;\n");
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        long v1 = ws.GetProjectVersion(path);
        ws.InvalidateProject(path);
        long v2 = ws.GetProjectVersion(path);
        Assert.True(v2 > v1);
    }

    [Fact]
    public async Task SemanticTokensCoverNominalTypeReferencesAndStaticQualifiers()
    {
        string text = """
            interface Runner {
                function run(): void;
            }

            class Counter implements Runner {
                public function run(): void { }
            }

            class[static] Main {
                public var rank: usize = 0;

                public function inspect(value: Counter): usize {
                    var items: Array<Counter>[2] = uninitialized;
                    Main.rank = Counter.SIZE + Counter.OBJECT_SIZE;
                    return Main.rank + items.LENGTH;
                }
            }
            """;
        string path = Write("semtypes/main.vyr", text);
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        var snapshot = await ws.AnalyzeProjectAsync(path, CT);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Semantics.Diagnostics.Select(d => d.Message)));

        var src = Snap(text, path);
        var tokens = NavigationProvider.GetSemanticTokensFull(snapshot, path);
        var decoded = new List<(int Line, int Col, int Len, string Type, int Modifiers, string Text)>();
        int line = 0;
        int col = 0;
        for (int i = 0; i < tokens.Data.Count; i += 5)
        {
            int dLine = tokens.Data[i];
            int dCol = tokens.Data[i + 1];
            int len = tokens.Data[i + 2];
            int typeIdx = tokens.Data[i + 3];
            int mods = tokens.Data[i + 4];
            line += dLine;
            col = dLine == 0 ? col + dCol : dCol;
            int offset = src.LineStarts[line] + col;
            decoded.Add((line, col, len, NavigationProvider.TokenTypes[typeIdx], mods, text.Substring(offset, len)));
        }

        // Interface reference in `implements Runner`
        Assert.Contains(decoded, t => t.Text == "Runner" && t.Line == 4 && t.Type == "interface");

        // Parameter `value` and type `Counter` get independent tokens on line 11.
        Assert.Contains(decoded, t => t.Text == "value" && t.Line == 11 && t.Type == "parameter" && (t.Modifiers & 1) != 0);
        Assert.Contains(decoded, t => t.Text == "Counter" && t.Line == 11 && t.Type == "class");

        // Collection element type `Array<Counter, 2>`
        Assert.Contains(decoded, t => t.Text == "Counter" && t.Line == 12 && t.Type == "class");

        // Static qualifier `Main` in `Main.rank = ...` and `Counter` in `Counter.SIZE` / `Counter.OBJECT_SIZE`
        Assert.Contains(decoded, t => t.Text == "Main" && t.Line == 13 && t.Type == "class" && (t.Modifiers & 4) != 0);
        Assert.Contains(decoded, t => t.Text == "rank" && t.Line == 13 && t.Type == "variable");
        Assert.Equal(2, decoded.Count(t => t.Text == "Counter" && t.Line == 13 && t.Type == "class"));

        // Go to Definition on `Counter` in `Counter.SIZE` resolves to class Counter declaration identifier.
        int counterSizeOff = text.IndexOf("Counter.SIZE", StringComparison.Ordinal) + 2;
        var def = NavigationProvider.GetDefinition(snapshot, path, counterSizeOff);
        Assert.NotNull(def);
        Assert.Equal(4, def!.Range.Start.Line);
        Assert.Equal(6, def.Range.Start.Character);
        Assert.Equal(13, def.Range.End.Character);

        // Find References on `Counter` finds declaration + param type + array element + SIZE + OBJECT_SIZE.
        var refs = NavigationProvider.GetReferences(snapshot, path, counterSizeOff, includeDeclaration: true);
        Assert.True(refs.Count >= 5, $"Expected >=5 Counter occurrences, got {refs.Count}.");
    }

    public void Dispose()
    {
        if (_root.Exists)
            _root.Delete(true);
    }
}
