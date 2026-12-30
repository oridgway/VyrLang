// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

namespace Vyr.Compiler.Targets;

public sealed class TargetProfile
{
    private TargetProfile() { }

    public static TargetProfile Teensy41 { get; } = new();
    public const string Teensy41Id = "teensy41";

    public string Id => Teensy41Id;
    public string Board => "Teensy 4.1 / NXP i.MX RT1062";
    public string Architecture => "Armv7E-M Thumb-2";
    public string Triple => "thumbv7em-unknown-none-eabihf";
    public string ClangTarget => "thumbv7em-none-eabihf";
    public string DataLayout => "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64";
    public string Cpu => "cortex-m7";
    public string Fpu => "fpv5-d16";
    public string FloatAbi => "hard";
    public string NativeAbi => "AAPCS32 VFP";
    public string ObjectFormat => "ELF32 ARM";
    public bool IsLittleEndian => true;
    public bool IsFreestanding => true;
    public int PointerSize => 4;
    public int PublicStackAlignment => 8;
    public bool AtomicMemoryRegionsVerified => false;

    public IReadOnlyList<int> VolatileWidths { get; } = Array.AsReadOnly<int>([8, 16, 32]);

    // Widths in bits. Storage must be naturally aligned and in platform-qualified RAM.
    public IReadOnlyDictionary<string, int> AtomicOperandWidths { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(new Dictionary<string, int>
        {
            ["boolean"] = 8, ["u8"] = 8, ["i8"] = 8,
            ["u16"] = 16, ["i16"] = 16,
            ["u32"] = 32, ["i32"] = 32, ["usize"] = 32, ["isize"] = 32,
            ["address"] = 32, ["f32"] = 32,
        });

    private string[] MachineFlags => [$"-mcpu={Cpu}", "-mthumb", $"-mfpu={Fpu}", $"-mfloat-abi={FloatAbi}"];
    internal string[] ClangFlags =>
        [$"--target={ClangTarget}", .. MachineFlags, "-ffreestanding", "-fno-unwind-tables",
         "-fno-asynchronous-unwind-tables"];
}
