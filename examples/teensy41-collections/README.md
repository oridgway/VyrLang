# C-008 Teensy 4.1 collection witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md):

```sh
dotnet build Vyr.slnx --configuration Release
O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-collections/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-collections/vyr.O2.json)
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

The witness computes a small signed multiply-and-sum over a two-dimensional
buffer, tests array copies, fills and iterates slices, and checks Unicode strings
and overlapping append. The O0 and O2 images passed host execution and ARM
artifact checks. Physical execution is pending.
