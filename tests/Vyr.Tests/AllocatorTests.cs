// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Semantics;
using Xunit;

namespace Vyr.Tests;

public sealed class AllocatorTests
{
    private const string Allocator = """
        allocator[static] Heap {
            private var[alignment: 8] buffer: Storage[64];
            public function[failable: AllocationError] allocate(size: usize, alignment: usize): address {
                if (size > Heap.buffer.SIZE) { fail AllocationError.OutOfMemory(size); }
                return addr Heap.buffer;
            }
            public function deallocate(location: address): void {}
        }
        class Item { public constructor() {} }
        """;

    [Fact]
    public void ErrorRepresentationAndNominalIdentifiers()
    {
        // §11.5 and CV-60.2. Error data participates in comparisons.
        var result = SemanticTests.Bind("""
            const Error: AllocationError = AllocationError.UnsupportedAlignment(8);
            const Other: AllocationError = AllocationError(AllocationError.Other);
            assert[static](Error.id == AllocationError.UnsupportedAlignment);
            assert[static](Error.data == 8);
            assert[static](Other.data == 0);
            assert[static](Error == AllocationError.UnsupportedAlignment(8));
            assert[static](Error != AllocationError.UnsupportedAlignment(4));
            assert[static](AllocationError.SIZE == 8);
            assert[static](AllocationError.ID.SIZE == 4);
            assert[static](AllocationError.ID.canCast(4));
            assert[static](!AllocationError.ID.canCast(5));
            """);
        SemanticTests.Valid(result);
    }

    [Fact]
    public void PersistentConstructionAndFixedRawRepresentations()
    {
        // §§10.2–10.4; CV-24 and CV-60.3.
        var result = SemanticTests.Bind("""
            class[final] Item {
                public var local: Storage[8];
                public constructor() {}
            }
            class[static] Test {
                public function run(): Item {
                    var[section: ".vyr.noinit.raw", alignment: 8] bytes: Storage[13] on Memory.static;
                    assert[static](bytes.SIZE == 13);
                    assert[static](bytes.ALIGNMENT == 8);
                    var ordinary: u32 = uninitialized on Memory.local;
                    discard addr ordinary;
                    return new[section: ".vyr.noinit.objects"] Item() on Memory.static;
                }
            }
            """);
        SemanticTests.Valid(result);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void AReturnInAFailureHandlerContributesToReachability()
    {
        var result = SemanticTests.Bind(Allocator + """
            class[static] Test {
                public function run(): u32 {
                    var value: u32 = 1 on Heap failed { return 7; };
                    Panic.raise("unexpected successful allocation");
                }
            }
            """);
        SemanticTests.Valid(result);
    }

    [Theory]
    [InlineData("var x: u32 = 1 on Item;", "static allocator")]
    [InlineData("var x = Heap.allocate(1, 1);", "failed handler")]
    [InlineData("var x: u32 = 1 on Heap;", "failed handler")]
    [InlineData("var x: u32 = 1 on Memory.local failed { return void; };", "cannot have a failed")]
    [InlineData("var x: Item = (new Item()) on Memory.static;", "standalone provider")]
    [InlineData("var x: Storage[0];", "positive")]
    [InlineData("var x: Storage[0] on Heap failed { return void; };", "positive")]
    [InlineData("var n: usize = 4; var x: Storage[n];", "compile-time integer")]
    [InlineData("var x: Storage[4]; discard x;", "not a value")]
    [InlineData("var x: Storage[4]; x = x;", "cannot be assigned")]
    [InlineData("var x: Storage[4]; discard x[0];", "collection")]
    [InlineData("var x: Storage[4]; var y = writable u32 at ((addr x) + 4);", "exceeds")]
    [InlineData("var x: u32 = 0; var[replace] y = writable u16 at (addr x);", "fully cover")]
    [InlineData("readonly var x: u32 = 0; var[replace] y = writable u32 at (addr x);", "fully cover")]
    [InlineData("var x: u32 = 0; var[replace] y = view u32 at (addr x);", "writable")]
    [InlineData("var x: u32 = 1 on Heap failed {};", "must yield a value or transfer")]
    [InlineData("var x = new Item() on Heap failed {};", "must yield a value or transfer")]
    [InlineData("discard Heap.allocate(1, 1) failed { yield 0; };", "yield requires")]
    [InlineData("release (new Item()) on Heap;", "eligible allocator-backed")]
    [InlineData("release (new Item() on Memory.static) on Heap;", "eligible allocator-backed")]
    [InlineData("var r: Storage[4]; release r on Heap;", "eligible allocator-backed")]
    [InlineData("var v: u32 = 0; var b = writable v; release b on Heap;", "eligible allocator-backed")]
    [InlineData("fail AllocationError.Other();", "enclosing allocation failure")]
    [InlineData("var r: Storage[4]; var first = writable u32 at (addr r); var second = writable f32 at (addr r);", "raw-backed")]
    [InlineData("var r: Storage[4]; var first = writable u32 at (addr r); var[replace] second = writable u16 at (addr r);", "partially covers")]
    public void InvalidStorageAndFailureOperationsAreDiagnosed(string body, string message)
    {
        var result = SemanticTests.Bind(Allocator + $$"""
            class[static] Test { public function test(): void { {{body}} } }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(message, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("class C { public constructor() { release this on Heap; } } allocator[static] Heap {}", "eligible allocator-backed")]
    [InlineData("allocator A {}", "requires public allocate")]
    [InlineData("allocator A { public function allocate(size: usize, alignment: usize): address { return 0; } public function deallocate(base: address): void {} }", "failable")]
    [InlineData("allocator[static] A { public function[failable: AllocationError] allocate(size: u32, alignment: usize): address { return 0; } public function deallocate(base: address): void {} }", "requires public allocate")]
    [InlineData("allocator[static] A { public function[failable: AllocationError] allocate(size: usize, alignment: usize): address { return 0; } private function deallocate(base: address): void {} }", "requires public deallocate")]
    public void AProviderRequiresExactMandatoryContracts(string text, string diagnostic)
    {
        var result = SemanticTests.Bind(text);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OrdinaryReleaseUsesTheObjectAddressThroughAReferenceConversion()
    {
        var result = SemanticTests.Bind(Allocator + """
            interface I { function f(): void; }
            class C implements I { public function f(): void {} }
            class[static] Test {
                public function run(): void {
                    var value = new C() on Heap failed { return void; };
                    release (value as I) on Heap;
                }
            }
            """);
        SemanticTests.Valid(result);
    }
}
