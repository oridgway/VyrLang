# C-016F — Teensy 4.1 Vyr vs Clang C Benchmarks

This document records the methodology, LED decoding protocol, host-side static
ELF analysis, and awaiting-input physical measurement table for
[examples/teensy41-benchmarks](../examples/teensy41-benchmarks/README.md).

**No physical cycle counts are claimed until the project owner flashes the
firmware and reports observed LED frames.**

## Methodology

- **Same firmware image**: Both Vyr and independently compiled Clang C
  (`-ffp-contract=off`, `-O2` primary / `-O0` inspection) live in the same
  linked ARM ELF image on Teensy 4.1 (`thumbv7em-unknown-none-eabihf`,
  Cortex-M7, FPv5-D16, hard-float).
- **Cycle counter**: Cortex-M7 `DWT->CYCCNT` (`DEMCR = 0xE000EDFC` bit 24,
  `DWT_CTRL = 0xE0001000` bit 0, `DWT_CYCCNT = 0xE0001004`).
- **Interrupts and caches**: Interrupts are masked (`cpsid i`) for the entire
  timed region. ROM default cache configuration applies; no custom MPU or
  cache changes are made.
- **Anti-folding, DCE/LICM prevention & ordering**: Runtime seed derived from
  `DWT->CYCCNT | 1`. All 7 Vyr methods carry `noinline` and all 7 Clang C
  functions carry `__attribute__((noinline))` for symmetric call boundaries.
  Timed inputs for pure integer/FP workloads are read from `volatile` fields
  (`liveSeed`/`liveFSeed`) immediately before each window to prevent
  cross-iteration CSE/LICM. Every timed return value is stored into a
  `volatile` sink (`sinkU32`/`sinkF32`) with `asm clobber("memory") {}`.
  `readCycles()` wraps each `DWT->CYCCNT` read with symmetric `isb sy`
  barriers. `HardwareVerificationWitnessTests` asserts `>= 3` actual `bl`
  calls for all 14 benchmark symbols in final O2 and O0 ARM disassembly.
  Each benchmark checks exact Vyr == C equality (bitwise for `f32`) before
  timing. Both implementations are warmed up once, then measured across **9
  alternating iterations** (Vyr→C on even, C→Vyr on odd). The reported value
  is the **median** of the 9 cycle deltas.
- **Overhead calibration**: `ID=0` measures 9 back-to-back `DWT->CYCCNT` reads
  with no workload.
- **Floating-point parity**: Both Vyr and Clang C run strict IEEE semantics
  (`RN=0, DN=0, FZ=0`, `-ffp-contract=off`, no reassociation).

## Workloads

| ID | Workload | Description |
|---:|---|---|
| 0 | Overhead calibration | Back-to-back `DWT->CYCCNT` read delta |
| 1 | Integer arithmetic | 128-iteration wrapping LCG + XOR-shift mix |
| 2 | Floating-point arithmetic | 64-iteration strict IEEE multiply-add recurrence |
| 3 | FIR filtering | 16-tap FIR filter over 64-sample buffer |
| 4 | Multichannel audio mixing | 4-channel gain mix into stereo 64-sample buffer |
| 5 | Array / slice traversal | 128-element bounds-checked slice traversal |
| 6 | Dispatch | 64-iteration interface dispatch vs C function-pointer table |
| 7 | Native atomics | 64 iterations of `fetchAdd(relaxed)` + `compareExchange(acqRel)` + `load(relaxed)` |

## Hardware LED decoding protocol

External LEDs on Teensy pins `0–3` carry a 4-bit hexadecimal nibble
(pin 0 = bit 0 / LSB, pin 3 = bit 3 / MSB). Onboard **pin 13** is the
data-valid strobe.

Verified i.MX RT1062 pin mux / fast GPIO mappings:
- Pin 0: `GPIO_AD_B0_03` (`MUX 0x401F80C8`, `PAD 0x401F82B8`) → `GPIO6_IO03` (`0x42000000`, bit 3)
- Pin 1: `GPIO_AD_B0_02` (`MUX 0x401F80C4`, `PAD 0x401F82B4`) → `GPIO6_IO02` (`0x42000000`, bit 2)
- Pin 2: `GPIO_EMC_04` (`MUX 0x401F8024`, `PAD 0x401F8214`) → `GPIO9_IO04` (`0x4200C000`, bit 4)
- Pin 3: `GPIO_EMC_05` (`MUX 0x401F8028`, `PAD 0x401F8218`) → `GPIO9_IO05` (`0x4200C000`, bit 5)
- Pin 13: `GPIO_B0_03` (`MUX 0x401F8148`, `PAD 0x401F8338`) → `GPIO7_IO03` (`0x42004000`, bit 3)

