# C-016F Teensy 4.1 Vyr vs Clang C Benchmark Suite

Runs 7 equivalent workloads (plus `ID=0` DWT overhead calibration) inside the
same firmware image using Cortex-M7 `DWT->CYCCNT` and reports results
continuously over external LEDs on Teensy pins `0–3` (4-bit hex nibble,
pin 0 = LSB) with onboard pin `13` as the data-valid strobe.

See [docs/BENCHMARKS.md](../../docs/BENCHMARKS.md) for full methodology,
decoding protocol, worked example, static artifact analysis and verified O0/O2 physical cycle counts.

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

## Capture and verification

Connect a 3.3 V-compatible logic analyser with common ground to pins
0–3 (bits 0–3) and 13 (data-valid strobe). Export timestamped digital
transitions. Allow approximately 15 s for an O2 capture or 80–90 s
for O0, or collect overlapping captures. Observed report periods were
10.06 s and 67.08 s respectively. Decode three short synchronisation
pulses and 26 payload nibbles per frame, verifying the XOR checksum
and integer ratio.

**Physical verification (31 December 2026):** all seven workload
correctness checks passed at O0 and O2, with 32 complete frames
checksum-verified. See [docs/BENCHMARKS.md](../../docs/BENCHMARKS.md)
for counts, limitations and the dispatch anomaly. Raw captures are
not part of the repository.
