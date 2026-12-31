# C-016E Teensy 4.1 eDMA + cache + ping-pong OCRAM witness

Covers `HW-DMA-01`–`HW-DMA-03` and `CV-56 X12`:
- Actual i.MX RT1062 on-chip `DMA0` channel 0 memory-to-memory transfers in OCRAM (`0x20200000`).
- Explicit platform cache maintenance (`DCCMVAC` / `DCIMVAC`) and `DSB SY` / `ISB SY` barriers.
- Ping-pong halves (`srcA`->`dstA`, `srcB`->`dstB`), guard sentinel isolation, error register (`DMA_ES == 0`), and safe reuse after completion.

## Build and flash

```sh
dotnet build Vyr.slnx -c Release
for opt in O0 O2; do
  dir=$(dotnet run --project src/Vyr.Cli -c Release --no-build -- build \
    --config "examples/teensy41-dma-cache/vyr.$opt.json") || exit 1
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13 (%s): solid orange = PASS, blinking = FAIL. Press Enter. ' "$opt"
  read -r _
done
```
