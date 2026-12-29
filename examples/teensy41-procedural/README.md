# C-005 Teensy 4.1 procedural witness

From the repository root, with the [pinned toolchain](../../docs/TOOLCHAIN.md)
installed:

```sh
dotnet build Vyr.slnx --configuration Release
O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-procedural/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-procedural/vyr.O2.json)
printf 'O0: %s\nO2: %s\n' "$O0_DIR" "$O2_DIR"
```

Each directory contains `output.o`, `firmware.elf`, `firmware.hex`,
`firmware.map`, and the LLVM stage files. `raw.ll` shows the original
direct call to the mandatory inline method. `inlined.ll` is the verified
input to native code generation at either optimisation level.

To test the O2 image on a physical Teensy 4.1 whose existing firmware you
intend to replace, run the loader command below and press the Program
button when requested. Use `"$O0_DIR/firmware.hex"` to repeat at O0.

```sh
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

**Pass:** The orange pin 13 LED stays solid after reboot. A nonzero entry
result uses the board harness failure blink. The source panic handler
loops without returning to startup.

The witness checks nested loop transfers, update counts, a switch selector
evaluated once, property reads and writes, mutual recursion, and direct and
indirect calls. It changes the callback from inside an argument expression
to check that the old callee was captured first. It also checks both FMA
precisions and cast validity. Both optimisation levels passed the
host-retargeted execution test and ARM artifact inspections. Physical
execution of this C-005 image is pending.
