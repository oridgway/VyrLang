// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Source;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// C-016C representation, native ABI and linker contract tests covering
/// A-02, A-09, A-13 and A-06.
/// </summary>
public sealed class RepresentationAbiTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-c016c-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";

    // A-13 — LANGUAGE §§9.5, 9.9, 13.3; CV-27 .65.
    [Fact]
    public void EmbeddedArrayValidatesCompleteObjectExtentNotReferenceSlotSize()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            class[final] ByteObject {}
            class[final] Container {
                public var[embedded] cells: Array<ByteObject>[1073741824];
                public constructor() { construct this.cells(); }
            }
            assert[static](ByteObject.OBJECT_SIZE == 1);
            assert[static](Container.OBJECT_SIZE == 1073741824);
            assert[static](Container.OBJECT_ALIGNMENT == 1);
            """));
    }

    [Fact]
    public void EmbeddedArrayOverflowAndOrdinaryReferenceArrayOverflowStillReject()
    {
        var embeddedOverflow = SemanticTests.Bind("""
            class[final] TwoByte { public var a: u8 = 0; public var b: u8 = 0; }
            class[final] TooLarge {
                public var[embedded] cells: Array<TwoByte>[2147483649];
                public constructor() { construct this.cells(); }
            }
            assert[static](TooLarge.OBJECT_SIZE > 0);
            """);
        Assert.False(embeddedOverflow.Success);
        Assert.Contains(embeddedOverflow.Diagnostics, d => d.Message.Contains("exceeds the target size", StringComparison.OrdinalIgnoreCase));

        var refOverflow = SemanticTests.Bind("""
            class[final] ByteObject {}
            class[static] Holder {
                public var refs: Array<ByteObject>[1073741824] = uninitialized;
            }
            """);
        Assert.False(refOverflow.Success);
        Assert.Contains(refOverflow.Diagnostics, d => d.Message.Contains("exceeds the target usize size", StringComparison.OrdinalIgnoreCase));
    }

    // A-02 — LANGUAGE §§10.4, 14.8.
    [Fact]
    public void CustomStaticSectionsAreAcceptedAndPreservedInIr()
    {
        var semantics = SemanticTests.Bind("""
            class[static] Sections {
                public var[section: ".custom_data", alignment: 8] initVal: u32 = 42;
                public readonly var[section: ".custom_rodata", alignment: 4] roVal: u32 = 99;
                public var[section: ".custom_noinit", alignment: 16] uninitVal: u32 = uninitialized;
                public var[section: ".dma", alignment: 32] dmaBuf: Storage[64];
            }
            """);
        SemanticTests.Valid(semantics);
        var ir = LlvmEmission.Emit(SemanticLowering.Lower(semantics));
        Assert.Contains("section \".custom_data\", align 8", ir);
        Assert.Contains("section \".custom_rodata\", align 4", ir);
        Assert.Contains("section \".custom_noinit\", align 16", ir);
        Assert.Contains("section \".dma\", align 32", ir);
    }

    [Theory]
    [InlineData("public var[section: \".data\"] x: u32 = uninitialized;")]
    [InlineData("public var[section: \".rodata\"] x: u32 = uninitialized;")]
    [InlineData("public var[section: \".bss\"] x: u32 = uninitialized;")]
    [InlineData("public var[section: \".text\"] x: u32 = uninitialized;")]
    [InlineData("public var[section: \".rodata\"] x: u32 = 1;")]
    [InlineData("public var[section: \".vyr.noinit\"] x: u32 = 1;")]
    [InlineData("public var[section: \".bss\"] x: u32 = 1;")]
    [InlineData("public readonly var[section: \".vyr.noinit\"] x: u32 = 1;")]
    [InlineData("public var[section: \".data\"] buf: Storage[16];")]
    public void ConflictingStaticSectionPlacementIsRejected(string declaration)
    {
        var result = SemanticTests.Bind($$"""
            class[static] Bad { {{declaration}} }
            """);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task CustomLinkerScriptPlacesCustomSectionsWithExpectedFlagsAndAlignment(OptimizationLevel optimization)
    {
        string linker = Path.Combine(_workspace.FullName, "custom.ld");
        await File.WriteAllTextAsync(linker, """
            ENTRY(__vyr_entry)
            MEMORY {
                RAM (rwx) : ORIGIN = 0x20000000, LENGTH = 128K
                ROM (rx)  : ORIGIN = 0x60000000, LENGTH = 128K
            }
            SECTIONS {
                .text : { *(.text .text.*) } > ROM
                .custom_rodata : ALIGN(16) { KEEP(*(.custom_rodata)) } > ROM
                .rodata : { *(.rodata .rodata.*) } > ROM
                .custom_data : ALIGN(8) { KEEP(*(.custom_data)) } > RAM AT > ROM
                .data : { *(.data .data.*) } > RAM AT > ROM
                .custom_noinit (NOLOAD) : ALIGN(32) { KEEP(*(.custom_noinit)) } > RAM
                .vyr.noinit (NOLOAD) : { *(.vyr.noinit .vyr.noinit.*) } > RAM
                .bss (NOLOAD) : { *(.bss .bss.*) } > RAM
            }
            """, Cancellation);

        var source = LexerTests.Decode("""
            class[static] Custom {
                public var[native: "custom_init", section: ".custom_data", alignment: 8] initVal: u32 = 42;
                public readonly var[native: "custom_ro", section: ".custom_rodata", alignment: 16] roVal: u32 = 99;
                public var[native: "custom_uninit", section: ".custom_noinit", alignment: 32] uninitVal: u32 = uninitialized;
                public function[entry] main(): i32 {
                    Custom.uninitVal = Custom.initVal + Custom.roVal;
                    return Custom.uninitVal as i32;
                }
                private function[panic] halt(info: PanicInfo): never { while (true) {} }
            }
            """);

        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Firmware,
            ArtifactDirectory = _workspace.FullName,
            LinkerScript = linker,
        });
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        var elf = Path.Combine(native.ArtifactDirectory!, "firmware.elf");
        var sections = await Run(toolchain, "llvm-readelf", "-S", elf);
        var symbols = await Run(toolchain, "llvm-nm", "--defined-only", elf);
        Assert.Contains(".custom_rodata", sections);
        Assert.Contains(".custom_data", sections);
        Assert.Contains(".custom_noinit", sections);
        Assert.Matches(@"\.custom_noinit\s+NOBITS", sections);
        Assert.Matches(@"\.custom_data\s+PROGBITS", sections);
        Assert.Matches(@"\.custom_rodata\s+PROGBITS", sections);
        Assert.Contains("custom_init", symbols);
        Assert.Contains("custom_ro", symbols);
        Assert.Contains("custom_uninit", symbols);
    }

    // A-09 — LANGUAGE §§11.2, 11.6, 14.8; CV-07 L-010.8.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task PureNativeLibraryLinksWithExecutablePanicBoundary(OptimizationLevel optimization)
    {
        var libDir = Path.Combine(_workspace.FullName, "lib");
        var appDir = Path.Combine(_workspace.FullName, "app");
        Directory.CreateDirectory(libDir);
        Directory.CreateDirectory(appDir);

        var libDriver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Object,
            ArtifactDirectory = libDir,
        });
        var lib = await libDriver.BuildSourceAsync(LexerTests.Decode("""
            class[static] Lib {
                public function[native: "vyr_lib_checked_div"] checkedDiv(a: u32, b: u32): u32 {
                    return a / b;
                }
            }
            """), Cancellation);
        SemanticTests.Valid(lib.Semantics);
        Assert.True(lib.Native!.Success, string.Join(Environment.NewLine, lib.Native.Diagnostics));
        var libIr = await File.ReadAllTextAsync(Path.Combine(lib.Native.ArtifactDirectory!, "raw.ll"), Cancellation);
        Assert.Contains("declare void @__vyr_panic", libIr);
        Assert.DoesNotContain("__vyr_source_graph", libIr);

        var appDriver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Output = OutputKind.Object,
            ArtifactDirectory = appDir,
        });
        var app = await appDriver.BuildSourceAsync(LexerTests.Decode("""
            class[static] App {
                private function[extern: "vyr_lib_checked_div"] checkedDiv(a: u32, b: u32): u32;
                public function[entry] main(): i32 {
                    return App.checkedDiv(42, 7) as i32;
                }
                private function[panic] halt(info: PanicInfo): never { while (true) {} }
            }
            """), Cancellation);
        SemanticTests.Valid(app.Semantics);
        Assert.True(app.Native!.Success, string.Join(Environment.NewLine, app.Native.Diagnostics));

        var toolchain = await appDriver.InspectToolchainAsync(Cancellation);
        var linked = Path.Combine(_workspace.FullName, "combined.o");
        await Run(toolchain, "ld.lld", "-r",
            Path.Combine(lib.Native.ArtifactDirectory!, "output.o"),
            Path.Combine(app.Native.ArtifactDirectory!, "output.o"),
            "-o", linked);
        var undefined = (await Run(toolchain, "llvm-nm", "--undefined-only", linked)).Trim();
        Assert.Empty(undefined);
        var defined = await Run(toolchain, "llvm-nm", "--defined-only", linked);
        Assert.Contains("vyr_lib_checked_div", defined);
        Assert.Contains("__vyr_panic", defined);
        Assert.Contains("__vyr_entry", defined);
    }

    // A-06 — Independent Clang C/assembly ABI fixture covering narrow extension,
    // register exhaustion, stack args, preservation and bidirectional calls at O0/O2/LTO.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0, false)]
    [InlineData(OptimizationLevel.O2, false)]
    [InlineData(OptimizationLevel.O2, true)]
    public async Task IndependentAbiStressFixtureLinksAcrossO0O2AndLto(OptimizationLevel optimization, bool lto)
    {
        string cPath = Path.Combine(_workspace.FullName, "stress.c");
        string cObj = Path.Combine(_workspace.FullName, "stress.o");
        await File.WriteAllTextAsync(cPath, """
            #include <stdint.h>
            _Noreturn void __vyr_panic(uint32_t code, void *loc) { (void)code; (void)loc; for (;;) {} }
            extern int32_t vyr_stress(
                int8_t a, uint8_t b, int16_t c, uint16_t d,
                int32_t e, int32_t f, int32_t g, int32_t h,
                float s0, float s1, float s2, float s3,
                float s4, float s5, float s6, float s7,
                double d0, double d1, double d2, double d3,
                int32_t stackArg);
            int32_t c_cb(int8_t x, uint16_t y, int32_t z, float w) {
                return (int32_t)x + (int32_t)y + z + (int32_t)w;
            }
            int32_t c_drive(void) {
                return vyr_stress(-5, 250, -300, 50000, 1, 2, 3, 4,
                    1.0f, 2.0f, 3.0f, 4.0f, 5.0f, 6.0f, 7.0f, 8.0f,
                    9.0, 10.0, 11.0, 12.0, 77);
            }
            """, Cancellation);

        var driver = new CompilationDriver(new CompilationConfiguration
        {
            Optimization = optimization,
            Lto = lto,
            Output = OutputKind.Object,
            ArtifactDirectory = _workspace.FullName,
        });
        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        await Run(toolchain, "clang", "--target=thumbv7em-unknown-none-eabihf", "-mcpu=cortex-m7",
            "-mthumb", "-mfpu=fpv5-d16", "-mfloat-abi=hard", "-ffreestanding", "-fno-unwind-tables",
            "-fno-asynchronous-unwind-tables", $"-{optimization}", "-c", cPath, "-o", cObj);

        var source = LexerTests.Decode("""
            class[static] Abi {
                private function[extern: "c_cb"] cb(x: i8, y: u16, z: i32, w: f32): i32;
                public function[native: "vyr_stress"] stress(
                    a: i8, b: u8, c: i16, d: u16,
                    e: i32, f: i32, g: i32, h: i32,
                    s0: f32, s1: f32, s2: f32, s3: f32,
                    s4: f32, s5: f32, s6: f32, s7: f32,
                    d0: f64, d1: f64, d2: f64, d3: f64,
                    stackArg: i32): i32 {
                    var sum: i32 = (a as i32) + (b as i32) + (c as i32) + (d as i32) +
                        e + f + g + h + stackArg +
                        ((s0 + s1 + s2 + s3 + s4 + s5 + s6 + s7) as i32) +
                        ((d0 + d1 + d2 + d3) as i32);
                    return sum + Abi.cb(a, d, stackArg, s0);
                }
            }
            """);
        var result = await driver.BuildSourceAsync(source, Cancellation);
        SemanticTests.Valid(result.Semantics);
        var native = Assert.IsType<IrBuildResult>(result.Native);
        Assert.True(native.Success, string.Join(Environment.NewLine, native.Diagnostics));
        var raw = await File.ReadAllTextAsync(Path.Combine(native.ArtifactDirectory!, "raw.ll"), Cancellation);
        Assert.Contains("i8 signext", raw);
        Assert.Contains("i8 zeroext", raw);
        Assert.Contains("i16 signext", raw);
        Assert.Contains("i16 zeroext", raw);

        var obj = Path.Combine(native.ArtifactDirectory!, "output.o");
        var linked = Path.Combine(_workspace.FullName, "abi-stress.elf");
        await Run(toolchain, "ld.lld", obj, cObj, "-e", "c_drive", "-o", linked);
        Assert.Contains("AAPCS VFP", await Run(toolchain, "llvm-readelf", "-A", linked));
        var undefined = (await Run(toolchain, "llvm-nm", "--undefined-only", linked)).Trim();
        Assert.Empty(undefined);
    }

    [Fact]
    public void DocumentedObjectInterfaceAndCompletionRepresentationsMatchTarget()
    {
        SemanticTests.Valid(SemanticTests.Bind("""
            interface Tickable { function tick(): void; }
            class[final] Headerless { public var x: u8 = 0; }
            class Base implements Tickable {
                public var x: u8 = 0;
                public function tick(): void {}
            }
            class Derived extends Base {
                public var y: u8 = 0;
                public constructor() { super(); }
            }
            assert[static](Headerless.OBJECT_SIZE == 1 && Headerless.OBJECT_ALIGNMENT == 1);
            assert[static](Base.OBJECT_SIZE == 8 && Base.OBJECT_ALIGNMENT == 4);
            assert[static](Derived.OBJECT_SIZE == 12 && Derived.OBJECT_ALIGNMENT == 4);
            assert[static](PanicInfo.SIZE == 16 && PanicInfo.ALIGNMENT == 4);
            assert[static](MemoryOrder.SIZE == 1 && MemoryOrder.ALIGNMENT == 1);
            """));
    }

    private static async Task<string> Run(ToolchainReport toolchain, string name, params string[] arguments)
    {
        var tool = toolchain.Tools.Single(item => item.Name == name).Path!;
        var result = await ToolProcess.RunAsync(tool, arguments, Cancellation);
        Assert.True(result.Diagnostic is null, $"{name}: {result.Diagnostic}{Environment.NewLine}{result.StandardError}");
        return result.StandardOutput;
    }

    public void Dispose() => _workspace.Delete(recursive: true);
}
