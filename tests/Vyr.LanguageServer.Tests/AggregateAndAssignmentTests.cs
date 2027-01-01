// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;
using Vyr.LanguageServer;
using Xunit;

namespace Vyr.LanguageServer.Tests;

/// <summary>
/// C-017 follow-up regression tests for type/layout member completion
/// (including writable/view bindings, nested and partial access),
/// local assignment semantic highlighting, and hover/definition/references
/// for aggregate fields.
/// </summary>
public sealed class AggregateAndAssignmentTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("vyr-c017-agg-");
    private static CancellationToken CT => TestContext.Current.CancellationToken;

    private string Write(string relative, string content)
    {
        string full = Path.Combine(_root.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static List<(int Line, int Col, int Len, string Type, int Modifiers, string Text)> DecodeTokens(
        AnalysisSnapshot snapshot, string path, string text)
    {
        var src = SourceText.Decode(System.Text.Encoding.UTF8.GetBytes(text), new SourceIdentity(path)).Source!;
        var tokens = NavigationProvider.GetSemanticTokensFull(snapshot, path);
        var result = new List<(int Line, int Col, int Len, string Type, int Modifiers, string Text)>();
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
            result.Add((line, col, len, NavigationProvider.TokenTypes[typeIdx], mods, text.Substring(offset, len)));
        }
        return result;
    }

    [Fact]
    public async Task LayoutWritableAndViewBindingsAndPartialMemberCompletionWork()
    {
        const string code = """
            const MPU_BASE: address = 0xE000ED90;

            layout MpuRegisters {
                readonly TYPE: u32;
                volatile RNR: u32;
                volatile RASR: u32;
            }

            class[static] Setup {
                public function configure(count: u32): void {
                    var mpu: writable MpuRegisters = writable MpuRegisters at MPU_BASE;
                    var ro: view MpuRegisters = view MpuRegisters at MPU_BASE;
                    var index: u32 = 0;
                    while (index < count) {
                        mpu.RNR = index;
                        mpu.RASR = 0;
                        index = index + 1;
                    }
                    discard ro.TYPE;
                    mpu.
                }
            }
            """;
        string path = Write("layout/main.vyr", code);
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        var snapshot = await ws.AnalyzeProjectAsync(path, CT);
        Assert.NotNull(snapshot.Semantics.Model);

        // 1. Incomplete `mpu.` on writable binding yields all layout fields.
        int incompleteDot = code.IndexOf("mpu.\n", StringComparison.Ordinal) + 4;
        var writableComp = IntelliSenseProvider.GetCompletions(snapshot, path, incompleteDot, ".");
        Assert.Contains(writableComp.Items, i => i.Label == "TYPE");
        Assert.Contains(writableComp.Items, i => i.Label == "RNR");
        Assert.Contains(writableComp.Items, i => i.Label == "RASR");

        // 2. Partial member name `mpu.RN` still resolves layout fields.
        int partialOff = code.IndexOf("mpu.RNR", StringComparison.Ordinal) + 6;
        var partialComp = IntelliSenseProvider.GetCompletions(snapshot, path, partialOff);
        Assert.Contains(partialComp.Items, i => i.Label == "RNR");
        Assert.Contains(partialComp.Items, i => i.Label == "RASR");

        // 3. View binding `ro.TYPE` yields all layout fields.
        int viewOff = code.IndexOf("ro.TYPE", StringComparison.Ordinal) + 3;
        var viewComp = IntelliSenseProvider.GetCompletions(snapshot, path, viewOff, ".");
        Assert.Contains(viewComp.Items, i => i.Label == "TYPE");
        Assert.Contains(viewComp.Items, i => i.Label == "RNR");

        // 4. Semantic tokens survive the incomplete `mpu.` and cover BOTH sides of `index = index + 1;`.
        var decoded = DecodeTokens(snapshot, path, code);
        Assert.Contains(decoded, t => t.Text == "index" && t.Line == 12 && t.Type == "variable" && (t.Modifiers & 1) != 0);
        Assert.Equal(2, decoded.Count(t => t.Text == "index" && t.Line == 16 && t.Type == "variable"));
        Assert.Contains(decoded, t => t.Text == "RNR" && t.Line == 14 && t.Type == "variable");
        Assert.Contains(decoded, t => t.Text == "RASR" && t.Line == 15 && t.Type == "variable");
        Assert.Contains(decoded, t => t.Text == "TYPE" && t.Line == 18 && t.Type == "variable" && (t.Modifiers & 2) != 0);

        // 5. Hover, definition and references for layout fields (`RNR` and `TYPE`).
        int rnrUse = code.IndexOf("mpu.RNR", StringComparison.Ordinal) + 5;
        var rnrHover = NavigationProvider.GetHover(snapshot, path, rnrUse);
        Assert.NotNull(rnrHover);
        Assert.Contains("volatile", rnrHover!.Contents.Value);
        Assert.Contains("RNR: u32", rnrHover.Contents.Value);

        var rnrDef = NavigationProvider.GetDefinition(snapshot, path, rnrUse);
        Assert.NotNull(rnrDef);
        Assert.Equal(4, rnrDef!.Range.Start.Line);
        Assert.Equal(13, rnrDef.Range.Start.Character);
        Assert.Equal(16, rnrDef.Range.End.Character);

        var rnrRefs = NavigationProvider.GetReferences(snapshot, path, rnrUse, includeDeclaration: true);
        Assert.Equal(2, rnrRefs.Count);

        int typeUse = code.IndexOf("ro.TYPE", StringComparison.Ordinal) + 4;
        var typeHover = NavigationProvider.GetHover(snapshot, path, typeUse);
        Assert.NotNull(typeHover);
        Assert.Contains("readonly", typeHover!.Contents.Value);
        Assert.Contains("TYPE: u32", typeHover.Contents.Value);
    }

    [Fact]
    public async Task OrdinaryTypeAndNestedMemberCompletionPreserveNominalIdentity()
    {
        const string code = """
            type Inner {
                x: i32;
                y: i32;
            }

            type Outer {
                inner: Inner;
                tag: u32;
            }

            class[static] Demo {
                public function use(o: Outer): i32 {
                    return o.inner.x + o.inner.y;
                }
            }
            """;
        string path = Write("nested/main.vyr", code);
        var ws = new CompilerWorkspace();
        ws.AddStandaloneDocument(path);
        var snapshot = await ws.AnalyzeProjectAsync(path, CT);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Semantics.Diagnostics.Select(d => d.Message)));

        // Outer member completion
        int outerOff = code.IndexOf("o.inner.x", StringComparison.Ordinal) + 2;
        var outerComp = IntelliSenseProvider.GetCompletions(snapshot, path, outerOff, ".");
        Assert.Contains(outerComp.Items, i => i.Label == "inner");
        Assert.Contains(outerComp.Items, i => i.Label == "tag");
        Assert.DoesNotContain(outerComp.Items, i => i.Label == "x");

        // Nested inner member completion
        int innerOff = code.IndexOf("o.inner.x", StringComparison.Ordinal) + 8;
        var innerComp = IntelliSenseProvider.GetCompletions(snapshot, path, innerOff, ".");
        Assert.Contains(innerComp.Items, i => i.Label == "x");
        Assert.Contains(innerComp.Items, i => i.Label == "y");
        Assert.DoesNotContain(innerComp.Items, i => i.Label == "tag");
    }

    public void Dispose()
    {
        if (_root.Exists)
            _root.Delete(true);
    }
}
