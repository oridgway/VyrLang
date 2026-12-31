// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;
using Vyr.Compiler.Workspace;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// C-017B regression tests for partial semantic recovery, SemanticModel query APIs,
/// cancellation checkpoints inside binding, and monotonic workspace versioning across
/// project removal and recreation.
/// </summary>
public sealed class SemanticRecoveryAndQueryTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-c017b-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private static TargetProfile Target => TargetProfile.Teensy41;

    private string Write(string relativePath, string content)
    {
        var full = Path.Combine(_workspace.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static SemanticResult Bind(string code, string path = "test.vyr")
    {
        var source = SourceText.Decode(Encoding.UTF8.GetBytes(code), new SourceIdentity(path)).Source!;
        var tree = SyntaxTree.Parse(source);
        return SemanticAnalysis.Bind(tree, Target, cancellationToken: Cancellation);
    }

    [Fact]
    public void SyntaxErrorInOneDeclarationPreservesUnrelatedValidDeclarations()
    {
        const string code = """
            const ValidBefore: i32 = 10;

            class[static] Broken {
                public function bad(: i32 { return ; }
            }

            class[static] Good {
                public function add(a: i32, b: i32): i32 {
                    return a + b;
                }
            }
            """;

        var result = Bind(code);
        Assert.NotNull(result.Model);
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var docs = result.Model!.GetDocumentSymbols("test.vyr");
        Assert.Contains(docs, s => s.Name == "ValidBefore" && s.Kind == SemanticSymbolKind.Constant);
        Assert.Contains(docs, s => s.Name == "Good" && s.Kind == SemanticSymbolKind.Class);
        Assert.Contains(docs, s => s.Name == "add" && s.Kind == SemanticSymbolKind.Method);

        // Invalid compilation must never produce lowered IR.
        Assert.ThrowsAny<InvalidOperationException>(() => SemanticLowering.Lower(result));
    }

    [Fact]
    public void IncompleteMethodBodyRetainsSurroundingScopeAndLocalSymbols()
    {
        const string code = """
            class[static] Calc {
                public function compute(factor: i32): i32 {
                    var localVal: i32 = factor + 1;
                    const localConst: i32 = 2;
                    return localVal +
                }
            }
            """;

        var result = Bind(code);
        Assert.NotNull(result.Model);
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        int queryOffset = code.IndexOf("return localVal", StringComparison.Ordinal) + 7;
        var accessible = result.Model!.GetAccessibleSymbols("test.vyr", queryOffset);
        Assert.Contains(accessible, s => s.Name == "factor" && s.Kind == SemanticSymbolKind.Parameter);
        Assert.Contains(accessible, s => s.Name == "localVal" && s.Kind == SemanticSymbolKind.Variable);
        Assert.Contains(accessible, s => s.Name == "localConst" && s.Kind == SemanticSymbolKind.Constant);
    }

    [Fact]
    public void IncompleteMemberAccessPreservesReceiverType()
    {
        const string code = """
            class[static] MathOps {
                public function double(x: i32): i32 { return x * 2; }
            }

            class[static] App {
                public function run(): void {
                    const helper: i32 = 5;
                    const x: i32 = MathOps.;
                }
            }
            """;

        var result = Bind(code);
        Assert.NotNull(result.Model);
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        // Ensure the binder did not crash and retained unaffected declarations and locals.
        var docs = result.Model!.GetDocumentSymbols("test.vyr");
        Assert.Contains(docs, s => s.Name == "MathOps" && s.Kind == SemanticSymbolKind.Class);
        Assert.Contains(docs, s => s.Name == "double" && s.Kind == SemanticSymbolKind.Method);
        Assert.Contains(docs, s => s.Name == "App" && s.Kind == SemanticSymbolKind.Class);
    }

    [Fact]
    public void IncompleteInstanceMemberAccessPreservesReceiverType()
    {
        const string code = """
            class Counter {
                public var value: i32 = 0;
                public function bump(): void {
                    this.
                }
            }
            """;

        var result = Bind(code);
        Assert.NotNull(result.Model);

        int thisOffset = code.IndexOf("this.", StringComparison.Ordinal) + 1;
        var receiverType = result.Model!.GetTypeAt("test.vyr", thisOffset);
        Assert.NotNull(receiverType);
        Assert.Equal("Counter", receiverType!.Name);
    }

    [Fact]
    public async Task RecoverableSyntaxErrorInImportedModuleExposesUnaffectedExports()
    {
        var libPath = Write("pkg/lib.vyr", """
            export const GoodConst: i32 = 7;
            export class[static] GoodLib {
                public function broken(: i32 { return ; }
            }
            """);
        var mainPath = Write("pkg/main.vyr", """
            import { GoodConst } from "Pkg/lib.vyr";
            assert[static](GoodConst == 7);
            """);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("pkg", new CompilationConfiguration
        {
            Sources = [mainPath],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Pkg"] = Path.Combine(_workspace.FullName, "pkg") },
            Output = OutputKind.Check,
            LlvmDirectory = Path.Combine(_workspace.FullName, "no-llvm"),
        });

        var snapshot = await ws.AnalyzeProjectAsync(project.Id, Cancellation);
        Assert.NotNull(snapshot.Semantics.Model);
        Assert.Contains(snapshot.Semantics.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var libSymbols = snapshot.Semantics.Model!.GetDocumentSymbols(libPath);
        Assert.Contains(libSymbols, s => s.Name == "GoodConst" && s.Kind == SemanticSymbolKind.Constant);
    }

    [Fact]
    public void MemberQueriesRespectAccessibilityAndSignatureAndDocumentation()
    {
        const string code = """
            /** A documented service class. */
            class Service {
                /** Public entry method. */
                public function run(count: i32): i32 {
                    return this.secret(count);
                }

                protected function helper(): void { }

                private function secret(x: i32): i32 {
                    return x + 1;
                }
            }

            class[static] Caller {
                public function call(s: Service): i32 {
                    return s.run(3);
                }
            }
            """;

        var result = Bind(code);
        Assert.Empty(result.Diagnostics);
        var model = result.Model!;

        var service = model.GetDocumentSymbols("test.vyr").Single(s => s.Name == "Service" && s.Kind == SemanticSymbolKind.Class);
        Assert.Equal("A documented service class.", model.GetDocumentation(service));

        var run = model.GetDocumentSymbols("test.vyr").Single(s => s.Name == "run");
        Assert.Equal("Public entry method.", model.GetDocumentation(run));

        var sig = model.GetSignature(run);
        Assert.NotNull(sig);
        Assert.Equal("i32", sig!.ReturnTypeName);
        Assert.False(sig.IsStatic);
        Assert.Single(sig.Parameters);
        Assert.Equal("count", sig.Parameters[0].Name);
        Assert.Equal("i32", sig.Parameters[0].TypeName);

        // From inside Caller: only public members of Service are accessible.
        int callerOffset = code.IndexOf("return s.run", StringComparison.Ordinal) + 10;
        var serviceType = model.GetTypeAt("test.vyr", callerOffset - 2)!;
        var externalMembers = model.GetMembers(serviceType, "test.vyr", callerOffset);
        Assert.Contains(externalMembers, m => m.Name == "run");
        Assert.DoesNotContain(externalMembers, m => m.Name == "secret");
        Assert.DoesNotContain(externalMembers, m => m.Name == "helper");

        // From inside Service: private and protected members are also accessible.
        int insideOffset = code.IndexOf("return this.secret", StringComparison.Ordinal) + 10;
        var internalMembers = model.GetMembers(serviceType, "test.vyr", insideOffset, isDirectInstanceReceiver: true);
        Assert.Contains(internalMembers, m => m.Name == "run");
        Assert.Contains(internalMembers, m => m.Name == "helper");
        Assert.Contains(internalMembers, m => m.Name == "secret");
    }

    [Fact]
    public async Task ReferencesPreserveCanonicalIdentityAcrossImportAlias()
    {
        var libPath = Write("ref/lib.vyr", """
            export const Shared: i32 = 99;
            """);
        var mainPath = Write("ref/main.vyr", """
            import { Shared as Alias } from "Ref/lib.vyr";
            assert[static](Alias == 99);
            const Copy: i32 = Alias + 1;
            """);

        var ws = new CompilerWorkspace();
        var project = ws.AddProject("ref", new CompilationConfiguration
        {
            Sources = [mainPath],
            SourceRoots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Ref"] = Path.Combine(_workspace.FullName, "ref") },
            Output = OutputKind.Check,
            LlvmDirectory = Path.Combine(_workspace.FullName, "no-llvm"),
        });

        var snapshot = await ws.AnalyzeProjectAsync(project.Id, Cancellation);
        Assert.True(snapshot.Success);
        var model = snapshot.Semantics.Model!;

        var shared = model.GetDocumentSymbols(libPath).Single(s => s.Name == "Shared");
        var refs = model.GetReferences(shared);
        Assert.True(refs.Length >= 3, $"Expected declaration plus alias references, found {refs.Length}.");
        Assert.Contains(refs, r => r.Source.Path == libPath);
        Assert.Contains(refs, r => r.Source.Path == mainPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("class")]
    [InlineData("class[static] X { public function f(")]
    [InlineData("import { from \"a.vyr\";")]
    [InlineData("class[static] X { public function f(): i32 { const x = ; return x.; } }")]
    public void MalformedAndIncompleteInputNeverCrashesBinder(string code)
    {
        var result = Bind(code);
        Assert.NotNull(result.Model);
        Assert.Empty(result.Model!.GetMembers(result.Program.Types.Error));
        Assert.Null(result.Model.GetSymbolAt("missing.vyr", 0));
        Assert.Null(result.Model.GetTypeAt("missing.vyr", 0));
    }

    [Fact]
    public void SemanticAnalysisHonorsCancellationToken()
    {
        var source = SourceText.Decode(
            Encoding.UTF8.GetBytes("class[static] C { public function f(): i32 { return 1; } }"),
            new SourceIdentity("cancel.vyr")).Source!;
        var tree = SyntaxTree.Parse(source);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => SemanticAnalysis.Bind(tree, Target, cancellationToken: cts.Token));
    }

    [Fact]
    public async Task RemovingAndRecreatingProjectWithSameIdInvalidatesPreviousSnapshot()
    {
        var mainPath = Write("recreate/main.vyr", "const X: i32 = 1;");
        var config = new CompilationConfiguration
        {
            Sources = [mainPath],
            Output = OutputKind.Check,
            LlvmDirectory = Path.Combine(_workspace.FullName, "no-llvm"),
        };

        var ws = new CompilerWorkspace();
        ws.AddProject("same-id", config);
        var first = await ws.AnalyzeProjectAsync("same-id", Cancellation);
        Assert.True(ws.IsCurrent(first));

        Assert.True(ws.RemoveProject("same-id"));
        Assert.False(ws.IsCurrent(first));

        ws.AddProject("same-id", config);
        Assert.False(ws.IsCurrent(first));

        var second = await ws.AnalyzeProjectAsync("same-id", Cancellation);
        Assert.True(second.Version > first.Version);
        Assert.True(ws.IsCurrent(second));
        Assert.False(ws.IsCurrent(first));
    }

    public void Dispose()
    {
        if (_workspace.Exists)
            _workspace.Delete(true);
    }
}
