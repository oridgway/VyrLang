# C-016F Teensy 4.1 Vyr vs Clang C Benchmark Suite

Runs 7 equivalent workloads (plus `ID=0` DWT overhead calibration) inside the
same firmware image using Cortex-M7 `DWT->CYCCNT` and reports results
continuously over external LEDs on Teensy pins `0–3` (4-bit hex nibble,
pin 0 = LSB) with onboard pin `13` as the data-valid strobe.

See [docs/BENCHMARKS.md](../../docs/BENCHMARKS.md) for full methodology,
decoding protocol, worked example, and static artifact analysis.

## Build and flash (O2 primary; O0 for inspection)

```sh
dotnet build Vyr.slnx -c Release
for opt in O2 O0; do
  clang --target=thumbv7em-unknown-none-eabihf -mcpu=cortex-m7 -mthumb \
    -mfpu=fpv5-d16 -mfloat-abi=hard -ffreestanding -fno-unwind-tables \
    -fno-asynchronous-unwind-tables -ffp-contract=off "-$opt" -c \
    examples/teensy41-benchmarks/bench_c.c \
    -o examples/teensy41-benchmarks/bench_c.o || exit 1
  dir=$(dotnet run --project src/Vyr.Cli -c Release --no-build -- build \
    --config "examples/teensy41-benchmarks/vyr.$opt.json") || exit 1
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Capture LED frames for %s, then press Enter. ' "$opt"
  read -r _
done
```
