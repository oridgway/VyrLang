# C-009 Teensy 4.1 storage witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md):

```sh
dotnet build Vyr.slnx --configuration Release
O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-storage/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-storage/vyr.O2.json)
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

The witness exercises address arithmetic, aliasing and rebinding, ordinary
and slice mappings, and volatile byte, halfword and word RAM accesses.
It reads the GPIO7 direction register for pin 13 using the base and offset
from [platform startup](../../platforms/teensy41/startup.S). The read checks
the existing pin configuration and leaves it intact. The platform retains
the standard LED signalling.

## Startup prerequisite

The reset handler must call `configure_led` before `__vyr_entry`, so
GPIO7 bit 3 is configured as an output before the witness reads GPIO_GDIR.
The existing post-success `configure_led` call sets up the register base
again and the following GPIO_SET write lights the LED. Preserve the failure
blink and busy-idle success loop.

## Physical acceptance

On 30 December 2026, both original firmware images produced rapid pin 13
LED flashing. The startup handler was configuring the LED only after
calling the Vyr entry. Adding the pre-entry `configure_led` call in
`platforms/teensy41/startup.S` corrected that ordering.

| Optimisation | Physical result after startup correction |
|---|---|
| O0 | Passed — solid orange pin 13 LED |
| O2 | Passed — solid orange pin 13 LED |

Both passes were confirmed by the user after rebuilding and flashing.
The exact original failure code and the red bootloader LED state were not
separately recorded. No compiler change was required for this correction.

The physical smoke tests complete C-009 witness acceptance and support
M3. They supplement the previously recorded 400 passing automated cases;
a new automated regression run after the startup correction is not claimed.
See [the storage record](../../docs/STORAGE.md#hardware-acceptance--c-009)
for scope and remaining verification.
