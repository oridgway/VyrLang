# C-013 Teensy 4.1 panic witness

From the repository root, install the [pinned toolchain](../../docs/TOOLCHAIN.md)
and build both firmware variants.

```sh
./scripts/setup-compiler-rt.sh
dotnet build Vyr.slnx --configuration Release

O0_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-panic/vyr.O0.json)
O2_DIR=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-panic/vyr.O2.json)
```

Connect the Teensy 4.1. Run each command and press the Program button when the
loader requests it. Observe the pin 13 LED after each reboot.

```sh
teensy_loader_cli --mcu=TEENSY41 -w -v "$O0_DIR/firmware.hex"
teensy_loader_cli --mcu=TEENSY41 -w -v "$O2_DIR/firmware.hex"
```

A solid orange LED signals success. Rapid flashing signals a failed check.
Both optimisation levels passed physical verification on 30 December 2026:
the user confirmed a solid orange pin 13 LED after each build. This
is witness-level evidence in addition to the recorded host emulation
and native artifact checks. See the
[C-013 hardware acceptance](../../docs/FAILURE.md#hardware-acceptance--c-013).

The panic handler turns the LED on only after verifying the explicit reason
code, the unavailable location value, and all four retained UTF-8 bytes
(including the embedded NUL). It also checks that allocation occurred, that
initialisation was interrupted before completion and that both pending defers
and the incomplete-acquisition deallocation were skipped.
