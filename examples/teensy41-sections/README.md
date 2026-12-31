# C-016E Teensy 4.1 custom sections and alternate metadata witness

Covers `A-02`, `HW-BOOT-01`, `FR-STATIC-01/02`, and `CV-37 ABI-A10`:
- Custom `.custom_data` (copied from Flash to DTCM by startup), `.custom_rodata` (Flash), and `.custom_noinit` (`NOLOAD`, excluded from startup writes).
- Verified alignment (8, 16, 32 bytes).
- Alternate DTCM placement of `.vyr.descriptors` and `.vyr.interface_tables` verified through live virtual and interface dispatch.

## Build and flash

```sh
dotnet build Vyr.slnx -c Release
for opt in O0 O2; do
  dir=$(dotnet run --project src/Vyr.Cli -c Release --no-build -- build \
    --config "examples/teensy41-sections/vyr.$opt.json") || exit 1
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13 (%s): solid orange = PASS, blinking = FAIL. Press Enter. ' "$opt"
  read -r _
done
```
