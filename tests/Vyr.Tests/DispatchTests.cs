// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Semantics;
using Xunit;

namespace Vyr.Tests;

public sealed class DispatchTests
{
    [Fact]
    public void DerivedRepresentationKeepsTheBasePrefixAndSealedSlot()
    {
        // §§9.6–9.9; CV-31, CV-33 and CV-37.
        var result = SemanticTests.Bind("""
            class[final] Leaf extends Middle { public constructor() { super(); } }
            class Root {
                public var word: u32 = 1;
                public var tail: u8 = 2;
                public function compute(): u32 { return 3; }
            }
            class Middle extends Root {
                public var tag: u8 = 4;
                public constructor() { super(); }
                public function[override, final] compute(): u32 { return super.compute() + 1; }
            }
            assert[static](Root.OBJECT_SIZE == 12);
            assert[static](Middle.OBJECT_SIZE == 16);
            assert[static](Leaf.OBJECT_SIZE == 16);
            assert[static](Leaf.OBJECT_ALIGNMENT == 4);
            """);
        SemanticTests.Valid(result);
        Assert.Equal(4, result.Program.Types.Representation(result.Program.Classes[0].ReferenceType!).Size);
    }

    [Fact]
    public void CompatibleConditionalsAndInterfaceCollectionsRetainThinTypes()
    {
        // §§9.6, 9.8–9.9; CV-35 IF-V04, IF-V08–09 and IF-R01.
        var result = SemanticTests.Bind("""
            interface Value { function amount(): u32; }
            class Parent { public function amount(): u32 { return 3; } }
            class Child extends Parent implements Value { public constructor() { super(); } }
            class[final] Other implements Value { public function amount(): u32 { return 8; } }
            class[static] Test {
                public function run(flag: boolean): address {
                    var child = new Child();
                    var parent: Parent = child;
                    var inferred = flag ? child : parent;
                    var other = new Other();
                    var compatible: Value = flag ? other : child;
                    var cast = (flag ? child : other) as Value;
                    var values: Array<Value>[3] = [child, compatible, cast];
                    var slice: view Slice<Value> = view values;
                    return addr slice[0];
                }
            }
            assert[static](Value.SIZE == 4);
            assert[static](Other.OBJECT_SIZE == 4);
            """);
        SemanticTests.Valid(result);
    }

    [Fact]
    public void AbstractPropertyAccessorsCanBeImplementedIndependently()
    {
        var result = SemanticTests.Bind("""
            interface Access { function[get] value(): u32; function[set] value(input: u32): void; }
            class[abstract] Root implements Access {
                public function[get, abstract] value(): u32;
                public function[set, abstract] value(input: u32): void;
            }
            class[abstract] Middle extends Root {
                public constructor() { super(); }
                public function[get, override] value(): u32 { return 7; }
            }
            class[final] Leaf extends Middle {
                public constructor() { super(); }
                public function[set, override] value(input: u32): void {}
            }
            """);
        SemanticTests.Valid(result);
    }

    [Theory]
    [InlineData("class A extends B { public constructor() { super(); } } class B extends A { public constructor() { super(); } }", "Cyclic")]
    [InlineData("class A { public var[embedded] child: B; public constructor() { construct this.child(); } } class B extends A { public constructor() { super(); } }", "Cyclic")]
    [InlineData("class[final] A {} class B extends A { public constructor() { super(); } }", "base must")]
    [InlineData("class A {} class B extends A {}", "explicit constructor")]
    [InlineData("class A {} class B extends A { public constructor() { discard this; super(); } }", "base construction")]
    [InlineData("class A {} class B extends A { public constructor(b: boolean) { if (b) { return void; } super(); } }", "before super")]
    [InlineData("class A {} class B extends A { public constructor() { { super(); } } }", "outermost")]
    [InlineData("class A {} class B extends A { public constructor() { super(); super(); } }", "outermost")]
    [InlineData("class A { private constructor() {} } class B extends A { public constructor() { super(); } }", "private")]
    [InlineData("class A { private var x: u32 = 0; } class B extends A { public var x: u32 = 0; public constructor() { super(); } }", "hides")]
    [InlineData("class A { protected var x: u32 = 0; } class B extends A { public constructor() { super(); } public function f(a: B): u32 { return a.x; } }", "direct this")]
    [InlineData("class A { protected readonly var x: u32 = 0; } class B extends A { public constructor() { super(); this.x = 1; } }", "readonly")]
    [InlineData("class A { public function f(): u32 { return 0; } } class B extends A { public constructor() { super(); } public function f(): u32 { return 1; } }", "requires override")]
    [InlineData("class A { public function[final] f(): u32 { return 0; } } class B extends A { public constructor() { super(); } public function[override] f(): u32 { return 1; } }", "overridable")]
    [InlineData("class A { protected function f(x: u32): u32 { return x; } } class B extends A { public constructor() { super(); } public function[override] f(x: u32): u32 { return x; } }", "exact")]
    [InlineData("class A { public function f(x: u32): u32 { return x; } } class B extends A { public constructor() { super(); } public function[override] f(x: i32): u32 { return 0; } }", "exact")]
    [InlineData("class[abstract] A { public function[abstract] f(): void; } class B extends A { public constructor() { super(); } }", "must implement abstract")]
    [InlineData("class[abstract] A { public function[abstract] f(): void; } class B extends A { public constructor() { super(); } public function[override] f(): void { super.f(); } }", "concrete inherited")]
    [InlineData("class[abstract] A {} assert[static](A.OBJECT_SIZE == 4);", "complete object")]
    [InlineData("interface I { function f(): void; } interface J { function g(): void; } class A implements I { public function f(): void {} } class B extends A implements I, J { public constructor() { super(); } public function g(): void {} }", "already inherited")]
    [InlineData("interface I { function f(): void; } class[abstract] A implements I {}", "does not fulfil")]
    [InlineData("interface I { function[get] value(): u32; } class A implements I { public var value: u32 = 0; }", "does not fulfil")]
    [InlineData("interface I { function f(): void; } assert[static](I.OBJECT_ALIGNMENT == 4);", "complete object")]
    [InlineData("interface I { function f(): void; } class A { public function f(): void {} } class[static] Test { public function run(a: A): I { return a; } }", "Expected")]
    [InlineData("interface I { function f(): void; } class A implements I { public function f(): void {} } class[static] Test { public function run(a: I): A { return a as A; } }", "Conversion")]
    [InlineData("class A {} class B extends A { public constructor() { super(); } } class[static] Test { public function run(value: Array<B>[1]): Array<A>[1] { return value; } }", "Expected")]
    [InlineData("class A {} class B extends A { public constructor() { super(); } } class C extends A { public constructor() { super(); } } class[static] Test { public function run(b: B, c: C): void { var result = true ? b : c; } }", "explicit compatible")]
    [InlineData("class Hidden {} export class Visible extends Hidden { public constructor() { super(); } }", "private type")]
    [InlineData("class Hidden {} export interface Visible { function take(x: Hidden): void; }", "private type")]
    public void InvalidDispatchContractsAreDiagnosed(string source, string message)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(message, StringComparison.OrdinalIgnoreCase));
    }
}
