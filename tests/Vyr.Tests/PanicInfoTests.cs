// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler;
using Vyr.Compiler.CodeGen;
using Vyr.Compiler.Lowering;
using Xunit;

namespace Vyr.Tests;

/// <summary>
/// Regression tests for LANGUAGE.md PanicInfo and PanicReason contracts:
/// passing PanicInfo by value to ordinary Vyr functions, read-only access
/// to reason/location/message/messageLength, explicit conversion of PanicReason
/// to its underlying integer type, and LLVM lowering/verification at O0 and O2.
/// </summary>
public sealed class PanicInfoTests : IDisposable
{
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-panic-info-");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";

    private string Write(string relativePath, string content)
    {
        var full = Path.Combine(_workspace.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private const string PanicFixture = """
        class[static] Diagnostics {
            public volatile var lastReason: u32 = 0;
            public volatile var lastLocation: address = 0;
            public volatile var lastMessage: address = 0;
            public volatile var lastLength: usize = 0;

            public function forward(info: PanicInfo): u32 {
                Diagnostics.lastLocation = info.location;
                Diagnostics.lastMessage = info.message;
                Diagnostics.lastLength = info.messageLength;
                return info.reason as u32;
            }

            public function record(info: PanicInfo): void {
                Diagnostics.lastReason = Diagnostics.forward(info);
            }

            public function divide(a: u32, b: u32): u32 {
                return a / b;
            }

            public function[entry] main(): i32 {
                var q: u32 = Diagnostics.divide(10, 0);
                if (q == 99) {
                    Panic.raise("explicit panic");
                }
                return 0;
            }

            private function[panic] fatal(info: PanicInfo): never {
                Diagnostics.record(info);
                while (true) {}
            }
        }
        """;

    [Fact]
    public void PanicInfoPassesByValueWithReadOnlyFieldsAndPanicReasonConvertsToU32()
    {
        var result = SemanticTests.Bind(PanicFixture, executable: true);
        SemanticTests.Valid(result);

        var ir = LlvmEmission.Emit(SemanticLowering.Lower(result));
        Assert.Contains("void @vyr.Diagnostics.record(%vyr.panicinfo %p0)", ir);
        Assert.Contains("i32 @vyr.Diagnostics.forward(%vyr.panicinfo %p0)", ir);
        Assert.Contains("extractvalue %vyr.panicinfo", ir);
        Assert.Contains(", 0", ir);
        Assert.Contains(", 1", ir);
        Assert.Contains(", 2", ir);
        Assert.Contains(", 3", ir);
        // Runtime and explicit panic entrypoints remain intact.
        Assert.Contains("define void @__vyr_panic(i32 %reason, i32 %location)", ir);
        Assert.Contains("define hidden void @__vyr_raise(i32 %message, i32 %length)", ir);
    }

    [Fact]
    public void PanicReasonConstantConvertsExplicitlyToUnderlyingU32()
    {
        var result = SemanticTests.Bind("""
            assert[static]((PanicReason.Unknown as u32) == 0);
            assert[static]((PanicReason.Explicit as u32) == 1);
            assert[static]((PanicReason.DivisionByZero as u32) == 2);
            assert[static]((PanicReason.SignalDepthOverflow as u32) == 10);
            """);
        SemanticTests.Valid(result);
    }

    [Theory]
    [InlineData("info.reason = PanicReason.Unknown;")]
    [InlineData("info.location = 0;")]
    [InlineData("info.message = 0;")]
    [InlineData("info.messageLength = 0;")]
    public void PanicInfoFieldsAreReadOnly(string assignment)
    {
        var result = SemanticTests.Bind($$"""
            class[static] C {
                public function inspect(info: PanicInfo): void {
                    {{assignment}}
                }
            }
            """);
        Assert.False(result.Success);
    }

    [Fact]
    public void NativeBoundaryStillRejectsPanicInfoParameter()
    {
        var result = SemanticTests.Bind("""
            class[static] C {
                public function[native: "bad_panic"] f(info: PanicInfo): void {}
            }
            """);
        Assert.False(result.Success);
    }

    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task PanicInfoPreservesMetadataAcrossCallsAndVerifiesWithLlvm(OptimizationLevel optimization)
    {
        var mainPath = Write("panic/main.vyr", PanicFixture);
        var config = new CompilationConfiguration
        {
            Sources = [mainPath],
            Optimization = optimization,
            Output = OutputKind.Object,
            ArtifactDirectory = Path.Combine(_workspace.FullName, $"artifacts-{optimization}"),
        };

        var build = await new CompilationDriver(config).BuildProjectAsync(Cancellation);
        Assert.True(build.Success, string.Join("\n",
            build.Semantics.Diagnostics.Select(d => d.Message)
                .Concat(build.Native?.Diagnostics.Select(d => d.Message) ?? [])));
    }

    public void Dispose()
    {
        if (_workspace.Exists)
            _workspace.Delete(true);
    }
}
