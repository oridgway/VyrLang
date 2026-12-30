# C-012R Teensy 4.1 runtime witness

The witness checks signed and unsigned 64-bit quotient and remainder
against independently calculated values. Volatile 32-bit loads supply
part of the divisor and signed numerator. Both operands are built at
runtime and exercise the AAPCS division helpers at O0 and O2.
See LANGUAGE §§4.5 and 14.6 and CONFORMANCE HW-ABI-05 for arithmetic.

From the repository root with LLVM 21.1.8 on `PATH`:

```sh
./scripts/setup-compiler-rt.sh
dotnet build Vyr.slnx --configuration Release

O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-runtime/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-runtime/vyr.O2.json)
printf 'O0: %s\nO2: %s\n' "$O0_DIR" "$O2_DIR"
```

Connect the Teensy 4.1. For each command, press the Program button when
the loader requests it and observe the LED after reboot.

```sh
teensy_loader_cli --mcu=TEENSY41 -w -v "$O0_DIR/firmware.hex"
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

A solid orange pin 13 LED signals that every arithmetic check passed.
Rapid flashing signals a failed check. See the [host verification record](../../docs/TOOLCHAIN.md#11-c-012r-host-verification)
for link and emulation results.

## Physical verification

On 30 December 2026, the user confirmed a solid orange pin 13 LED on
a physical Teensy 4.1 at both O0 and O2 using LLVM compiler-rt builtins
21.1.8, without the legacy ARM GNU runtime dependency. Both C-012R variants
passed as part of M4's eight post-migration hardware runs. This is
witness-level smoke evidence, separate from host and artifact checks;
it is not full target conformance. See the
[M4 physical verification record](../../docs/TOOLCHAIN.md#12-c-012r--m4-physical-verification).
