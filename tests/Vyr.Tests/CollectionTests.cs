// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Semantics;
using Xunit;

namespace Vyr.Tests;

public sealed class CollectionTests
{
    [Fact]
    public void ConstructedRepresentationsAndConstantIndexing()
    {
        // §6.1.1–2, §6.2.1–2; CV-05, CV-06 and CV-51.
        var result = SemanticTests.Bind("""
            const Extent: u32 = 2;
            const Table: Array<u16>[Extent][3] = [[1, 2, 3], [4, 5, 6]];
            const Same: Array<Array<u16>[3]>[2] = Table;
            const Text: String[3] = "a\0\u{1F600}";
            const Longer: String[6] = Text;
            assert[static](Table.LENGTH == 2);
            assert[static](Table.SIZE == 12);
            assert[static](Table.ALIGNMENT == 2);
            assert[static](Table[1][2] == 6);
            assert[static](Text.LENGTH == 3);
            assert[static](Text.equals(Longer));
            assert[static](!Text.equals("a"));
            assert[static](Text[1] == "\0");
            assert[static](Longer.CAPACITY == 6);
            assert[static](Longer.SIZE == 28);
            assert[static]((view Slice<u32>).SIZE == 8);
            """);
        SemanticTests.Valid(result);
        var constants = result.Program.Constants.Where(symbol => symbol.Name is "Table" or "Same").ToArray();
        Assert.Same(constants[0].Value!.Value.Type, constants[1].Value!.Value.Type);
    }

    [Fact]
    public void ArrayRepresentationUsesEarlierNamedConstantsAcrossDeclarationCategories()
    {
        var result = SemanticTests.Bind("""
            const Rows: usize = 2;
            type Matrix {
                const Columns: usize = 3;
                values: Array<u16>[Rows][Matrix.Columns];
            }
            class[static] StorageTest {
                private const Length: usize = 4;
                private var data: Array<u32>[StorageTest.Length] = [1, 2, 3, 4];
                public function size(): usize { return StorageTest.data.SIZE; }
            }
            assert[static](Matrix.SIZE == 12);
            """);
        SemanticTests.Valid(result);
    }

    [Theory]
    [InlineData("var a: Array<u32>[2] = [1, 2]; var x: view Slice<u32> = view a; x = x;", "explicit")]
    [InlineData("var a: Array<u32>[2] = [1, 2]; var x: view Slice<u32> = view a; x.fill(0);", "mutable")]
    [InlineData("var a: Array<u32>[2] = [1, 2]; var x: view Slice<u32> = view a; discard writable x;", "permissions")]
    [InlineData("var a: Packed = { data: [1] }; var x: view Slice<u32> = view a.data[0..0];", "eligible")]
    [InlineData("var a: Packed = { data: [1] }; a.data.forEach((view x) {});", "binding mode")]
    [InlineData("var a: Array<u32>[2] = [1, 2]; while (true) { a.forEach((x) { break; }); }", "enclosing loop")]
    [InlineData("var a: Array<u32>[2] = [1, 2]; a.forEach((x) { return 0; });", "return void")]
    [InlineData("var a: String[2] = \"a\"; var b: String[3] = \"b\"; var c: String[3] = true ? a : b;", "Expected")]
    [InlineData("var a: Array<u32>[2] = [1, 2]; var x: view Slice<u32> = view a[2..1];", "statically invalid")]
    public void RejectsInvalidAccessAndIterationContracts(string body, string diagnostic)
    {
        var result = SemanticTests.Bind($$"""
            layout Packed { data: Array<u32>[1]; }
            class[static] Test { public function run(): void { {{body}} } }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("const X: Array<u32>[0] = [];", "positive")]
    [InlineData("const X: Array<u32>[4294967295] = [];", "exceeds")]
    [InlineData("const X: Array<u32>[2] = [0];", "exactly")]
    [InlineData("type T { field: view Slice<u32>; }", "cannot be stored")]
    [InlineData("type T { field: Array<T>[1]; }", "Cyclic")]
    [InlineData("layout T { field: Array<String[1]>[1]; }", "cannot contain")]
    [InlineData("const X: String[1] = \"aa\";", "capacity")]
    [InlineData("const X: Array<u32>[1] = [0]; const Y: u32 = X[4294967296 as u64];", "out of bounds")]
    [InlineData("const X: Array<u32>[1] = [0]; const Y: u32 = X[-1 as i64];", "out of bounds")]
    public void RejectsInvalidCollectionDeclarationsAndIndices(string source, string diagnostic)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }
}
