// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Xunit;

namespace Vyr.Tests;

public sealed class FailureTests
{
    // LANGUAGE §§4.1, 11.5.1; CV-49 ERR-08–11, ERR-13–14, ERR-27–28.
    [Fact]
    public void ErrorIdentifiersAndValuesUseNominalRepresentation()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            error Fault { Default, Busy = 100, Later, }
            error Other { Default }
            type Box { errorValue: Fault; }
            layout Packet { errorId: Fault.ID; }
            const Zero: Fault = Fault.Default();
            const Boxed: Box = { errorValue: Zero };
            const Many: Array<Fault>[2] = [Zero, Fault(Fault.Busy, 7)];
            assert[static](Boxed.errorValue == Fault(Fault.Default));
            assert[static](Many[1].data == 7);
            assert[static]((Fault.Later as u32) == 101);
            assert[static](Fault.ID.canCast(100) && !Fault.ID.canCast(99));
            assert[static](Fault.ID.SIZE == 4 && Fault.SIZE == 8 && Fault.ALIGNMENT == 4);
            """));
    }

    [Theory]
    [InlineData("error E {}", "")]
    [InlineData("error E { ID, id, data }", "reserved")]
    [InlineData("error E { First = 2, Next, Collision = 3 }", "Duplicate evaluated error identifier")]
    [InlineData("error E { Last = 4294967295, Overflow }", "exceeds u32")]
    [InlineData("error E { A } layout L { item: E; }", "layout")]
    [InlineData("error E { A } error F { A } const Result = E.A() == F.A();", "Expected")]
    [InlineData("error E { A } const Bad = E.A as u64;", "only to or from u32")]
    [InlineData("error E { A } const Bad = E.A(-1);", "")]
    [InlineData("error E { A } const Bad: E = { id: E.A, data: 0 };", "")]
    public void InvalidDeclarationsAndValuesAreDiagnosed(string source, string message)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
            diagnostic.Message.Contains(message, StringComparison.OrdinalIgnoreCase));
    }

    // LANGUAGE §§8.9, 10.7, 11.4–11.5; CV-11, CV-12, CV-49.
    [Theory]
    [InlineData("discard C.recover();", "requires a failed handler")]
    [InlineData("var answer: i32 = C.recover() failed {};", "must yield")]
    [InlineData("discard C.recover() failed { yield 1; };", "yield requires")]
    [InlineData("discard C.recover() failed (error) { error = Fault.Zero(); };", "mutable")]
    [InlineData("discard C.recover() failed (error) {}; discard error;", "error")]
    [InlineData("defer C.recover();", "requires a failed handler")]
    [InlineData("defer C.stop();", "defer requires")]
    [InlineData("fail Fault.Zero();", "enclosing failable contract")]
    [InlineData("var[voidable] f: Fault = void; discard addr f;", "resolving")]
    [InlineData("var[voidable] f: Fault = void; var e: Fault = f;", "Expected")]
    [InlineData("var invalid: Array<voidable Fault>[1] = [void];", "not eligible")]
    [InlineData("var absent = C.maybe();", "cannot infer")]
    public void InvalidOutcomesAndTransfersAreDiagnosed(string body, string message)
    {
        var result = SemanticTests.Bind($$"""
            error Fault { Zero }
            class[static] C {
                private function[voidable] maybe(): i32 { return void; }
                private function[failable: Fault] recover(): i32 { return 1; }
                private function stop(): never { while (true) {} }
                public function run(): void { {{body}} }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Message.Contains(message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void VoidableReferenceSlotsAndAnAddressableFailureBindingAreAccepted()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            error Fault { Zero }
            class Object {
                private var[voidable] current: Object = void;
                public function[voidable, get] item(): Object { return this.current; }
                public function[set] item(value: voidable Object): void { this.current = value; }
            }
            class[static] Use {
                private function[failable: Fault] call(): void { fail Fault.Zero(); }
                public function check(items: view Slice<voidable Object>, value: voidable Object): void {
                    var[voidable] first: Object = items[0];
                    var[voidable] array: Object = value;
                    var local = new Object();
                    local.item = void;
                    local.item = first;
                    array = local.item;
                    Use.call() failed (err) {
                        var viewError: view Fault = view err;
                        discard addr err;
                        discard (viewError).id;
                    };
                }
            }
            """));
    }

    [Fact]
    public void OverrideRequiresExactFailureIdentity()
    {
        var result = SemanticTests.Bind("""
            error A { Zero }
            error B { Zero }
            class[abstract] Base {
                public function[abstract, failable: A] read(): i32;
            }
            class Derived extends Base {
                public constructor() { super(); }
                public function[override, failable: B] read(): i32 { return 1; }
            }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("override", StringComparison.OrdinalIgnoreCase));
    }
}
