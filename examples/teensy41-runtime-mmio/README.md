# C-016E Teensy 4.1 MMIO, extended ABI and runtime interactions witness

Covers `HW-VOL-01–03`, `HW-ABI-02`, `A-06`, `A-10`, `A-11`, `A-12`, and `CV-55/56`:
- Exact-width write-only MMIO writes to `GPIO7_DR_SET`/`DR_CLEAR`.
- Bidirectional Clang C/Vyr ABI stress (narrow `i8`/`u8`/`i16`/`u16`, core + VFP register exhaustion, stack arg).
- `A-11` effectful fixed array properties (`LENGTH`, `SIZE`, `ALIGNMENT`, `count == 3`).
- Combined aspects + defer + recoverable failure + signal + `A-10`/`A-12` valid paths.
- Strict FP (`+0.0` subnormal preservation, `-0.0`, NaN, `f32.fma`) on Cortex-M7 FPv5-D16.

## Build and flash

```sh
dotnet build Vyr.slnx -c Release
for opt in O0 O2; do
  clang --target=thumbv7em-unknown-none-eabihf -mcpu=cortex-m7 -mthumb \
    -mfpu=fpv5-d16 -mfloat-abi=hard -ffreestanding -fno-unwind-tables \
    -fno-asynchronous-unwind-tables "-$opt" -c \
    examples/teensy41-runtime-mmio/abi_bridge.c \
    -o examples/teensy41-runtime-mmio/abi_bridge.o || exit 1
  dir=$(dotnet run --project src/Vyr.Cli -c Release --no-build -- build \
    --config "examples/teensy41-runtime-mmio/vyr.$opt.json") || exit 1
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13 (%s): solid orange = PASS, blinking = FAIL. Press Enter. ' "$opt"
  read -r _
done
```