**Frame start**: 3 rapid flashes with pins `0–3` and pin `13` all ON, followed
by a dark pause.

**Frame payload** (26 nibbles, most-significant nibble first; pin 13 ON during
every valid nibble, including `0x0`, and OFF during inter-nibble gaps):

| Field | Bytes | Nibbles | Meaning |
|---|---:|---:|---|
| ID | 1 | 2 | `00` calibration, `01`–`07` benchmarks |
| Status | 1 | 2 | `00` PASS; non-zero = mismatching benchmark ID |
| C cycles | 4 | 8 | Median 32-bit C `CYCCNT` delta |
| Vyr cycles | 4 | 8 | Median 32-bit Vyr `CYCCNT` delta |
| Vyr/C % | 2 | 4 | Integer percentage `(vyrCycles * 100) / cCycles` |
| Checksum | 1 | 2 | Bytewise XOR of the preceding 12 bytes |

### Worked decoding example

Suppose a frame displays these 26 nibbles:

`0 1  0 0  0 0 0 0 0 4 0 0  0 0 0 0 0 4 0 0  0 0 6 4  6 5`

- **ID**: `0x01` (Integer arithmetic)
- **Status**: `0x00` (PASS — Vyr == C)
- **C cycles**: `0x00000400` = `1024`
- **Vyr cycles**: `0x00000400` = `1024`
- **Vyr/C %**: `0x0064` = `100`%
- **Checksum**: `0x01 ^ 0x00 ^ 0x04 ^ 0x04 ^ 0x64` = `0x65` (matches)

## Host-side static artifact analysis (`O2`)

Measured from `build/teensy41-benchmarks-O2/vyr-e37809cf383947fca9d213499febdfc1/firmware.elf`:

| Workload | Vyr symbol size (B) | Clang C symbol size (B) | Notes |
|---|---:|---:|---|
| Integer arithmetic | 194 (`0xc2`) | 194 (`0xc2`) | Exact parity |
| Floating-point arithmetic | 432 (`0x1b0`) | 432 (`0x1b0`) | Exact parity |
| 16-tap FIR filter | 340 (`0x154`) | 416 (`0x1a0`) | Vyr uses static global buffer addresses |
| 4-channel audio mix | 296 (`0x128`) | 332 (`0x14c`) | Vyr uses static global buffer addresses |
| Array / slice traversal | 156 (`0x9c`) | 138 (`0x8a`) | +18 B for mandatory bounds check |
| Dispatch | 52 (`0x34`) | 38 (`0x26`) | O(1) header → descriptor → interface slot |
| Native atomics | 500 (`0x1f4`) | 480 (`0x1e0`) | +20 B for explicit `clrex` / volatile atomic preservation |

**Runtime helpers**: Zero `__atomic_*` and zero `__aeabi_*` helper symbols.
**ELF section sizes (O2)**: `.text` = 18,992 B, `.rodata` = 12 B,
`.vyr.descriptors` = 16 B, `.vyr.interface_tables` = 8 B, `.data` = 0 B,
`.bss` = 8 B, `.vyr.noinit` = 3,572 B, `.stack` = 4,096 B (static reservation;
high-water stack usage is not physically measured).

## Physical measurement results (Teensy 4.1, O2 — awaiting owner input)

| ID | Workload | Status | C cycles (median) | Vyr cycles (median) | Vyr / C (%) | Checksum |
|---:|---|---|---:|---:|---:|---|
| 0 | DWT overhead | Pending | — | — | — | — |
| 1 | Integer arithmetic | Pending | — | — | — | — |
| 2 | Floating-point arithmetic | Pending | — | — | — | — |
| 3 | FIR filtering | Pending | — | — | — | — |
| 4 | Multichannel audio mixing | Pending | — | — | — | — |
| 5 | Array / slice traversal | Pending | — | — | — | — |
| 6 | Dispatch | Pending | — | — | — | — |
| 7 | Native atomics | Pending | — | — | — | — |
