// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Semantics;
using Xunit;

namespace Vyr.Tests;

public sealed class StorageTests
{
    [Fact]
    public void AddressArithmeticAndRelocations()
    {
        // §§7.7, 13.1–13.3, 14.8 and CV-60.3.
        var result = SemanticTests.Bind("""
            const[extern: "external_value"] External: address;
            const Plus: address = External + 4;
            const ViaInteger: usize = Plus as usize;
            const RoundTrip: address = ViaInteger as address;
            const Back: isize = RoundTrip - External;
            const Plain: address = 7;
            const Difference: isize = Plain - 3;
            const Wrapped: address = Plain - (10 as usize);
            assert[static](Back == 4);
            assert[static](Difference == 4);
            assert[static]((Wrapped as usize) == 4294967293);
            """);
        SemanticTests.Valid(result);
        Assert.Equal("external_value", result.Program.Constants.Single(item => item.Name == "RoundTrip").Value!.Value.Address!.Symbol);
    }

    [Fact]
    public void RelocationsAreNotNumericalSwitchLabels()
    {
        var result = SemanticTests.Bind("""
            const[extern: "external_value"] External: address;
            class[static] Test {
                public function run(): void {
                    switch (0 as usize) {
                        case External as usize: {}
                    }
                }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains("fully evaluable constant", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("const C: u32 = 1; discard addr C;", "addressable")]
    [InlineData("readonly var a: u32 = 0; var p: writable u32 = writable a;", "permission")]
    [InlineData("var a: u32 = 0; readonly var p: view u32 = view a;", "readonly")]
    [InlineData("var a: f32 = 0.0; discard view u32 at (addr a);", "typed storage")]
    [InlineData("var a: Array<f32>[2] = [0.0, 0.0]; discard view u32 at ((addr a) + 4);", "typed storage")]
    [InlineData("var a: Array<u32>[2] = [0, 0]; discard view Slice<u32> at (addr a) length 3;", "typed storage")]
    [InlineData("var a: u32 = 0; discard view Slice<u32> at 3 length 1;", "invalid representation")]
    [InlineData("discard view Slice<u16> at 0xFFFFFFFE length 1;", "invalid representation")]
    [InlineData("discard view Slice<u8> at 0 length (4294967296 as u64);", "invalid representation")]
    [InlineData("if (false) { volatile var x: u64 = uninitialized; discard x; }", "volatile access width")]
    [InlineData("volatile var x: u64 = uninitialized; x = 1;", "volatile access width")]
    [InlineData("var x: V = uninitialized;", "volatile alignment")]
    [InlineData("var x: u16 = 0; var p: view volatile u16 = view x;", "Expected")]
    [InlineData("readonly volatile var a: u32 = 0; a = 1;", "mutable local")]
    [InlineData("var a: WithReadonly = { x: 1 }; var p = writable a; p = { x: 2 };", "readonly constituents")]
    [InlineData("var a: WithReadonly = { x: 1 }; discard writable u32 at (addr a.x);", "typed storage")]
    [InlineData("var[alignment: 2] value: u32 = 0;", "Placement alignment")]
    [InlineData("discard (view V at 1).register;", "statically misaligned")]
    [InlineData("volatile var a: Array<u32>[2] = [true, false];", "Expected")]
    public void RejectsKnownInvalidStorageOperations(string operation, string diagnostic)
    {
        var result = SemanticTests.Bind($$"""
            layout V { volatile register: u32; }
            type WithReadonly { readonly x: u32; }
            class[static] Test { public function run(): void { {{operation}} } }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GroupedMappingsAndStrongerStorageAlignmentPreserveTypeLayout()
    {
        var result = SemanticTests.Bind("""
            layout Device { volatile status: u32; }
            assert[static](Device.ALIGNMENT == 1);
            class[static] Test {
                private var values: Array<u32>[2] = [1, 2];
                private var alias: view Slice<u32> = view Slice<u32> at (addr Test.values) length 2;
                public function run(): u32 {
                    var[alignment: 8] local: Device = uninitialized;
                    (writable Device at (addr local)).status = 7;
                    var p: view volatile u32 = view volatile u32 at (addr local.status);
                    var ordinary: u32 = 0;
                    (writable u32 at (addr ordinary)) = p;
                    return ordinary + Test.alias[0];
                }
            }
            """);
        SemanticTests.Valid(result);
    }

    [Fact]
    public void EmptySlicesAndUnaccessedWideVolatileStorageAreAllowed()
    {
        var result = SemanticTests.Bind("""
            class[static] Test {
                public volatile var[section: ".vyr.noinit.test"] untouched: u64 = uninitialized;
                public function run(): usize {
                    var empty: view Slice<u32> = view Slice<u32> at 3 length 0;
                    volatile var word: u64 = uninitialized;
                    discard addr word;
                    return empty.LENGTH;
                }
            }
            """);
        SemanticTests.Valid(result);
        Assert.True(Assert.Single(result.Program.Fields).Uninitialized);
    }
}
