// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using Vyr.Compiler;
using Vyr.Compiler.Toolchain;
using Xunit;

namespace Vyr.Tests;

public sealed class FirmwareTests : IDisposable
{
    private const string SkipReason = "Set VYR_TEST_TOOLCHAIN=1 with the pinned LLVM and compiler-rt installed.";
    private const uint FlashBase = 0x60000000;
    private const uint FlashLimit = FlashBase + 7936 * 1024;
    private const uint DtcBase = 0x20000000;
    private const uint StackTop = DtcBase + 512 * 1024;
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("vyr-firmware-");
    private static readonly string Platform = Path.Combine(AppContext.BaseDirectory, "platforms", "teensy41");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Host-side checks of the platform layout and native boundary probes for
    // LANGUAGE §§4.7, 8 (entry/panic), 10.4 and 14.6–14.10, and CV-03.
    [Theory(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    [InlineData(OptimizationLevel.O0)]
    [InlineData(OptimizationLevel.O2)]
    public async Task FirmwareHasValidBootRecordsLoadRangesAndHex(OptimizationLevel optimization)
    {
        var configuration = LoadConfiguration() with { Optimization = optimization };
        var driver = new CompilationDriver(configuration);
        var ir = await File.ReadAllTextAsync(Path.Combine(Platform, "smoke.ll"), Cancellation);
        var result = await driver.BuildIrAsync(ir, Cancellation);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.Null(result.ObjectCode);
        var firmware = Assert.IsType<FirmwareImage>(result.Firmware);
        var directory = Assert.IsType<string>(result.ArtifactDirectory);
        var elf = Path.Combine(directory, "firmware.elf");
        Assert.Equal(await File.ReadAllBytesAsync(elf, Cancellation), firmware.Elf);
        Assert.Equal(await File.ReadAllTextAsync(Path.Combine(directory, "firmware.hex"), Cancellation), firmware.Hex);

        var toolchain = await driver.InspectToolchainAsync(Cancellation);
        Assert.True(toolchain.Success, string.Join(Environment.NewLine, toolchain.Diagnostics));
        var headers = await Run("llvm-readelf", "-h", "-l", "-SW", "-A", elf);
        foreach (var fact in new[] { "EXEC (Executable file)", "ELF32", "little endian", "Machine:                           ARM",
                     "0x60001000", "Flags:                             0x5000400", "ARM v7E-M", "AAPCS VFP" })
            Assert.Contains(fact, headers);

        var nm = await Run("llvm-nm", "--format=posix", "--defined-only", elf);
        var symbols = nm.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(fields => fields[0], fields => ParseHex(fields[2]));
        var disassembly = await Run("llvm-objdump", "-d", "--mcpu=cortex-m7", "--mattr=+fp-armv8d16", elf);
        // WFI in the success loop produced an eight-flash diagnostic on the Teensy 4.1.
        var resetBody = await Run("llvm-objdump", "-d", "--disassemble-symbols=reset_handler", elf);
        Assert.Contains("<reset_handler>:", resetBody);
        Assert.DoesNotMatch(@"\bwfi\b", resetBody);
        Assert.Matches(@"\bvmsr\s+fpscr", disassembly);
        Assert.Matches(@"\bvadd\.f32\b", disassembly);
        foreach (var symbol in new[] { "__vyr_entry", "__vyr_panic", "__aeabi_ldivmod", "__aeabi_uldivmod" })
        {
            Assert.InRange(symbols[symbol], 0x60001400u, FlashLimit - 1);
            Assert.Matches($@"\bbl\s+[^\n]*<{symbol}>", disassembly);
        }
        Assert.Empty((await Run("llvm-nm", "--undefined-only", elf)).Trim());

        Assert.Equal(0x60001000u, symbols["image_vector_table"]);
        Assert.Equal(0x60001020u, symbols["boot_data"]);
        Assert.Equal(0x60001400u, symbols["reset_handler"]);
        Assert.Equal(0u, symbols["vector_table"] % 1024);
        Assert.Equal(StackTop, symbols["__stack_top"]);
        Assert.Equal(StackTop - 4096, symbols["__stack_bottom"]);
        Assert.Equal(DtcBase, symbols["__data_start"]);
        Assert.Equal(symbols["smoke_seed"], symbols["__data_start"]);
        Assert.Equal(symbols["smoke_zero"], symbols["__bss_start"]);
        Assert.True(symbols["__data_end"] <= symbols["__bss_start"]);
        Assert.True(symbols["__bss_end"] <= symbols["smoke_noinit"]);
        Assert.True(symbols["smoke_noinit"] < symbols["__stack_bottom"]);

        var sections = Regex.Matches(headers,
                @"(?m)^\s*\[\s*\d+\]\s+(\.[\w.]+)\s+(\w+)\s+([a-f0-9]+)\s+([a-f0-9]+)\s+([a-f0-9]+)")
            .ToDictionary(match => match.Groups[1].Value, match => (
                Type: match.Groups[2].Value, Address: ParseHex(match.Groups[3].Value),
                Offset: ParseHex(match.Groups[4].Value), Size: ParseHex(match.Groups[5].Value)));
        foreach (var name in new[] { ".bss", ".vyr.noinit", ".stack" })
            Assert.Equal("NOBITS", sections[name].Type);
        Assert.Matches(@"(?m)^\s*None\s+\.bss \.vyr\.noinit \.stack\b", headers);

        var map = await File.ReadAllTextAsync(Path.Combine(directory, "firmware.map"), Cancellation);
        Assert.Matches($@"(?m)^\s*20000000\s+{symbols["__data_load"]:x}\s+\S+\s+\d+\s+\.data\s*$", map);
        Assert.Contains($"{toolchain.Runtime.Archive}(", map);
        Assert.DoesNotContain("libgcc.a(", map);
        Assert.Contains("__vyr_panic", map);

        var bytes = ReadHex(firmware.Hex);
        var flashEnd = FlashBase + symbols["__flash_image_size"];
        Assert.Equal(symbols["hab_placeholder"] + sections[".csf"].Size, flashEnd);
        Assert.All(bytes.Keys, address => Assert.InRange(address, FlashBase, flashEnd - 1));
        Assert.InRange(flashEnd, FlashBase + 1, FlashLimit);

        foreach (var name in new[] { ".flashconfig", ".ivt", ".text", ".vectors", ".data", ".csf" })
        {
            var section = sections[name];
            var address = name == ".data" ? symbols["__data_load"] : section.Address;
            var elfBytes = firmware.Elf.AsSpan((int)section.Offset, (int)section.Size).ToArray();
            Assert.Equal(elfBytes, elfBytes.Select((_, index) => bytes[address + (uint)index]).ToArray());
        }

        Assert.Equal(0x42464346u, Word(FlashBase));
        Assert.Equal(0x56010000u, Word(FlashBase + 4));
        Assert.Equal(0x00800000u, Word(FlashBase + 0x50));
        Assert.Equal(0x0a1804ebu, Word(FlashBase + 0x80));
        Assert.Equal(256u, Word(FlashBase + 0x1c0));

        var ivt = symbols["image_vector_table"];
        var boot = symbols["boot_data"];
        var reset = symbols["reset_handler"] | 1;
        Assert.Equal(new uint[] { 0x432000d1, reset, 0, 0, boot, ivt, symbols["hab_placeholder"], 0 },
            Enumerable.Range(0, 8).Select(index => Word(ivt + (uint)index * 4)));
        Assert.Equal(FlashBase, Word(boot));
        Assert.Equal(symbols["__flash_image_size"], Word(boot + 4));
        Assert.Equal(0u, Word(boot + 8));

        var vectors = symbols["vector_table"];
        Assert.Equal(StackTop, Word(vectors));
        Assert.Equal(reset, Word(vectors + 4));
        for (uint index = 2; index < 176; index++)
            Assert.Equal(index is >= 7 and <= 10 or 13 ? 0 : symbols["default_handler"] | 1,
                Word(vectors + index * 4));

        var data = symbols["__data_load"];
        Assert.Equal(3u, Word(data + symbols["smoke_seed"] - DtcBase));
        Assert.Equal(1u, Word(data + symbols["smoke_high"] - DtcBase));
        Assert.Equal(0x3fc00000u, Word(data + symbols["smoke_float_bits"] - DtcBase));

        uint Word(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(
            [bytes[address], bytes[address + 1], bytes[address + 2], bytes[address + 3]]);

        async Task<string> Run(string tool, params string[] arguments)
        {
            var path = toolchain.Tools.Single(status => status.Name == tool).Path!;
            var process = await ToolProcess.RunAsync(path, arguments, Cancellation);
            Assert.True(process.Diagnostic is null, process.Diagnostic?.ToString());
            return process.StandardOutput;
        }
    }

    [Fact(Skip = SkipReason, SkipType = typeof(ToolchainFixtureTests), SkipUnless = nameof(ToolchainFixtureTests.Enabled))]
    public async Task MissingNativeDependencyPreventsHexConversion()
    {
        var input = Path.Combine(_workspace.FullName, "unresolved.S");
        await File.WriteAllTextAsync(input, """
            .syntax unified
            .thumb
            .text
            bl missing_smoke_dependency
            """, Cancellation);
        var configuration = LoadConfiguration();
        var driver = new CompilationDriver(configuration with { NativeInputs = [.. configuration.NativeInputs, input] });
        var ir = await File.ReadAllTextAsync(Path.Combine(Platform, "smoke.ll"), Cancellation);
        var result = await driver.BuildIrAsync(ir, Cancellation);
        Assert.False(result.Success);
        Assert.Null(result.Firmware);
        var error = Assert.Single(result.Diagnostics);
        Assert.EndsWith("ld.lld", error.Path);
        Assert.Contains("missing_smoke_dependency", error.Detail);
        Assert.False(File.Exists(Path.Combine(result.ArtifactDirectory!, "firmware.hex")));
    }

    private CompilationConfiguration LoadConfiguration()
    {
        var loaded = ProjectConfiguration.Load(Path.Combine(Platform, ProjectConfiguration.FileName));
        Assert.Null(loaded.Diagnostic);
        return Assert.IsType<CompilationConfiguration>(loaded.Configuration) with { ArtifactDirectory = _workspace.FullName };
    }

    private static Dictionary<uint, byte> ReadHex(string hex)
    {
        var memory = new Dictionary<uint, byte>();
        uint baseAddress = 0;
        bool eof = false;
        bool start = false;
        foreach (var line in hex.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.False(eof);
            Assert.StartsWith(":", line);
            var record = Convert.FromHexString(line[1..]);
            Assert.Equal(record[0] + 5, record.Length);
            Assert.Equal(0, record.Sum(value => value) % 256);
            var offset = BinaryPrimitives.ReadUInt16BigEndian(record.AsSpan(1));
            var data = record.AsSpan(4, record[0]);
            switch (record[3])
            {
                case 0:
                    for (int index = 0; index < data.Length; index++)
                        memory.Add(baseAddress + offset + (uint)index, data[index]);
                    break;
                case 1:
                    Assert.Empty(data.ToArray());
                    Assert.Equal(0, offset);
                    eof = true;
                    break;
                case 4:
                    Assert.Equal(2, data.Length);
                    Assert.Equal(0, offset);
                    baseAddress = (uint)BinaryPrimitives.ReadUInt16BigEndian(data) << 16;
                    break;
                case 5:
                    Assert.False(start);
                    Assert.Equal(4, data.Length);
                    Assert.Equal(0, offset);
                    Assert.Equal(0x60001000u, BinaryPrimitives.ReadUInt32BigEndian(data));
                    start = true;
                    break;
                default:
                    Assert.Fail($"Unexpected Intel HEX record type {record[3]}.");
                    break;
            }
        }
        Assert.True(start);
        Assert.True(eof);
        return memory;
    }

    private static uint ParseHex(string value) => uint.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    public void Dispose() => _workspace.Delete(recursive: true);
}
