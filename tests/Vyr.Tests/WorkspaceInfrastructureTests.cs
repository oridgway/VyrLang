// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// C-017A regression tests for source providers, multi-snapshot module discovery,
/// isolated workspace projects, analysis-only firmware checks, versioning and cancellation.
/// </summary>
public sealed class WorkspaceInfrastructureTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-c017a-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private string Write(string relativePath, string content)
    {
        var full = Path.Combine(_workspace.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static SourceText Snapshot(string text, string path) =>
        SourceText.Decode(Encoding.UTF8.GetBytes(text), new SourceIdentity(path)).Source!;

    [Fact]
    public async Task MultipleUnsavedSnapshotsOverrideDiskAndPropagateThroughImports()
    {
        var diskDep = Write("app/lib.vyr", "export const Value: i32 = 1;");
        var diskMain = Write("app/main.vyr", """
            import { Value } from "App/lib.vyr";
            assert[static](Value == 1);
            """);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("app", new CompilationConfiguration
        {
            Sources = [diskMain],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["App"] = Path.Combine(_workspace.FullName, "app") },
            Output = OutputKind.Check,
            LlvmDirectory = Path.Combine(_workspace.FullName, "no-llvm"),
        });

        // Disk-backed baseline succeeds.
        var baseline = await ws.AnalyzeProjectAsync(project.Id, Cancellation);
        Assert.True(baseline.Success);
        Assert.True(ws.IsCurrent(baseline));

        // Update both imported module and main in memory; main asserts the new unsaved value 42.
        ws.OpenOrUpdateDocument(diskDep, Snapshot("export const Value: i32 = 42;", diskDep));
        ws.OpenOrUpdateDocument(diskMain, Snapshot("""
            import { Value } from "App/lib.vyr";
            assert[static](Value == 42);
            """, diskMain));

        Assert.False(ws.IsCurrent(baseline));
        var updated = await ws.AnalyzeProjectAsync(project.Id, Cancellation);
        Assert.True(updated.Success);
        Assert.True(ws.IsCurrent(updated));
        Assert.True(updated.Version > baseline.Version);

        // Close imported snapshot -> falls back to disk (Value == 1), so assertion Value == 42 fails.
        Assert.True(ws.CloseDocument(diskDep));
        Assert.False(ws.IsCurrent(updated));
        var reverted = await ws.AnalyzeProjectAsync(project.Id, Cancellation);
        Assert.False(reverted.Success);
        Assert.Contains(reverted.Semantics.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task AnalysisOnlyRetainsFirmwareChecksWithoutRequiringLlvm()
    {
        var main = Write("fw/main.vyr", "class[static] C { public function helper(): i32 { return 1; } }");
        var cfgPath = Write("fw/vyr.config.json", """
            {
                "sources": ["main.vyr"],
                "output": "Firmware",
                "linkerScript": "missing.ld",
                "llvmDirectory": "no-llvm"
            }
            """);

        var ws = new CompilerWorkspace();
        var (project, diagnostic) = ws.AddProjectFromConfiguration(cfgPath);
        Assert.Null(diagnostic);
        Assert.NotNull(project);

        var result = await ws.AnalyzeProjectAsync(project!.Id, Cancellation);
        Assert.False(result.Success);
        Assert.Contains(result.Semantics.Diagnostics, d => d.Message.Contains("entry method", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Semantics.Diagnostics, d => d.Message.Contains("panic handler", StringComparison.OrdinalIgnoreCase));

        // Matches CompilationDriver.AnalyzeProjectAsync frontend diagnostics identically.
        var direct = await new CompilationDriver(project.Configuration).AnalyzeProjectAsync(cancellationToken: Cancellation);
        Assert.Equal(
            result.Semantics.Diagnostics.Select(d => d.Message),
            direct.Semantics.Diagnostics.Select(d => d.Message));
        Assert.Null(direct.Lowered);
        Assert.Null(direct.Native);
        _ = main;
    }

    [Fact]
    public async Task IndependentProjectsAndStandaloneDocumentsRemainIsolated()
    {
        var fileA = Write("projA/a.vyr", "export const X: u32 = 10; assert[static](X == 10);");
        var fileB = Write("projB/b.vyr", "export const X: u32 = 99; assert[static](X == 99);");
        var standalonePath = Path.Combine(_workspace.FullName, "unsaved_standalone.vyr");

        var ws = new CompilerWorkspace();
        var projA = ws.AddProject("A", new CompilationConfiguration { Sources = [fileA], Output = OutputKind.Check });
        var projB = ws.AddProject("B", new CompilationConfiguration { Sources = [fileB], Output = OutputKind.Check });
        var standalone = ws.AddStandaloneDocument(standalonePath);

        ws.OpenOrUpdateDocument(standalonePath, Snapshot("const Bad: u8 = 300;", standalonePath));

        var resA = await ws.AnalyzeProjectAsync(projA.Id, Cancellation);
        var resB = await ws.AnalyzeProjectAsync(projB.Id, Cancellation);
        var resS = await ws.AnalyzeProjectAsync(standalone.Id, Cancellation);

        Assert.True(resA.Success);
        Assert.True(resB.Success);
        Assert.False(resS.Success);
        Assert.Single(resA.Graph.Modules);
        Assert.Single(resB.Graph.Modules);
        Assert.Single(resS.Graph.Modules);

        Assert.True(ws.RemoveProject(standalone.Id));
        Assert.False(ws.IsCurrent(resS));
    }

    [Fact]
    public async Task CanonicalIdentityAndSelfImportRejectionArePreservedWithSnapshots()
    {
        var self = Write("canon/self.vyr", """
            import { X } from "Canon/self.vyr";
            export const X: i32 = 1;
            """);
        var ws = new CompilerWorkspace();
        var project = ws.AddProject("canon", new CompilationConfiguration
        {
            Sources = [self],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Canon"] = Path.Combine(_workspace.FullName, "canon") },
            Output = OutputKind.Check,
        });

        ws.OpenOrUpdateDocument(self, Snapshot("""
            import { X } from "Canon/self.vyr";
            export const X: i32 = 2;
            """, self));

        var result = await ws.AnalyzeProjectAsync(project.Id, Cancellation);
        Assert.False(result.Success);
        Assert.Contains(result.Graph.Diagnostics, d => d.Message.Contains("import itself", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CancelledAnalysisThrowsOperationCanceledException()
    {
        var file = Write("cancel/main.vyr", "const Ok: boolean = true;");
        var ws = new CompilerWorkspace();
        var project = ws.AddProject("cancel", new CompilationConfiguration { Sources = [file], Output = OutputKind.Check });

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ws.AnalyzeProjectAsync(project.Id, cts.Token));
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
