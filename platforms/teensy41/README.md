# Teensy 4.1 smoke harness

This standalone image exercises the Vyr compiler driver's handwritten LLVM IR
route on a standard Teensy 4.1 with an unsigned firmware configuration. It
targets the 8 MiB Winbond flash layout. Secured boards that require EHEX need a
separate signing workflow. [PJRC Teensy code security](https://www.pjrc.com/teensy/td_code_security.html)

## Build and flash manually

From the repository root with [LLVM and compiler-rt builtins 21.1.8](../../docs/TOOLCHAIN.md#1-setup) installed.

```sh
dotnet run --project src/Vyr.Cli --configuration Release -- build-ir \
  platforms/teensy41/smoke.ll --config platforms/teensy41/vyr.config.json
```

The command prints a directory below `build/teensy41` containing
`firmware.hex`, `firmware.elf`, `firmware.map`, and the intermediate files.
The manifest builds at O2.

1. On a Teensy 4.1 whose current firmware you intend to replace, connect USB
   and open `firmware.hex` in Teensy Loader.
2. Turn off Automatic mode if it is enabled. Press the board's Program button,
   then select **Program** and **Reboot** in Teensy Loader.
3. Watch the orange user LED on digital pin 13.

[Teensy Loader on Linux](https://www.pjrc.com/teensy/loader_linux.html) · [Teensy 4.1 board reference](https://www.pjrc.com/store/teensy41.html)

| LED after reboot | Interpretation |
|---|---|
| Steady on | The smoke entry returned success. |
| Repeated blinking | A smoke check failed, the panic hook ran, or startup reached the default exception handler. |
| Off | No result reported. Check the loader and early startup before interpreting a smoke result. |

## Boot and memory layout

- FlexSPI configuration starts at `0x60000000`, the ROM IVT at `0x60001000`,
  and the Thumb reset entry at `0x60001400` before the Thumb bit. The ELF
  entry and Intel HEX start record identify the IVT, following Teensy practice.
  The boot record describes the image through the unsigned CSF placeholder.
- Startup leaves instructions in external flash and allocates all 16 FlexRAM
  banks to DTCM. The stack ends at `0x20080000` and defaults to 4 KiB.
  The signal-depth witness overrides `__vyr_stack_size` for its deliberately
  deep dispatch. Startup copies `.data`
  from its flash load address and clears only `.bss`. The harness reserves
  `.vyr.noinit` as NOBITS outside ELF load segments, and the smoke entry stores
  to it only after the arithmetic and startup checks succeed.
- The flash Cortex-M vector table has 16 core and 160 external slots with
  1 KiB alignment. Unused handlers enter the failure loop. The harness leaves
  interrupts masked, disables SysTick, and uses the boot clock configuration.
  The LED uses fast GPIO7 bit 3.
- Reset enables CP10/CP11 and clears FPDSCR and FPSCR for round-to-nearest
  ties-to-even, preserved subnormals and ordinary NaN handling. The core
  interrupt and floating-point setup is for the standalone smoke only.
- The handwritten `__vyr_entry` checks initialized data and zero-initialized
  storage using volatile 32-bit reads, then checks integer and f32 addition
  and signed and unsigned 64-bit division. The division operands depend on
  loaded data. The native `__vyr_panic` stub normalizes the reason and passes
  a `PanicInfo` with a null, zero-length message to the non-returning test
  handler. This packet is available at the handler entry in a debugger.

## Source provenance

| File | Provenance |
| --- | --- |
| [`boot.S`](boot.S) | The harness assembly emits the FlexSPI configuration block, IVT and boot data in the formats expected by the ROM. It incorporates Teensy 4.1 flash configuration values and lookup table words from PJRC's `bootdata.c`. The unsigned CSF reservation follows PJRC practice. [PJRC boot records](https://github.com/PaulStoffregen/cores/blob/master/teensy4/bootdata.c) · [NXP RT1060 reference manual with PJRC annotations](https://www.pjrc.com/teensy/IMXRT1060RM_rev3_annotations.pdf). |
| [`startup.S`](startup.S) | Vyr-authored reset, vector, memory initialization and LED code for this harness. The register addresses, bit fields and pin mapping follow the MCU and board. PJRC startup and register definitions were references. [PJRC startup](https://github.com/PaulStoffregen/cores/blob/master/teensy4/startup.c) · [PJRC register definitions](https://github.com/PaulStoffregen/cores/blob/master/teensy4/imxrt.h). |
| [`smoke.ld`](smoke.ld) | Vyr-authored linker script. The flash and DTCM addresses, Teensy boot offsets and flash limits follow the target layout. The section placement, retained storage, program headers and assertions implement this harness. The PJRC linker layout and Raenix's documented separation of copied, cleared and retained RAM informed the design. [PJRC Teensy 4.1 linker layout](https://github.com/PaulStoffregen/cores/blob/master/teensy4/imxrt1062_t41.ld). |

The project owner confirmed Raenix's independent implementation. See the
[third-party notices](../../THIRD-PARTY-NOTICES.md#teensy-reference-platform)
for that confirmation and the scope of PJRC attribution. Retain the
[PJRC copyright and licence terms](../../licenses/PJRC-Teensyduino.txt) with
the incorporated boot configuration material.

## Verified smoke result

The user successfully uploaded the O2 image to a physical Teensy 4.1 with
`teensy_loader_cli --mcu=TEENSY41`. The original success loop entered `wfi`
and the red bootloader LED repeatedly flashed eight times. Replacing `wfi`
with a busy-idle loop resolved the observed issue. The orange pin 13 LED
stayed continuously illuminated and the red bootloader LED stayed off.
This is the expected success indication for the handwritten IR image.
The host test inspects the reset handler for `wfi` at O0 and O2.

The failure LED path, panic behaviour, and RAM retention across reset
still require hardware verification. See the
[C-001 acceptance record](../../docs/TOOLCHAIN.md#9-acceptance--c-001e).

## Hardware verification support

The smoke linker maps `.vyr.noinit.ocram` into OCRAM beginning at
`0x20200000`. Startup excludes this section from clearing and copying.
The SysTick vector uses `vyr_systick_handler`, which defaults to the
platform fault handler. The interrupt witness supplies its own handler
and configures SysTick explicitly. See [the atomic qualification
notes](../../docs/ATOMICS.md#board-qualification).

On 30 December 2026 the user confirmed the C-015 region and interrupt
witnesses at O0 and O2; the latter passed both levels after its SysTick
reload was increased from `4095` to `65535`. The native ABI/assembly and
strict/FTZ floating-point witnesses also passed both levels. These ten
runs validate the relevant standalone harness paths, not general RTOS
startup or interrupt-context preservation. See the
[C-015 roadmap acceptance](../../ROADMAP.md#c-015-physical-hardware-acceptance--m5).
