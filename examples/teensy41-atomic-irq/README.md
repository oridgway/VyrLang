# C-015 Teensy 4.1 atomic-irq witness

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
for opt in O0 O2; do
  dir=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
    --config "examples/teensy41-atomic-irq/vyr.$opt.json") || exit 1
  printf 'atomic-irq %s\n' "$opt"
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13, then press Enter to continue. '
  read -r _
done
```

This harness explicitly enables interrupts and uses SysTick as the
interferer. It first checks that a forced SysTick between a raw exclusive
load and store invalidates the reservation. Then it checks the combined
8-, 16- and 32-bit updates and a strong compareExchange under periodic
interrupts. The ISR publishes a payload with a release store which the
entry reads only after the corresponding acquire load. The entry bounds
the stress loop and disables SysTick before checking final counts.
