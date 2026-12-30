# C-015 Teensy 4.1 native witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md)
installed, build the Release compiler.

```sh
dotnet build Vyr.slnx --configuration Release
```

For each image, press Program when the loader prompts and observe pin 13
after reboot. Solid orange signals success. Rapid flashing signals a
reported failure. An LED that stays off supplies no success indication.
On 30 December 2026 the user confirmed a solid orange pin 13 LED on a
physical Teensy 4.1 at O0 and O2 for the independently linked native ABI and assembly witness.

Build the independent C object files with `./examples/teensy41-native/build-fixtures.sh`.

```sh
for opt in O0 O2; do
  dir=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
    --config "examples/teensy41-native/vyr.$opt.json") || exit 1
  printf 'native %s\n' "$opt"
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13, then press Enter to continue. '
  read -r _
done
```

Both physical runs passed. This covers the ABI signatures, assembly
and related native boundaries exercised by the witness; the complete
native caller matrix remains C-016 work. See [NATIVE.md](../../docs/NATIVE.md).
