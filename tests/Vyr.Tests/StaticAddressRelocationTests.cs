// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Targets;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// Regression tests ensuring static field address relocations always capture
/// final [native: "..."] symbol identities regardless of declaration order,
/// including forward, backward, self, circular, cross-module and aggregate
/// initializers as well as relocation comparisons and constant folding.
/// </summary>
public sealed class StaticAddressRelocationTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-addr-reloc-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";

    private string Write(string relativePath, string content)
    {
        var full = Path.Combine(_workspace.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private const string SingleModuleFixture = """
        type Entry {
            target: address;
            plain: address;
        }

        class[static] Table {
            // Forward reference to [native: "raenix_fwd"]
            public const fwdPtr: address = addr Table.forwardNative;
            // Forward reference to non-native static field
            public const plainPtr: address = addr Table.forwardPlain;
            // Circular pair: circA -> circB -> circA
            public var[native: "raenix_circ_a"] circA: address = addr Table.circB;
            public var[native: "raenix_circ_b"] circB: address = addr Table.circA;
            // Self-reference
            public var[native: "raenix_self"] selfRef: address = addr Table.selfRef;
            // Aggregate initializer containing forward native and non-native relocations
            public var[native: "raenix_entry"] entry: Entry = {
                target: addr Table.forwardNative,
                plain: addr Table.forwardPlain
            };
            // Forward-declared target fields
            public var[native: "raenix_fwd"] forwardNative: u32 = 42;
            public var forwardPlain: u32 = 7;
            // Backward reference to earlier native field
            public const backPtr: address = addr Table.forwardNative;
            // Constant folding / comparison on forward-resolved native addresses
            public const sameDiff: isize = (addr Table.forwardNative) - (addr Table.forwardNative);
            public const offsetDiff: isize = ((addr Table.forwardNative) + 4) - (addr Table.forwardNative);
            public const sameEq: boolean = (addr Table.forwardNative) == (addr Table.forwardNative);

            public function[entry] main(): i32 {
                return (Table.fwdPtr == Table.backPtr && Table.sameEq && Table.sameDiff == 0 && Table.offsetDiff == 4) ? 0 : 1;
            }

            private function[panic] fatal(info: PanicInfo): never { while (true) {} }
        }
        """;

    [Fact]
    public void SingleModuleForwardBackwardSelfCircularAndAggregateRelocationsUseFinalNativeSymbols()
    {
        var result = SemanticTests.Bind(SingleModuleFixture);
        SemanticTests.Valid(result);

        var ir = LlvmEmission.Emit(SemanticLowering.Lower(result));
        Assert.Contains("@raenix_fwd", ir);
        Assert.Contains("@raenix_circ_a", ir);
        Assert.Contains("@raenix_circ_b", ir);
        Assert.Contains("@raenix_self", ir);
        Assert.Contains("@raenix_entry", ir);
        // Must never reference provisional mangled names for [native: ...] fields.
        Assert.DoesNotContain("@vyr.Table.forwardNative", ir);
        Assert.DoesNotContain("@vyr.Table.circA", ir);
        Assert.DoesNotContain("@vyr.Table.circB", ir);
        Assert.DoesNotContain("@vyr.Table.selfRef", ir);
        Assert.DoesNotContain("@vyr.Table.entry", ir);
        // Non-native field retains its mangled symbol.
        Assert.Contains("@vyr.Table.forwardPlain", ir);
    }

    [Fact]
    public void CrossModuleForwardReferenceUsesFinalNativeSymbol()
    {
        var mainPath = Write("pkg/main.vyr", """
            import { Target } from "Pkg/target.vyr";

            class[static] Main {
                public var ptr: address = addr Target.slot;

                public function[entry] run(): i32 {
                    return Main.ptr == addr Target.slot ? 0 : 1;
                }

                private function[panic] fatal(info: PanicInfo): never { while (true) {} }
            }
            """);
        Write("pkg/target.vyr", """
            export class[static] Target {
                public var[native: "raenix_cross_slot"] slot: u32 = 99;
            }
            """);

        var graph = ModuleGraph.Discover(
            [mainPath],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["Pkg"] = Path.Combine(_workspace.FullName, "pkg") },
            FileSystemSourceProvider.Instance,
            Cancellation);
        var semantics = SemanticAnalysis.Bind(graph, TargetProfile.Teensy41, executable: true, cancellationToken: Cancellation);
        SemanticTests.Valid(semantics);

        var ir = LlvmEmission.Emit(SemanticLowering.Lower(semantics));
        Assert.Contains("@raenix_cross_slot", ir);
        Assert.DoesNotContain(".Target.slot", ir);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task SingleModuleRelocationsVerifyWithLlvm(OptimizationLevel optimization)
    {
        var mainPath = Write("verify/main.vyr", SingleModuleFixture);
        var artifactDir = Path.Combine(_workspace.FullName, $"artifacts-{optimization}");
        var config = new CompilationConfiguration
        {
            Sources = [mainPath],
            Optimization = optimization,
            Output = OutputKind.Object,
            ArtifactDirectory = artifactDir,
        };

        var build = await new CompilationDriver(config).BuildProjectAsync(Cancellation);
        Assert.True(build.Success, string.Join("\n",
            build.Semantics.Diagnostics.Select(d => d.Message)
                .Concat(build.Native?.Diagnostics.Select(d => d.Message) ?? [])));
        Assert.DoesNotContain(build.Native!.Diagnostics, d => d.Code == "VYR2401");
    }

    public void Dispose()
    {
        if (_workspace.Exists)
            _workspace.Delete(true);
    }
}
