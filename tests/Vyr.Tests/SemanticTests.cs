// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Syntax;
using Vyr.Compiler.Targets;
using Xunit;

namespace Vyr.Tests;

public sealed class SemanticTests
{
    [Fact]
    public void TargetRepresentationsKeepNominalIdentityAndBooleanStorage()
    {
        var types = new PrimitiveTypes(TargetProfile.Teensy41);
        var cases = new (string Name, int Size, int Alignment, int ValueBits)[]
        {
            ("u8", 1, 1, 8), ("i8", 1, 1, 8), ("u16", 2, 2, 16), ("i16", 2, 2, 16),
            ("u32", 4, 4, 32), ("i32", 4, 4, 32), ("u64", 8, 8, 64), ("i64", 8, 8, 64),
            ("usize", 4, 4, 32), ("isize", 4, 4, 32), ("address", 4, 4, 32),
            ("char", 4, 4, 32), ("boolean", 1, 1, 1), ("f32", 4, 4, 32), ("f64", 8, 8, 64),
            ("PanicInfo", 16, 4, 128), ("PanicReason", 4, 4, 32),
        };
        foreach (var item in cases)
            Assert.Equal(new TypeRepresentation(item.Size, item.Alignment, item.ValueBits), types.Representation(types[item.Name]));
        Assert.Equal(cases.Length, cases.Select(item => types[item.Name]).Distinct().Count());
        Assert.Same(types["usize"], types.Find("usize"));
        Assert.NotSame(types["address"], new PrimitiveTypes(TargetProfile.Teensy41)["address"]);
    }

    [Fact]
    public void ConstantArithmeticUsesSourceWidthsAndTargetFloatPrecision()
    {
        // L-002.9, .12, .17a, .20–23, .28, .31a–d; HW-FP-01 and AUD-08.005.
        var result = Bind("""
            const Wrap: u8 = 250 + 10;
            const Min: i8 = -128;
            const Div: i8 = Min / -1;
            const Rem: i8 = Min % -1;
            const Signed: i8 = -7 % 3;
            const Shift: i8 = -2 >> 1;
            const Negate: u8 = -(5 as u8);
            const Address: address = (usize.MAX as address) + 1;
            const Difference: isize = Address - 1;
            assert[static]((Address - 1) == (-1 as isize));
            const Scalar: char = "\u{1F600}";
            const CharBits: u32 = Scalar as u32;
            const Meta = PanicInfo.SIZE + boolean.ALIGNMENT;
            const Plus = +(5 as u8);
            const Narrow = u8.truncate(0x1234 as u16);
            const MinusZero = u32.reinterpret(-0 as f32);
            const Once = u32.reinterpret(16777217 as f32);
            const Rounded = u32.reinterpret((16777216 + 1 - 16777216) as f32);
            const Small = u32.reinterpret(f32.MIN_POSITIVE + f32.MIN_POSITIVE);
            const Canonical = u32.reinterpret((0.0 / 0.0) as f32);
            const DoubleNaN = u64.reinterpret(f64.NAN);
            const Inf: f64 = 1.0 / 0.0;
            const Near = (-0.9 as f64) as u8;
            const Quant = (-1.9 as f32) as i32;
            const Letter: char = "x";
            const Test: boolean = (u8.MAX > 0 && Letter == "x");
            """);
        Valid(result);
        var values = result.Program.Constants.ToDictionary(symbol => symbol.Name, symbol => symbol.Value!.Value.Bits);
        Assert.Equal(4UL, values["Wrap"]);
        Assert.Equal(0x80UL, values["Div"]);
        Assert.Equal(0UL, values["Rem"]);
        Assert.Equal(0xffUL, values["Signed"]);
        Assert.Equal(0xffUL, values["Shift"]);
        Assert.Equal(251UL, values["Negate"]);
        Assert.Equal(0UL, values["Address"]);
        Assert.Equal(0xffffffffUL, values["Difference"]);
        Assert.Equal(0x1f600UL, values["CharBits"]);
        Assert.Equal(17UL, values["Meta"]);
        Assert.Equal(5UL, values["Plus"]);
        Assert.Equal(0x34UL, values["Narrow"]);
        Assert.Equal(0x80000000UL, values["MinusZero"]);
        Assert.Equal(0x4b800000UL, values["Once"]);
        Assert.Equal(0UL, values["Rounded"]);
        Assert.Equal(2UL, values["Small"]);
        Assert.Equal(0x7fc00000UL, values["Canonical"]);
        Assert.Equal(0x7ff8000000000000UL, values["DoubleNaN"]);
        Assert.Equal(0x7ff0000000000000UL, values["Inf"]);
        Assert.Equal(0UL, values["Near"]);
        Assert.Equal(0xffffffffUL, values["Quant"]);
        Assert.Equal(1UL, values["Test"]);
    }

