// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Modules;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Targets;
using Xunit;

namespace Vyr.Tests;

public sealed class ClassTests
{
    [Fact]
    public void RootRepresentationsUseThinReferencesAndCompleteStorage()
    {
        // §§9.1, 9.5, 9.9; CV-08, CV-26 and CV-60.
        var result = SemanticTests.Bind("""
            class Root { public var refs: Array<Root>[4] = uninitialized; }
            class[final] Leaf { public var data: u16 = 3; }
            class[final] Empty {}
            class[final] Composite {
                public var tag: u8 = 0;
                public var[embedded, alignment: 8] children: Array<Leaf>[3];
                public constructor() {
                    assert[static](this.children.SIZE == 6);
                    construct this.children();
                }
            }
            assert[static](Root.SIZE == 4);
            assert[static](Root.OBJECT_SIZE == 20);
            assert[static](Leaf.OBJECT_SIZE == 2);
            assert[static](Empty.OBJECT_SIZE == 1);
            assert[static](Composite.OBJECT_SIZE == 16);
            """);
        SemanticTests.Valid(result);
        Assert.Equal(new long[] { 20, 2, 1, 16 }, result.Program.Classes.Select(item => item.ObjectRepresentation!.Value.Size));
    }

    [Fact]
    public void ReadonlyConstructorAuthorityAndReadonlyReferenceSlots()
    {
        // §§9.1, 9.3–9.4; CV-09 and CV-25.
        var result = SemanticTests.Bind("""
            type Info { readonly value: u32; }
            class Item {
                public readonly var info: Info = uninitialized;
                public var value: u32 = 0;
                private constructor(start: u32) {
                    this.info.value = start;
                    this.info = { value: start + 1 };
                    return void;
                }
                public function[static] make(): void {
                    readonly var item = new Item(3);
                    item.value = 9;
                }
            }
            """);
        SemanticTests.Valid(result);
    }

    [Theory]
    [InlineData("class C { private var hidden: u32 = 0; public function f(other: C): u32 { return other.hidden; } }", "direct this")]
    [InlineData("class C { private var hidden: u32 = 0; public function f(): u32 { var other = this; return other.hidden; } }", "direct this")]
    [InlineData("class C { public readonly var value: u32 = 0; public function f(): void { this.value = 1; } }", "readonly")]
    [InlineData("class C { public readonly var value: u32 = 0; public constructor() { var other = this; other.value = 1; } }", "readonly")]
    [InlineData("class C { public constructor() {} public constructor(n: u32) {} }", "Duplicate constructor")]
    [InlineData("class[final] C { protected constructor() {} }", "protected constructor")]
    [InlineData("class C { public var[embedded] child: C; public constructor() { construct this.child(); } }", "Cyclic")]
    [InlineData("class Leaf {} class C { public var[embedded] field: Leaf; }", "outermost")]
    [InlineData("class Leaf {} class C { public var[embedded] field: Leaf; public constructor() { { construct this.field(); } } }", "outermost")]
    [InlineData("class Leaf {} class C { public var[embedded] field: Leaf; public constructor(b: boolean) { if (b) { return void; } construct this.field(); } }", "before all embedded")]
    [InlineData("class Leaf {} class C { public var[embedded] field: Leaf; public constructor() { discard this.field; construct this.field(); } }", "before its construct")]
    [InlineData("class Leaf {} class C { public var[embedded] fields: Array<Leaf>[3]; public constructor() { construct this.fields(); } public function bad(): void { discard view this.fields[0..0]; } }", "eligible")]
    [InlineData("class C { public function f(): void { while (addr (new C()) == (addr this)) {} } }", "eligible expression")]
    [InlineData("class C { public function f(arg: C): boolean { return this == arg; } }", "operator")]
    [InlineData("class C { public function f(): address { return this as address; } }", "Conversion")]
    [InlineData("class C { public function f(x: view C): void {} }", "storage binding")]
    [InlineData("class C { public function f(): void {} public function g(): void { C.f(); } }", "invocation")]
    public void RejectsInvalidObjectOperations(string source, string message)
    {
        var result = SemanticTests.Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Message.Contains(message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ImportsPreserveClassIdentityAndReferenceCycles()
    {
        using var temp = new Project();
        var root = temp.Write("root.vyr", """
            import { Node } from "App/node.vyr";
            import { Node as Alias } from "App/node.vyr";
            import { Node as Unrelated } from "App/other.vyr";
            class[static] Test {
                public function run(): u32 {
                    var node: Node = new Alias();
                    var alias: Alias = node as Alias;
                    var other = new Unrelated();
                    alias.neighbour = node;
                    return alias.value + other.value;
                }
            }
            """);
        temp.Write("node.vyr", """
            import { Link } from "App/link.vyr";
            export class Node {
                public var peer: Link = uninitialized;
                public var neighbour: Node = uninitialized;
                public var value: u32 = 10;
            }
            """);
        temp.Write("link.vyr", """
            import { Node } from "App/node.vyr";
            export class Link { public var peer: Node = uninitialized; }
            """);
        temp.Write("other.vyr", "export class[final] Node { public var value: u32 = 20; }");
        var roots = new Dictionary<string, string> { ["App"] = temp.Path };
        var result = SemanticAnalysis.Bind(ModuleGraph.Discover([root], roots, TestContext.Current.CancellationToken), TargetProfile.Teensy41);
        SemanticTests.Valid(result);
        var nodes = result.Program.Classes.Where(item => item.Name == "Node").ToArray();
        Assert.Equal(2, nodes.Length);
        Assert.NotSame(nodes[0].ReferenceType, nodes[1].ReferenceType);
    }

    private sealed class Project : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("vyr-classes-");
        public string Path => _directory.FullName;
        public string Write(string file, string text)
        {
            string location = System.IO.Path.Combine(Path, file);
            File.WriteAllText(location, text);
            return location;
        }
        public void Dispose() => _directory.Delete(recursive: true);
    }
}
