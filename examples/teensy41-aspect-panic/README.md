# C-014 Teensy 4.1 aspect-panic witness

From the repository root, install the [pinned toolchain](../../docs/TOOLCHAIN.md)
and build both firmware variants.

```sh
./scripts/setup-compiler-rt.sh
dotnet build Vyr.slnx --configuration Release

O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-aspect-panic/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-aspect-panic/vyr.O2.json)

teensy_loader_cli --mcu=TEENSY41 -w -v "$O0_DIR/firmware.hex"
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

Press the Program button when prompted and observe the LED after each reboot.
A solid orange pin 13 LED signals success. Rapid flashing signals a failed
check. Physical verification remains pending at both optimisation levels.

The panic handler sets the LED only when the explicit panic is observed
with the expected message length and a trace of both before hooks and the
body. A method-local defer and both after hooks must be skipped.
