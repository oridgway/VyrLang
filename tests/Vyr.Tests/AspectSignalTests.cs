// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Xunit;

namespace Vyr.Tests;

public sealed class AspectSignalTests
{
    // LANGUAGE §12.1, CONFORMANCE CV-43 and CV-45.
    [Theory]
    [InlineData("aspect A { before(): u32 { yield 1; } }", "stateful before")]
    [InlineData("aspect A { before(): u32 { yield 1; } after(x: i32): void {} }", "match exactly")]
    [InlineData("aspect A { before(): u32 {} after(x: u32): void {} }", "reachable return")]
    [InlineData("aspect A { before(): void { return void; } }", "cannot return")]
    [InlineData("aspect A(n: u32) { before(): void { return void; } }", "cannot return")]
    [InlineData("aspect A(n: u32) { before(): void { Missing.call(); } }", "Missing")]
    [InlineData("aspect A(n: usize) { before(): void { var local: Array<u32>[n] = uninitialized; Missing.call(); } }", "Missing")]
    [InlineData("aspect A(n: u32) { before(): void { var n: u32 = 0; } }", "cannot shadow")]
    [InlineData("aspect A { before(): void { var x: u32 = 1 on Memory.static; } }", "Memory.static")]
    [InlineData("aspect A { before(): void {} } class[static] C { public function[aspect: [A, A]] run(): void {} }", "Duplicate aspect")]
    [InlineData("class[static] C { public function[aspect: []] stop(): never { while (true) {} } }", "cannot have aspects")]
    [InlineData("aspect A(n: usize) { before(): Array<u32>[n] { yield [1]; } after(x: Array<u32>[n]): void {} } class[static] C { public function[aspect: A(0)] run(): void {} }", "positive")]
    public void InvalidAspectContractsAreDiagnosed(string source, string diagnostic)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    // LANGUAGE §§9.2, 12.2, CONFORMANCE CV-48 and CV-56.
    [Theory]
    [InlineData("public signal[capacity: 0] event();", "", "positive constant")]
    [InlineData("public signal[static, capacity: 1] event();", "", "implicitly static")]
    [InlineData("public signal[capacity: 1] event();", "C.event.add(C.subscriber);", "requires a failed handler")]
    [InlineData("public signal[capacity: 1] event();", "var held = C.subscriber; C.event.add(held) failed {};", "direct compatible")]
    [InlineData("public signal[capacity: 1] event(value: u32);", "C.event.add(C.subscriber) failed {};", "direct compatible")]
    [InlineData("public signal[capacity: 1] event();", "defer C.event.clear();", "defer requires")]
    [InlineData("public signal[capacity: 1] event();", "discard C.event;", "")]
    [InlineData("public signal[capacity: 1] event();", "const Size: usize = C.event.capacity;", "constant")]
    public void InvalidSignalContractsAreDiagnosed(string member, string body, string diagnostic)
    {
        var result = SemanticTests.Bind($$"""
            class[static] C {
                {{member}}
                private function subscriber(): void {}
                public function run(): void { {{body}} }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SignalStorageIsInlineAndPublisherAuthorityIsLexical()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            class Base {
                public signal[capacity: 2] event();
            }
            class Derived extends Base {
                public constructor() { super(); }
                public var extra: u32 = 0;
            }
            assert[static](Base.OBJECT_ALIGNMENT == 4);
            assert[static](Derived.OBJECT_SIZE == Base.OBJECT_SIZE + 4);
            """));

        var result = SemanticTests.Bind("""
            class Base {
                public signal[capacity: 2] event();
            }
            class Derived extends Base {
                public constructor() { super(); }
                public function bad(): void { this.event.emit(); }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains("Only the declaring class", StringComparison.Ordinal));
    }
}
