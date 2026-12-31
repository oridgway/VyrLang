# C-016E Teensy 4.1 nested IRQ + FPU context witness

Covers `HW-IRQ-01`, `HW-IRQ-03`, `AT-22`, and `FR-FP-01`:
- Nested critical section `PRIMASK` save/restore starting from masked state.
- Deterministic PendSV (priority `0xF0`) nested by higher-priority SysTick (priority `0x80`).
- Live strict FP (`RN=0, DN=0, FZ=0`) and `f32.fma` / subnormal preservation across nested preemption.
- Bounded atomic counters under SysTick reload `65535` (no starvation).

## Build and flash

```sh
dotnet build Vyr.slnx -c Release
for opt in O0 O2; do
  dir=$(dotnet run --project src/Vyr.Cli -c Release --no-build -- build \
    --config "examples/teensy41-irq-fpu/vyr.$opt.json") || exit 1
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13 (%s): solid orange = PASS, blinking = FAIL. Press Enter. ' "$opt"
  read -r _
done
```
