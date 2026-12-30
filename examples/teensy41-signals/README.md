# C-014 Teensy 4.1 signals witness

From the repository root, install the [pinned toolchain](../../docs/TOOLCHAIN.md)
and build both firmware variants.

```sh
./scripts/setup-compiler-rt.sh
dotnet build Vyr.slnx --configuration Release

O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-signals/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-signals/vyr.O2.json)

teensy_loader_cli --mcu=TEENSY41 -w -v "$O0_DIR/firmware.hex"
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

Press the Program button when prompted and observe the LED after each reboot.
A solid orange pin 13 LED signals success. Rapid flashing signals a failed
check. Both optimisation levels passed physical verification on
30 December 2026: the user confirmed a solid orange pin 13 LED for
each build. This is witness-level evidence in addition to host
emulation and native artifact checks. See the
[C-014 hardware record](../../docs/SIGNALS.md#hardware-acceptance--c-014).

The witness observes empty emission, once-only argument evaluation, duplicate
registrations, matching through interface aliases, stable removal, capacity
and missing-subscription errors, reentrant delivery, fresh argument copies
and independent instance lists.
