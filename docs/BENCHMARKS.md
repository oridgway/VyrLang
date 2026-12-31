# C-016F — Teensy 4.1 Vyr vs Clang C Benchmarks

This document records the methodology, LED decoding protocol, host-side static
ELF analysis, and physical measurement results for
[examples/teensy41-benchmarks](../examples/teensy41-benchmarks/README.md).

**Physical verification completed on 31 December 2026:** the owner flashed
O0 and O2 firmware on Teensy 4.1. All seven workload correctness checks
passed at both levels. Cycle counts below are decoded from GPIO captures.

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
  Each benchmark checks exact Vyr == C return-value equality (bitwise for
  `f32`) before timing. This is not exhaustive input-domain testing or
  element-by-element validation of DSP output buffers. Both implementations are warmed up once, then measured across **9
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

Historical measurement from `build/teensy41-benchmarks-O2/vyr-e37809cf383947fca9d213499febdfc1/firmware.elf`, before timing-harness hardening. The code/section sizes have not been remeasured for the physical benchmark firmware:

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

## Physical measurement results (Teensy 4.1, O0 and O2)

Recorded on 31 December 2026 with the hardened harness. Capture the
existing GPIO bus using a 3.3 V-compatible logic analyser and common
ground. Sample the stable middle of each pin 13 high interval, identify
the three short all-high synchronisation pulses, and decode 26 payload
nibbles. Verify the XOR and encoded integer ratio.

Across four captures, all **32 complete frames** passed their XOR
checksum and integer ratio checks. Every workload status was `00` at
both optimisation levels. The two complete O2 reports matched exactly;
these are repeat transmissions of stored medians, not independent trials.
Partial frames and short transition glitches were excluded. Raw CSV
captures are not required in the repository. The decoded records below
preserve the measured counts and reported checksums.

### O0

| ID | Workload | Status | C cycles | Vyr cycles | Vyr/C (%) | Checksum |
|---:|---|---|---:|---:|---:|---|
| 0 | DWT overhead | Pass | 957 | 957 | 100.00 | `64` |
| 1 | Integer arithmetic | Pass | 11754 | 13869 | 117.99 | `A8` |
| 2 | Floating-point arithmetic | Pass | 9021 | 9117 | 101.06 | `C7` |
| 3 | FIR filtering | Pass | 114864 | 197700 | 172.12 | `9D` |
| 4 | Multichannel audio mixing | Pass | 15552 | 27819 | 178.88 | `8D` |
| 5 | Array / slice traversal | Pass | 11019 | 15591 | 141.49 | `73` |
| 6 | Dispatch | Pass | 13602 | 145266 | 1067.98 | `79` |
| 7 | Native atomics | Pass | 15804 | 12009 | 75.99 | `0A` |

A separate valid O0 frame recorded ID 2 as C = 9024, Vyr = 9117,
checksum `BA`. The table uses the later twice-observed value (9021).
Ratios are recomputed from the cycle counts, not the truncated integer
percentages transmitted by firmware.

### O2

| ID | Workload | Status | C cycles | Vyr cycles | Vyr/C (%) | Checksum |
|---:|---|---|---:|---:|---:|---|
| 0 | DWT overhead | Pass | 90 | 90 | 100.00 | `64` |
| 1 | Integer arithmetic | Pass | 3648 | 4611 | 126.40 | `20` |
| 2 | Floating-point arithmetic | Pass | 5991 | 5388 | 89.93 | `32` |
| 3 | FIR filtering | Pass | 32667 | 37818 | 115.77 | `BD` |
| 4 | Multichannel audio mixing | Pass | 8805 | 7581 | 86.10 | `95` |
| 5 | Array / slice traversal | Pass | 3660 | 4350 | 118.85 | `DF` |
| 6 | Dispatch | Pass | 96165 | 167562 | 174.24 | `7D` |
| 7 | Native atomics | Pass | 7650 | 9656 | 126.22 | `1B` |

### Interpretation and deferred investigation

Counts include measurement overhead (not subtracted). These specific
workloads do not establish general performance, worst-case execution time
or exhaustive correctness. O2 floating-point and audio mixing use fewer
measured cycles in Vyr. Other workloads use more. Static buffer access,
bounds checks and call contracts affect comparability.

**Dispatch anomaly (C-019):** dispatch takes more measured cycles at O2
than O0 in both languages (C: 13602 → 96165; Vyr: 145266 → 167562).
No cause is established. Inspect optimised IR, final linked ARM
disassembly, code and memory placement, cache behaviour, measurement
boundaries and equivalent indirect-call semantics; rerun independent
trials. Do not attribute the difference solely to Vyr interface metadata.

Exact stack high-water usage has not been measured, and historical host
artifact sizes are not a substitute for post-hardening ELF measurement.
Broader real-world performance, ABI and conformance qualification remain
C-019/C-020 work. C-016F physical benchmark acceptance is complete for
the scoped v0.5.0 development beta; v1.0.0 production readiness is not
established.
