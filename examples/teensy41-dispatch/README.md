# C-011 Teensy 4.1 dispatch witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md):

```sh
dotnet build Vyr.slnx --configuration Release
O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-dispatch/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-dispatch/vyr.O2.json)
printf 'O0: %s\nO2: %s\n' "$O0_DIR" "$O2_DIR"
```

Each directory contains `output.o`, `firmware.elf`, `firmware.hex`, and
the linker map and LLVM stages. To test on a Teensy 4.1 whose current
firmware you intend to replace, connect the board, run one of the following
commands, and press the Program button when requested:

```sh
teensy_loader_cli --mcu=TEENSY41 -w -v "$O0_DIR/firmware.hex"
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

**Pass:** The orange pin 13 LED stays solid after reboot. A nonzero entry
result uses the platform's failure blink.

The witness covers a three-level class hierarchy, actual-class dispatch
during construction, abstract contracts, a sealed override, virtual
properties, direct super calls, two interfaces, thin reference collections,
and an embedded derived object. Host execution and ARM verification are
separate from physical execution.

## Physical verification

On 30 December 2026, the user confirmed a solid orange pin 13 LED on
a physical Teensy 4.1 at both O0 and O2 using LLVM compiler-rt builtins
21.1.8, without the legacy ARM GNU runtime dependency. Both C-011 variants
passed as part of M4's eight post-migration hardware runs. This is
witness-level smoke evidence, separate from host and artifact checks;
it is not full target conformance. See the
[M4 physical verification record](../../docs/TOOLCHAIN.md#12-c-012r--m4-physical-verification).