    [Theory]
    [InlineData("const X = 1;", "no type context")]
    [InlineData("const X: u8 = 256;", "representable")]
    [InlineData("const X: i8 = -129;", "representable")]
    [InlineData("const X: u8 = -1;", "representable")]
    [InlineData("const X: i8 = -(128 as i8);", "representable")]
    [InlineData("const X: i8 = -+128;", "representable")]
    [InlineData("const X: u32 = 1.0;", "representable")]
    [InlineData("const X: f32 = 1e100;", "representable")]
    [InlineData("const X: f64 = 1e-9999;", "representable")]
    [InlineData("const X: usize = 1 as u32;", "Expected 'usize'")]
    [InlineData("const X: char = \"AB\";", "one Unicode scalar")]
    [InlineData("const X: char = 0xd800 as char;", "Invalid checked")]
    [InlineData("const X: char = 0x110000 as char;", "Invalid checked")]
    [InlineData("const X: u8 = (256 as u32) as u8;", "Invalid checked")]
    [InlineData("const X: i32 = f32.NAN as i32;", "Invalid checked")]
    [InlineData("const X: i32 = f64.INFINITY as i32;", "Invalid checked")]
    [InlineData("const X: u8 = (-1.0 as f32) as u8;", "Invalid checked")]
    [InlineData("const X: u8 = (256.0 as f32) as u8;", "Invalid checked")]
    [InlineData("const X: u8 = (1 as u8) >> (1 as u32);", "Expected 'u8'")]
    [InlineData("const X: i8 = 1 >> -1;", "Shift count")]
    [InlineData("const X: u8 = 1 << 8;", "Shift count")]
    [InlineData("const X: u8 = 1 / 0;", "by zero")]
    [InlineData("const X: boolean = true < false;", "not defined")]
    [InlineData("const X: boolean = 1 as boolean;", "no type context")]
    [InlineData("const X = 1._5;", "Member '_5'")] // AUD-08.005 semantic half
    [InlineData("const A: u8 = B; const B: u8 = 1;", "before this initializer")]
    [InlineData("const A: u8 = A;", "before this initializer")]
    [InlineData("const A: boolean = false && B; const B = true;", "before this initializer")]
    [InlineData("const X: u8 = true ? 1 : 4 / 0;", "by zero")]
    [InlineData("assert[static](false && ((1 as i8) << 8) == 0);", "Shift count")]
    [InlineData("assert[static](false, \"specific failure\");", "specific failure")]
    [InlineData("const Atomic = true;", "protected")]
    public void RejectsInvalidConstantsAndMandatoryStaticErrors(string source, string expected)
    {
        var result = Bind(source);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void BoundSymbolsUseLexicalIdentityAndQualifiedCallsResolveForward()
    {
        var result = Bind("""
            const Module: u32 = 3;
            class[static] C {
                private const Multi: u32 = 2;
                public function f(param: u32): u32 {
                    var x = param;
                    { var copy: u32 = C.Multi; x = x + copy; }
                    { var copy: u32 = Module; x = x + copy; }
                    return C.g(x);
                }
                private function g(i: u32): u32 { return i; }
            }
            """);
        Valid(result);
        var f = result.Program.Methods[0];
        var first = Assert.IsType<BoundLocal>(f.Body.Statements[0]);
        Assert.Same(f.Symbol.Parameters[0], Assert.IsType<BoundRead>(first.Initializer).Variable);
        var firstCopy = Assert.IsType<BoundLocal>(Assert.IsType<BoundBlock>(f.Body.Statements[1]).Statements[0]).Variable;
        var secondCopy = Assert.IsType<BoundLocal>(Assert.IsType<BoundBlock>(f.Body.Statements[2]).Statements[0]).Variable;
        Assert.NotSame(firstCopy, secondCopy);
        Assert.Same(firstCopy.Type, secondCopy.Type);
        var call = Assert.IsType<BoundCall>(Assert.IsType<BoundReturn>(f.Body.Statements[^1]).Value);
        Assert.Same(result.Program.Methods[1].Symbol, call.Method);
        Assert.Same(first.Variable, Assert.IsType<BoundRead>(Assert.Single(call.Arguments)).Variable);
    }

    [Theory]
    [InlineData("var x: u32 = 1; { var x: u32 = 2; } return x;", "shadowing")]
    [InlineData("var x: u32 = 1; var x: u32 = 2; return x;", "Duplicate")]
    [InlineData("var x: u32 = y; var y: u32 = 0; return x;", "does not name")]
    [InlineData("var Panic: u32 = 0; return Panic;", "protected")]
    [InlineData("var a: usize = 0; return a;", "Expected 'u32'")]
    [InlineData("readonly var x: u32 = 1; x = 2; return x;", "mutable")]
    [InlineData("param = 3; return param;", "mutable")]
    [InlineData("if (param) { return 1; } return 0;", "Expected 'boolean'")]
    [InlineData("return void;", "return value")]
    [InlineData("if (false) { return 1; }", "reachable return")]
    [InlineData("if (true) { return 1; } discard (1 as u32) / 0;", "by zero")]
    [InlineData("var x: u32 = 0; if (x == 0) { return 1; }", "fall through")]
    [InlineData("var x: u32 = 0; assert[static](x == 0); return 1;", "fully evaluable")]
    [InlineData("assert[static](true || C.g() == 0); return 1;", "fully evaluable")]
    public void RejectsInvalidScopeFlowAndUnsupportedStatements(string body, string expected)
    {
        var result = Bind($"class[static] C {{ public function f(param: u32): u32 {{ {body} }} private function g(): u32 {{ return 1; }} }}");
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void LoweringPlacesGuardsBeforeCheckedOperationsAndPreservesShortCircuit()
    {
        var result = Bind("""
            class[static] Checks {
                public function divide(a: i64, b: i64): i64 { return a / b; }
                public function shift(a: i32, n: i32): i32 { return a >> n; }
                public function convert(a: f64): i32 { return a as i32; }
                private function test(): boolean { return true; }
                public function logic(input: boolean): boolean { return input && Checks.test(); }
                public function value(): u8 { return true ? 4 : 5; }
            }
            """);
        Valid(result);
        var lowered = SemanticLowering.Lower(result);
        CheckGuard(lowered.Methods[0], CheckKind.Nonzero, 2);
        CheckGuard(lowered.Methods[1], CheckKind.ShiftCount, 3);
        CheckGuard(lowered.Methods[2], CheckKind.FloatConversion, 4);
        var logic = lowered.Methods[4];
        var branch = Assert.IsType<Branch>(logic.Blocks[0].Exit);
        Assert.Contains(logic.Blocks[branch.WhenTrue].Instructions, instruction => instruction is Call);
        Assert.DoesNotContain(logic.Blocks[branch.WhenFalse].Instructions, instruction => instruction is Call);
        Assert.Contains(logic.Blocks.SelectMany(block => block.Instructions), instruction => instruction is Merge);
        var ir = LlvmEmission.Emit(lowered);
        Assert.Contains("alloca i8, align 1", ir);
        Assert.Contains("zext i1", ir);
        Assert.Contains("sdiv i64", ir);
        Assert.Contains("select i1", ir);
        Assert.Contains("ashr i32", ir);
        Assert.Contains("fptosi double", ir);
        Assert.DoesNotContain("nsw", ir);
        Assert.DoesNotContain("nuw", ir);
        Assert.DoesNotContain("mustprogress", ir);

        static void CheckGuard(LoweredMethod method, CheckKind kind, uint reason)
        {
            var guard = Assert.IsType<Guard>(method.Blocks[0].Exit);
            Assert.Equal(kind, guard.Check);
            Assert.Equal(reason, Assert.IsType<Panic>(method.Blocks[guard.Invalid].Exit).Reason);
            Assert.Contains(method.Blocks[guard.Valid].Instructions, instruction => instruction is Binary or ConvertValue);
            Assert.DoesNotContain(method.Blocks[0].Instructions, instruction => instruction is Binary or ConvertValue);
        }
    }

    [Theory]
    [InlineData("void", "return void;", "ret i32 0")]
    [InlineData("i32", "return 7;", "ret i32 %result")]
    [InlineData("never", "while (true) {}", "@vyr.C.entry()\n  unreachable")]
    public void EntryAdapterAndPanicBoundaryUseSpecifiedContracts(string type, string body, string expected)
    {
        var result = Bind($$"""
            class[static] C {
                public function[entry] entry(): {{type}} { {{body}} }
                private function[panic] halt(info: PanicInfo): never {
                    if (info.reason == PanicReason.Unknown) { Panic.raise("A\0\u{E9}"); }
                    while (true) {}
                }
            }
            """, executable: true);
        Valid(result);
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(result));
        Assert.Contains("define i32 @__vyr_entry()", ir);
        Assert.Contains(expected, ir);
        Assert.Contains("define void @__vyr_panic(i32 %reason, i32 %location)", ir);
        Assert.Contains("icmp ule i32 %reason, 10", ir);
        Assert.Contains("%vyr.panicinfo = type { i32, i32, i32, i32 }", ir);
        Assert.Contains("c\"\\41\\00\\C3\\A9\"", ir);
        Assert.Contains("[4 x i8]", ir);
        Assert.DoesNotContain("llvm.trap", ir);
    }

    [Theory]
    [InlineData("", "requires one entry")]
    [InlineData("public function[entry] start(p: u32): void {}", "zero parameters")]
    [InlineData("public function[entry] start(): void {} public function[entry] other(): void {}", "Duplicate application entry")]
    [InlineData("private function[panic] halt(info: PanicInfo): never {}", "cannot return or fall through")]
    [InlineData("private function[panic] halt(info: PanicInfo): never { return void; }", "cannot return or fall through")]
    [InlineData("private function[panic] halt(info: u32): never { while (true) {} }", "PanicInfo parameter")]
    [InlineData("public function[entry] start(): void {} private function[panic] halt(info: PanicInfo): never { C.halt(info); }", "cannot be called directly")]
    public void InvalidExecutableBoundariesAreDiagnosed(string members, string expected)
    {
        var result = Bind($"class[static] C {{ {members} }}", executable: true);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void ReliablyUninitializedReadsWarnWithoutRejectingTheProgram()
    {
        var result = Bind("""
            class[static] C {
                public function first(): u32 { var x: u32 = uninitialized; return x; }
                public function written(flag: boolean): u32 {
                    var x: u32 = uninitialized;
                    if (flag) { x = 1; } else { x = 2; }
                    return x;
                }
            }
            """);
        Valid(result);
        Assert.Equal("VYR2310", Assert.Single(result.Diagnostics).Code);
        var lowered = SemanticLowering.Lower(result);
        Assert.DoesNotContain(lowered.Methods[0].Blocks[0].Instructions, instruction => instruction is Store);
    }

    [Fact]
    public async Task InvalidSourceNeverReachesLoweringOrToolchain()
    {
        var driver = new CompilationDriver(new CompilationConfiguration { LlvmDirectory = "/missing/toolchain" });
        var result = await driver.BuildSourceAsync(LexerTests.Decode("const X: u8 = 257;"), TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        Assert.Null(result.Lowered);
        Assert.Null(result.Native);
        Assert.Contains(result.Semantics.Diagnostics, diagnostic => diagnostic.Code == "VYR2301");
        var check = new CompilationDriver(new CompilationConfiguration { Output = OutputKind.Check, LlvmDirectory = "/missing/toolchain" });
        var good = await check.BuildSourceAsync(LexerTests.Decode("const X: u8 = 3;"), TestContext.Current.CancellationToken);
        Assert.True(good.Success);
        Assert.Null(good.Native);
    }

    internal static SemanticResult Bind(string input, bool executable = false) =>
        SemanticAnalysis.Bind(SyntaxTree.Parse(LexerTests.Decode(input)), TargetProfile.Teensy41, executable);

    internal static void Valid(SemanticResult result) =>
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
}
