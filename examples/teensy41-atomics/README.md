# C-015 Teensy 4.1 atomics witness

From the repository root with the [pinned toolchain](../../docs/TOOLCHAIN.md)
installed, build the Release compiler.

```sh
dotnet build Vyr.slnx --configuration Release
```

For each image, press Program when the loader prompts and observe pin 13
after reboot. Solid orange signals success. Rapid flashing signals a
reported failure. An LED that stays off supplies no success indication.
On 30 December 2026 the user confirmed a solid orange pin 13 LED on a
physical Teensy 4.1 at O0 and O2 for the covered DTCM/OCRAM operations.

```sh
for opt in O0 O2; do
  dir=$(dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
    --config "examples/teensy41-atomics/vyr.$opt.json") || exit 1
  printf 'atomics %s\n' "$opt"
  teensy_loader_cli --mcu=TEENSY41 -w -v "$dir/firmware.hex" || exit 1
  printf 'Observe pin 13, then press Enter to continue. '
  read -r _
done
```

Inspect `atomic_dtcm` and `atomic_ocram` with
`llvm-nm --numeric-sort "$dir/firmware.elf"` before flashing. The former
has a DTCM address in `0x20000000–0x2007ffff`, the latter an OCRAM address
in `0x20200000–0x2027ffff`. No-init storage is initialized by explicit
atomic stores in the witness before the first atomic read.

The physical results qualify the exercised RAM operations and harness
configuration; they do not qualify MMIO, DMA sharing, arbitrary cache
attributes or every atomic operation. See [ATOMICS.md](../../docs/ATOMICS.md).
