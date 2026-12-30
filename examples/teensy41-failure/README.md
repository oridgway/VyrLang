# C-013 Teensy 4.1 failure witness

From the repository root, install the [pinned toolchain](../../docs/TOOLCHAIN.md)
and build both firmware variants.

```sh
./scripts/setup-compiler-rt.sh
dotnet build Vyr.slnx --configuration Release

O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-failure/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-failure/vyr.O2.json)
```

Connect the Teensy 4.1. Run each command and press the Program button when the
loader requests it. Observe the pin 13 LED after each reboot.

```sh
teensy_loader_cli --mcu=TEENSY41 -w -v "$O0_DIR/firmware.hex"
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

A solid orange LED signals success. Rapid flashing signals a failed check.
Both optimisations await physical verification.

The witness distinguishes successful values, absence and recoverable failure
through interface, virtual and callable-reference invocations. It checks
voidable storage and elements, a present zero-valued error, provider resolution,
deferred argument capture, loop transfers, recursive completion, deferred
release, and the order of inner cleanup, abandoned acquisition deallocation
and outer cleanup.
