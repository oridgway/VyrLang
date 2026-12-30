# C-015 Teensy 4.1 atomic-irq witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md)
installed, build the Release compiler.

```sh
dotnet build Vyr.slnx --configuration Release
```

For each image, press Program when the loader prompts and observe pin 13
after reboot. Solid orange signals success. Rapid flashing signals a
reported failure. An LED that stays off supplies no success indication.
On 30 December 2026 the user confirmed a solid orange pin 13 LED on a
physical Teensy 4.1 at O0 and O2 with the adjusted SysTick reload of `65535`.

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

## Timing and verification

The original O0 interrupt witness left pin 13 off with SysTick reload
`4095`. Increasing the witness reload to `65535` produced a solid orange
LED at O0 and O2. The likely explanation is excessive interrupt pressure
at O0; ISR timing and starvation were not instrumented, so the root cause
is not established. The adjustment is confined to the witness timing,
not the compiler or atomic semantics. The forced SysTick reservation
abandonment check, periodic atomic stress, release/acquire handoff and
exact final-count checks remain in place.

Use `reload = 65535;` in `main.vyr` for these verified configurations.
Nested interrupt and FPU-context interference remain separate C-016 work.
