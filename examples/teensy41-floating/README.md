# C-015 Teensy 4.1 floating witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md)
installed, build the Release compiler.

```sh
dotnet build Vyr.slnx --configuration Release
```

For each image, press Program when the loader prompts and observe pin 13
after reboot. Solid orange signals success. Rapid flashing signals a
reported failure. An LED that stays off supplies no success indication.
Physical verification remains pending.

```sh
for mode in strict ftz; do
  for opt in O0 O2; do
    dir=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
      --config "examples/teensy41-floating/vyr.$mode.$opt.json") || exit 1
    printf 'floating %s %s\n' "$mode" "$opt"
    teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
    printf 'Observe pin 13, then press Enter to continue. '
    read -r _
  done
done
```
