// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Targets;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed class ModuleTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vyr-modules-");
    private string Root => At("app");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    public static bool Linux => OperatingSystem.IsLinux();

    [Fact]
    public void ManifestRegistersExplicitCaseSensitiveLogicalRoots()
    {
        Write("app/core/a.vyr", "");
        var path = Write("vyr.config.json", """
            {"sources":["app/core/a.vyr"], "sourceRoots":{"class":"app", "Core":"app/core"}}
            """);
        var result = ProjectConfiguration.Load(path);
        Assert.Null(result.Diagnostic);
        var configuration = Assert.IsType<CompilationConfiguration>(result.Configuration);
        Assert.Equal(Root, configuration.SourceRoots["class"]);
        Assert.Equal(At("app/core"), configuration.SourceRoots["Core"]);
        Assert.Equal(At("app/core/a.vyr"), Assert.Single(configuration.Sources));
        var resolver = new ModulePathResolver(configuration.SourceRoots);
        Assert.Equal(resolver.ResolveImport("class/core/a.vyr"), resolver.ResolveImport("Core/a.vyr"));
    }

    [Theory]
    [InlineData("""{"sourceRoots":{"App":"app","App":"app"}}""")]
    [InlineData("""{"sourceRoots":{"9root":"app"}}""")]
    [InlineData("""{"sourceRoots":{"App":"missing"}}""")]
    [InlineData("""{"sourceRoots":{"App":"app/not-directory.vyr"}}""")]
    [InlineData("""{"sourceRoots":{"App":null}}""")]
    public void RejectsMalformedDuplicateOrInvalidRootConfiguration(string json)
    {
        Write("app/not-directory.vyr", "");
        var result = ProjectConfiguration.Load(Write("vyr.config.json", json));
        Assert.Null(result.Configuration);
        Assert.Equal("VYR1001", result.Diagnostic?.Code);
    }

    [Theory]
    [InlineData("app/Dir/File.vyr")]
    [InlineData("App/dir/File.vyr")]
    [InlineData("App/Dir/file.vyr")]
    [InlineData("App/Dir/File.VYR")]
    [InlineData("App/Dir/File")]
    [InlineData("App/Dir")]
    [InlineData("App/Dir.vyr")]
    [InlineData("App/Dir/File.vyr/")]
    [InlineData("App//Dir/File.vyr")]
    [InlineData("App/./Dir/File.vyr")]
    [InlineData("App/Other/../Dir/File.vyr")]
    [InlineData("App\\Dir\\File.vyr")]
    [InlineData("App/$NAME.vyr")]
    [InlineData("App/${NAME}.vyr")]
    [InlineData("App/%NAME%.vyr")]
    [InlineData("App/*.vyr")]
    [InlineData("App/[F]ile.vyr")]
    [InlineData("Core/Dir/File.vyr")]
    [InlineData("./Dir/File.vyr")]
    [InlineData("/App/Dir/File.vyr")]
    [InlineData("https://App/Dir/File.vyr")]
    [InlineData("App/C:/Dir/File.vyr")]
    public void DecodedPathRestrictionsHaveNoFallback(string path)
    {
        Write("app/Dir/File.vyr", "");
        Directory.CreateDirectory(At("app/Dir.vyr"));
        var resolver = new ModulePathResolver(Roots());
        Assert.Equal(At("app/Dir/File.vyr"), resolver.ResolveImport("App/Dir/File.vyr"));
        Assert.ThrowsAny<Exception>(() => resolver.ResolveImport(path));
    }

    [Fact]
    public void ValidatesDecodedPathAndReportsImportLiteralSpan()
    {
        Write("app/data.vyr", "export const X = true;");
        var entry = Write("app/main.vyr", """import { X } from "App/./data.vyr";""");
        var graph = ModuleGraph.Discover([entry], Roots(), Cancellation);
        var error = Assert.Single(graph.Diagnostics);
        Assert.Equal(entry, error.Identity.Path);
        Assert.Equal(""" "App/./data.vyr" """.Trim(), error.Location!.Value.Source.Slice(error.Location.Value.Span).ToString());
        Assert.Single(graph.Modules);
    }

    [Fact(Skip = "Linux filesystem link regression.", SkipUnless = nameof(Linux))]
    public async Task CanonicalIdentityUsesPathRatherThanInodeOrContent()
    {
        var original = Write("app/nested/value.vyr", "export class[static] StorageType { public var field: i32 = 1; }");
        var copied = Write("app/nested/copied.vyr", File.ReadAllText(original));
        var hardLink = At("app/nested/hard.vyr");
        var link = await ToolProcess.RunAsync("/usr/bin/ln", [original, hardLink], Cancellation);
        Assert.True(link.Diagnostic is null, link.Diagnostic?.ToString());
        File.CreateSymbolicLink(At("app/link.vyr"), "nested/value.vyr");
        Directory.CreateSymbolicLink(At("app/dir"), "nested");

        var entry = Write("app/main.vyr", """
            import { StorageType as A } from "App/link.vyr";
            import { StorageType as B } from "App/dir/value.vyr";
            import { StorageType as C } from "Nested/value.vyr";
            import { StorageType as D } from "Nested/hard.vyr";
            import { StorageType as E } from "Nested/copied.vyr";
            class[static] Main {
                public function update(): i32 { A.field = 7; return B.field + C.field + D.field + E.field; }
            }
            """);
        var roots = Roots().Append(KeyValuePair.Create("Nested", At("app/nested")));
        var graph = ModuleGraph.Discover([entry, At("app/link.vyr")], roots, Cancellation);
        Assert.Empty(graph.Diagnostics);
        Assert.Equal(4, graph.Modules.Length);
        Assert.Equal(3, graph.Modules.SelectMany(module => module.Imports).Count(import => import.TargetPath == original));
        Assert.Contains(graph.Modules, module => module.CanonicalPath == hardLink);
        Assert.Contains(graph.Modules, module => module.CanonicalPath == copied);
        var semantics = SemanticAnalysis.Bind(graph, TargetProfile.Teensy41);
        SemanticTests.Valid(semantics);
        Assert.Equal(3, semantics.Program.Fields.Length);
        var method = Assert.Single(semantics.Program.Methods);
        var assignment = Assert.IsType<BoundAssign>(method.Body.Statements[0]);
        var sum = Assert.IsType<BoundReturn>(method.Body.Statements[1]).Value!;
        var reads = Reads(sum).ToArray();
        Assert.Same(assignment.Variable, reads[0]);
        Assert.Same(reads[0], reads[1]);
        Assert.NotSame(reads[1], reads[2]);
        Assert.NotSame(reads[2], reads[3]);

        static IEnumerable<VariableSymbol> Reads(BoundExpression expression) => expression switch
        {
            BoundBinary binary => Reads(binary.Left).Concat(Reads(binary.Right)),
            BoundRead read => [read.Variable],
            _ => [],
        };
    }

    [Fact(Skip = "Linux filesystem link regression.", SkipUnless = nameof(Linux))]
    public void RejectsBrokenCyclesAndEscapesBeforeReentry()
    {
        var file = Write("app/nested/value.vyr", "export const A = true;");
        var outside = Write("outside/other.vyr", "");
        File.CreateSymbolicLink(At("outside/back.vyr"), file);
        File.CreateSymbolicLink(At("app/reentry.vyr"), "../outside/back.vyr");
        File.CreateSymbolicLink(At("app/direct.vyr"), outside);
        File.CreateSymbolicLink(At("app/absolute-reentry.vyr"), Root + "/../app/nested/value.vyr");
        File.CreateSymbolicLink(At("app/broken.vyr"), "missing.vyr");
        File.CreateSymbolicLink(At("app/cycle-a.vyr"), "cycle-b.vyr");
        File.CreateSymbolicLink(At("app/cycle-b.vyr"), "cycle-a.vyr");
        Directory.CreateSymbolicLink(At("app/out"), At("outside"));
        File.CreateSymbolicLink(At("app/nested/in-root.vyr"), "../nested/value.vyr");
        File.CreateSymbolicLink(At("app/absolute.vyr"), Root + "/./nested/value.vyr");
        Directory.CreateSymbolicLink(At("app-alias"), Root);

        var resolver = new ModulePathResolver(Roots().Append(KeyValuePair.Create("Alias", At("app-alias"))));
        Assert.Equal(file, resolver.ResolveImport("App/nested/in-root.vyr"));
        Assert.Equal(file, resolver.ResolveImport("Alias/absolute.vyr"));
        foreach (var import in new[] { "App/reentry.vyr", "App/direct.vyr", "App/out/back.vyr", "App/absolute-reentry.vyr" })
            Assert.Contains("escapes", Assert.Throws<IOException>(() => resolver.ResolveImport(import)).Message);
        Assert.Contains("cycle", Assert.Throws<IOException>(() => resolver.ResolveImport("App/cycle-a.vyr")).Message);
        Assert.Throws<FileNotFoundException>(() => resolver.ResolveImport("App/broken.vyr"));
    }

    [Fact(Skip = "Linux filesystem link regression.", SkipUnless = nameof(Linux))]
    public void RejectsSelfImportThroughOverlappingRootsOrSymbolicAliases()
    {
        var selected = Write("app/nested/main.vyr", """
            import { X as A } from "App/alias.vyr";
            import { X as B } from "Nested/main.vyr";
            export const X = true;
            """);
        File.CreateSymbolicLink(At("app/alias.vyr"), selected);
        var graph = ModuleGraph.Discover([selected], Roots().Append(KeyValuePair.Create("Nested", At("app/nested"))), Cancellation);
        Assert.Single(graph.Modules);
        Assert.Equal(2, graph.Diagnostics.Length);
        Assert.All(graph.Diagnostics, diagnostic => Assert.Contains("import itself", diagnostic.Message));
    }

    [Fact]
    public void DisjointModulesMayHaveTheSameNamesAndIgnoreUnreachableFiles()
    {
        var a = Write("app/other.vyr", "class[static] Same { public function run(): i32 { return 1; } }");
        var b = Write("app/different.vyr", "class[static] Same { public function run(): i32 { return 2; } }");
        var empty = Write("app/empty.vyr", "");
        Write("app/unreachable.vyr", "invalid");
        var result = Bind([a, b, empty]);
        SemanticTests.Valid(result);
        Assert.Equal(3, result.Modules.Length);
        Assert.NotSame(result.Program.Methods[0].Symbol.Owner, result.Program.Methods[1].Symbol.Owner);
        string ir = Emit(result);
        Assert.Contains("@vyr.m0.Same.run", ir);
        Assert.Contains("@vyr.m2.Same.run", ir);
        Assert.Equal(ir, Emit(Bind([empty, b, a])));
    }

    [Fact]
    public void UnusedImportsDiscoverAndValidateAllReachableSources()
    {
        var main = Write("app/main.vyr", """
            import { Unused } from "App/data.vyr";
            const Value = true;
            """);
        Write("app/data.vyr", "export const Unused = true;");
        Write("app/other.vyr", "class {");
        SemanticTests.Valid(Bind([main]));
        var invalid = Write("app/data.vyr", "export const Unused: u8 = 256;");
        var result = Bind([main]);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Identity.Path == invalid &&
            diagnostic.Message.Contains("representable", StringComparison.Ordinal));

        File.WriteAllText(main, "import { Unused } from \"App/other.vyr\";");
        result = Bind([main]);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Identity.Path == At("app/other.vyr"));
    }

    [Theory]
    [InlineData("import { Hidden } from \"App/definitions.vyr\";", "does not export")]
    [InlineData("import { Missing } from \"App/definitions.vyr\";", "does not export")]
    [InlineData("import { Public as from, Public as from } from \"App/definitions.vyr\";", "Duplicate module binding")]
    [InlineData("import { Public as from } from \"App/definitions.vyr\"; const from = true;", "Duplicate module binding")]
    [InlineData("import { Public as i32 } from \"App/definitions.vyr\";", "protected")]
    [InlineData("import { Number as boolean } from \"App/definitions.vyr\";", "protected")]
    [InlineData("import { Public } from \"App/definitions.vyr\"; const X = Public.hidden;", "inaccessible")]
    [InlineData("import { Public } from \"App/definitions.vyr\"; class[static] X { public function f(): void { Public.p = 2; } }", "accessible setter")]
    [InlineData("import { Public as P } from \"App/definitions.vyr\"; class[static] X { public function f(): void { P = 2; } }", "mutable variable")]
    [InlineData("import { Public as P } from \"App/definitions.vyr\"; class[static] X { public function f(): void { P.fixed = 2; } }", "mutable static field")]
    [InlineData("import { Number as N } from \"App/definitions.vyr\"; class[static] X { public function f(): void { N = 2; } }", "mutable variable")]
    [InlineData("const X = Public.fixed;", "does not name")]
    [InlineData("import { Public } from \"App/definitions.vyr\"; export Public;", "Expected a module declaration")]
    public void ImportsPreserveVisibilityAndDoNotCreateMutableAliases(string input, string expected)
    {
        Write("app/definitions.vyr", """
            class[static] Hidden {}
            export const Number: i32 = 9;
            export class[static] Public {
                private const hidden = true;
                public readonly var fixed: i32 = 1;
                private function[set] p(value: i32): void {}
            }
            """);
        var entry = Write("app/entry.vyr", input);
        var result = Bind([entry]);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Identity.Path == entry &&
            diagnostic.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void LocalAliasIsContextualAndImportsCannotBecomeTransitive()
    {
        Write("app/c.vyr", "export const Public = true;");
        Write("app/b.vyr", """
            import { Public as from } from "App/c.vyr";
            export const ForwardedValue = from;
            """);
        var main = Write("app/a.vyr", """
            import { ForwardedValue as from } from "App/b.vyr";
            assert[static](from);
            """);
        SemanticTests.Valid(Bind([main]));
        File.WriteAllText(main, """import { from } from "App/b.vyr";""");
        Assert.Contains(Bind([main]).Diagnostics, diagnostic => diagnostic.Message.Contains("does not export", StringComparison.Ordinal));
    }

    [Fact]
    public void CircularImportsPermitMethodsButRejectConstantCyclesInSkippedBranches()
    {
        var a = Write("app/a.vyr", """
            import { B, Later } from "App/b.vyr";
            export const Start: i32 = Later + 1;
            export class[static] A {
                public function even(n: i32): boolean { if (n == 0) { return true; } return B.odd(n-1); }
            }
            """);
        var b = Write("app/b.vyr", """
            import { A } from "App/a.vyr";
            export const Later: i32 = 3;
            export class[static] B {
                public function odd(n: i32): boolean { if (n == 0) { return false; } return A.even(n-1); }
            }
            """);
        var result = Bind([a]);
        SemanticTests.Valid(result);
        Assert.Equal(4UL, result.Program.Constants.Single(symbol => symbol.Name == "Start").Value!.Value.Bits);
        Assert.Equal(Emit(result), Emit(Bind([b, a])));

        File.WriteAllText(a, """import { B } from "App/b.vyr"; export const A = true || B;""");
        File.WriteAllText(b, """import { A } from "App/a.vyr"; export const B = false && A;""");
        foreach (var roots in new[] { new[] { a }, new[] { b } })
        {
            var cyclic = Bind(roots);
            Assert.False(cyclic.Success);
            var diagnostics = cyclic.Diagnostics.Where(diagnostic => diagnostic.Code == "VYR2502").ToArray();
            Assert.Equal(new[] { a, b }, diagnostics.Select(diagnostic => diagnostic.Identity.Path));
            Assert.All(diagnostics, diagnostic => Assert.NotNull(diagnostic.Location));
        }
    }

    [Fact]
    public void LaterConstantInSameModuleRemainsInvalidEvenWithTopologicalOrdering()
    {
        var a = Write("app/a.vyr", "const Earlier: i32 = Later; const Later: i32 = 3;");
        Assert.Contains(Bind([a]).Diagnostics, diagnostic => diagnostic.Message.Contains("before this initializer", StringComparison.Ordinal));
    }

    [Fact]
    public void EntryAndPanicAreCountedPerCanonicalDeclaration()
    {
        Write("app/core/handlers.vyr", """
            export class[static] Handlers {
                public function[entry] run(): i32 { return 0; }
                private function[panic] halt(info: PanicInfo): never { while (true) {} }
            }
            """);
        var entry = Write("app/main.vyr", """
            import { Handlers as One } from "App/core/handlers.vyr";
            import { Handlers as Two } from "Core/handlers.vyr";
            """);
        var roots = Roots().Append(KeyValuePair.Create("Core", At("app/core")));
        var good = SemanticAnalysis.Bind(ModuleGraph.Discover([entry], roots, Cancellation), TargetProfile.Teensy41, executable: true);
        SemanticTests.Valid(good);
        Assert.Equal(2, good.Program.Methods.Length);
        var duplicate = Write("app/core/duplicate.vyr", File.ReadAllText(At("app/core/handlers.vyr")));
        var bad = SemanticAnalysis.Bind(ModuleGraph.Discover([entry, duplicate], roots, Cancellation), TargetProfile.Teensy41, executable: true);
        Assert.Contains(bad.Diagnostics, diagnostic => diagnostic.Message == "Duplicate application entry.");
        Assert.Contains(bad.Diagnostics, diagnostic => diagnostic.Message == "Duplicate panic handler.");
    }

    [Fact]
    public void ImportAndRootRegistrationOrderDoNotChangeBindingOrIr()
    {
        Write("app/first.vyr", "export const A: i32 = 3;");
        Write("app/second.vyr", "export const B: i32 = 4;");
        const string first = "import { A as P } from \"App/first.vyr\";\n";
        const string second = "import { B as Q } from \"Other/second.vyr\";\n";
        const string body = "class[static] C { public function sum(): i32 { return P + Q; } }";
        var main = Write("app/main.vyr", first + second + body);
        var roots = Roots().Append(KeyValuePair.Create("Other", Root)).ToArray();
        var baseline = SemanticAnalysis.Bind(ModuleGraph.Discover([main], roots, Cancellation), TargetProfile.Teensy41);
        SemanticTests.Valid(baseline);
        File.WriteAllText(main, second + first + body);
        var reordered = SemanticAnalysis.Bind(ModuleGraph.Discover([main], roots.Reverse(), Cancellation), TargetProfile.Teensy41);
        SemanticTests.Valid(reordered);
        Assert.Equal(Emit(baseline), Emit(reordered));
    }

    [Fact]
    public void CrossModuleInlineRecursionIsAnError()
    {
        var a = Write("app/a.vyr", """
            import { B } from "App/b.vyr";
            export class[static] A { public function[inline] f(): void { B.g(); } }
            """);
        Write("app/b.vyr", """
            import { A } from "App/a.vyr";
            export class[static] B { public function g(): void { A.f(); } }
            """);
        var result = Bind([a]);
        Assert.Contains(result.Diagnostics, error => error.Identity.Path == a &&
            error.Message.Contains("recursive cycle", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BadImportDoesNotReachTheNativeToolchain()
    {
        var main = Write("app/main.vyr", """
            import { X } from "Core/x.vyr";
            """);
        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Sources = [main],
            LlvmDirectory = At("missing-llvm"),
        });
        var result = await driver.BuildProjectAsync(Cancellation);
        Assert.False(result.Success);
        Assert.Null(result.Lowered);
        Assert.Null(result.Native);
        Assert.Contains(result.Semantics.Diagnostics, error => error.Message.Contains("Unknown logical source root", StringComparison.Ordinal));
    }

    private SemanticResult Bind(string[] sources) => SemanticAnalysis.Bind(ModuleGraph.Discover(sources, Roots(), Cancellation), TargetProfile.Teensy41);
    private static string Emit(SemanticResult result) => LlvmEmission.Emit(SemanticLowering.Lower(result));
    private IEnumerable<KeyValuePair<string, string>> Roots() => [KeyValuePair.Create("App", Root)];
    private string At(string path) => Path.Combine(_directory.FullName, path);

    private string Write(string path, string contents)
    {
        string target = At(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, contents);
        return target;
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
