// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Vyr.Compiler;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;
using Vyr.LanguageServer;
using Xunit;

namespace Vyr.LanguageServer.Tests;

/// <summary>
/// C-017H qualification tests covering import completion containment, comment/string
/// completion suppression, hover usage ranges, diagnostic clear serialization and
/// representative multi-module performance metrics.
/// </summary>
public sealed class IntegrationQualificationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("vyr-c017h-");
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

    [Fact]
    public async Task ImportCompletionRejectsTraversalAndEscapingSymlinks()
    {
        string rootDir = Path.Combine(_root.FullName, "pkg");
        string outsideFile = Write("outside/secret.vyr", "export const Secret: i32 = 1;\n");
        Write("pkg/safe.vyr", "export const Safe: i32 = 2;\n");

        string symlinkPath = Path.Combine(rootDir, "escape.vyr");
        try
        {
            File.CreateSymbolicLink(symlinkPath, outsideFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Continue testing traversal containment if symlinks are unavailable.
        }

        string mainText = """
            import { Safe } from "Pkg/";
            import { Secret } from "Pkg/../outside/";
            """;
        string mainPath = Write("pkg/main.vyr", mainText);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("pkg", new CompilationConfiguration
        {
            Sources = [mainPath],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Pkg"] = rootDir },
            Output = OutputKind.Check,
        });

        var snapshot = await ws.AnalyzeProjectAsync(project.Id, CT);

        int safeQuote = mainText.IndexOf("Pkg/\"", StringComparison.Ordinal) + 4;
        var safeList = IntelliSenseProvider.GetCompletions(snapshot, mainPath, safeQuote, "/");
        Assert.Contains(safeList.Items, i => i.Label == "safe.vyr");
        Assert.DoesNotContain(safeList.Items, i => i.Label == "escape.vyr");

        int travQuote = mainText.IndexOf("outside/\"", StringComparison.Ordinal) + 8;
        var travList = IntelliSenseProvider.GetCompletions(snapshot, mainPath, travQuote, "/");
        Assert.Empty(travList.Items);
    }

    [Fact]
    public async Task CompletionIsSuppressedInsideCommentsAndStrings()
    {
        string text = """
            class[static] Demo {
                public function run(): void {
                    // comment line here
                    /* block comment here */
                    const s: String = "hello world";
                }
            }
            """;
        string path = Write("ctx/main.vyr", text);
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        var snapshot = await ws.AnalyzeProjectAsync(path, CT);

        int lineCommentOff = text.IndexOf("comment line", StringComparison.Ordinal) + 5;
        Assert.Empty(IntelliSenseProvider.GetCompletions(snapshot, path, lineCommentOff).Items);

        int blockCommentOff = text.IndexOf("block comment", StringComparison.Ordinal) + 5;
        Assert.Empty(IntelliSenseProvider.GetCompletions(snapshot, path, blockCommentOff).Items);

        int stringOff = text.IndexOf("hello world", StringComparison.Ordinal) + 5;
        Assert.Empty(IntelliSenseProvider.GetCompletions(snapshot, path, stringOff).Items);
    }

    [Fact]
    public async Task HoverRangeMatchesUsageSpanNotDeclarationSpan()
    {
        string libPath = Write("hover/lib.vyr", "export const Gain: i32 = 5;\n");
        string mainText = """
            import { Gain as Level } from "Hov/lib.vyr";
            class[static] Amp {
                public function out(): i32 {
                    return Level;
                }
            }
            """;
        string mainPath = Write("hover/main.vyr", mainText);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("hov", new CompilationConfiguration
        {
            Sources = [mainPath],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Hov"] = Path.Combine(_root.FullName, "hover") },
            Output = OutputKind.Check,
        });
        var snapshot = await ws.AnalyzeProjectAsync(project.Id, CT);
        Assert.True(snapshot.Success);

        int useOffset = mainText.IndexOf("Level;", StringComparison.Ordinal) + 2;
        var hover = NavigationProvider.GetHover(snapshot, mainPath, useOffset);
        Assert.NotNull(hover);
        Assert.NotNull(hover!.Range);
        // Must point at `Level` on line 3 in main.vyr, NOT `Gain` on line 0 in lib.vyr.
        Assert.Equal(3, hover.Range!.Start.Line);
        Assert.Equal(15, hover.Range.Start.Character);
        Assert.Equal(20, hover.Range.End.Character);
        _ = libPath;
    }

    [Fact]
    public async Task ClearProjectAsyncSerializesWithInFlightPublication()
    {
        var events = new List<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var publisher = new DiagnosticPublisher(async (_, list) =>
        {
            if (list.Count == 1)
            {
                entered.SetResult();
                await release.Task;
                events.Add("publish-1");
            }
            else
            {
                events.Add("clear-0");
            }
        });

        string path = Write("clr/main.vyr", "const X: i32 = 1;\n");
        var diag = new SourceDiagnostic("VYR2301", DiagnosticSeverity.Error, DiagnosticCategory.Semantic, "err", new SourceIdentity(path));

        var pubTask = publisher.ReplaceProjectDiagnosticsAsync("p", 1, [diag], [path]);
        await entered.Task;
        var clearTask = publisher.ClearProjectAsync("p");
        release.SetResult();

        await Task.WhenAll(pubTask, clearTask);
        Assert.Equal(["publish-1", "clear-0"], events);
    }

    [Fact]
    public async Task PerformanceQualificationMultiModuleWorkload()
    {
        string dir = Path.Combine(_root.FullName, "perf");
        var imports = new StringBuilder();
        var sum = new StringBuilder("0");
        for (int i = 0; i < 10; i++)
        {
            Write($"perf/m{i}.vyr", $$"""
                export class Mod{{i}} {
                    public function compute(a: i32, b: i32): i32 {
                        return a + b + {{i}};
                    }
                }
                """);
            imports.AppendLine($"import {{ Mod{i} }} from \"Perf/m{i}.vyr\";");
            sum.Append($" + Mod{i}.compute(x, {i})");
        }
        string mainText = $$"""
            {{imports}}
            class[static] Main {
                public function run(x: i32): i32 {
                    return {{sum}};
                }
            }
            """;
        string mainPath = Write("perf/main.vyr", mainText);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("perf", new CompilationConfiguration
        {
            Sources = [mainPath],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Perf"] = dir },
            Output = OutputKind.Check,
        });

        var sw = Stopwatch.StartNew();
        var initial = await ws.AnalyzeProjectAsync(project.Id, CT);
        long initialMs = sw.ElapsedMilliseconds;
        Assert.NotNull(initial.Semantics.Model);

        // Edit re-analysis latency.
        ws.OpenOrUpdateDocument(mainPath, Snap(mainText + "\n", mainPath));
        sw.Restart();
        var afterEdit = await ws.AnalyzeProjectAsync(project.Id, CT);
        long editMs = sw.ElapsedMilliseconds;

        // Completion, signature help and semantic token latency.
        int callPos = mainText.IndexOf("compute(x,", StringComparison.Ordinal) + 8;
        sw.Restart();
        var comp = IntelliSenseProvider.GetCompletions(afterEdit, mainPath, callPos);
        long compMs = sw.ElapsedMilliseconds;
        Assert.NotEmpty(comp.Items);

        sw.Restart();
        _ = IntelliSenseProvider.GetSignatureHelp(afterEdit, mainPath, callPos);
        long sigMs = sw.ElapsedMilliseconds;

        sw.Restart();
        var tokens = NavigationProvider.GetSemanticTokensFull(afterEdit, mainPath);
        long tokMs = sw.ElapsedMilliseconds;
        Assert.NotEmpty(tokens.Data);

        long workingSetMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Perf (11 modules): initial={initialMs}ms edit={editMs}ms completion={compMs}ms sigHelp={sigMs}ms semTokens={tokMs}ms wss={workingSetMb}MB");

        Assert.True(initialMs < 10_000, $"Initial analysis too slow: {initialMs}ms");
        Assert.True(editMs < 10_000, $"Edit re-analysis too slow: {editMs}ms");
        Assert.True(compMs < 2_000, $"Completion too slow: {compMs}ms");
        Assert.True(tokMs < 2_000, $"Semantic tokens too slow: {tokMs}ms");
    }

    public void Dispose()
    {
        if (_root.Exists)
            _root.Delete(true);
    }
}
