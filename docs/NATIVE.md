# Native interoperation

C-015 implements LANGUAGE §§10.4, 11.2 and 14.6–14.9 on the
`thumbv7em-unknown-none-eabihf` Cortex-M7 target. Eligible boundaries
are static scalar methods. The target triple and LLVM backend select
AAPCS32 VFP. Narrow signed and unsigned integer parameters and results
carry explicit LLVM `signext` or `zeroext` attributes. LLVM selects core
register pairs, VFP registers, stack arguments and preservation for
compiled functions. Standalone assembly authors follow the same ABI.

External declarations and definitions are matched by exact symbol and
signature across the reached modules. Native data and callable definitions
share the native symbol namespace. Direct executable addresses of native,
external and standalone assembly methods relocate to the Thumb symbol.
Linker-address constants remain symbolic through static initialization.
Native calls execute ordinary Vyr aspects and deferred calls use the same
ABI as direct calls.

The compiler retains required native and explicitly placed symbols through
LLVM optimisation, including the entry and panic boundaries. The smoke
harness routes initialized statics through `.data` and readonly data
through `.rodata`. Its no-init sections are outside startup clearing and
copying. Static placement currently uses checked `.data.*`,
`.rodata.*` and `.vyr.noinit.*` families. An arbitrary linker/startup
layout needs its own verification. A retained link marker rejects combining
objects generated from separate Vyr source graphs. Linked Vyr modules
should be compiled together because private layouts, dispatch slots and
completion conventions are assigned across the graph. Independent C and
assembly inputs use the native ABI.

## Floating-point policy and LTO

The manifest accepts three independent options under `floatingPoint`.
All default to false.

| Option | Effect |
| --- | --- |
| `flushToZero` | Numeric inputs and rounded floating results are checked for subnormal encodings and flushed to signed zero. Copies, reinterprets, sign-bit negation and bitwise atomic operations preserve representations. Generated arithmetic does not change the FPSCR. |
| `contract` | Permits LLVM contraction on eligible floating arithmetic. |
| `reassociate` | Permits LLVM reassociation on eligible floating arithmetic. |

Ordinary constant evaluation uses target-width operations in expression
order, with the selected FTZ policy and canonical quiet NaNs
`0x7fc00000` and `0x7ff8000000000000` for FP arithmetic. It does not
contract or reassociate required expressions. Explicit FMA is fused.
Runtime still needs the strict platform FP environment since FTZ is
implemented in the compiler rather than by setting hardware FZ. The
execution environment owns its preservation across calls and interrupts.
[Arm Cortex-M7 FPU modes](https://support.arm.com/documentation/ddi0489/b/floating-point-unit/fpu-functional-description/modes-of-operation).

For source firmware, `"lto": true` passes LLVM bitcode to LLD with
Cortex-M7 floating-point features on generated methods. The retained
`output.o` is bitcode in this mode. Inspect final machine code in the
linked ELF. The retained textual IR and target assembly are separate
inspection outputs.

## Witnesses

The [native witness](../examples/teensy41-native/README.md) links independently
compiled C and assembly. It checks narrow values, register pairs, stack
arguments, mixed floating arguments and results, callee-saved r4–r11 and
d8–d15, and call-boundary stack alignment. It also checks aspect delivery,
deferred native calls, Thumb addresses, symbol retention and static
relocations. The [floating witness](../examples/teensy41-floating/README.md)
checks strict and FTZ numeric behavior without flushing copied values.
On 30 December 2026 the user confirmed solid orange pin 13 LEDs on
a physical Teensy 4.1 at O0 and O2 for the native witness and both strict
and FTZ floating-point configurations (six successful runs). This covers
the exercised ABI, assembly, aspect and deferred native-call cases
and floating-point policy behavior, not all ABI signature classes or
FP context preservation under nested interrupts. O2 LTO has separate
artifact verification; physical LTO execution is not claimed. The full
native caller matrix, platform-context preservation and additional
section/startup configurations remain C-016 work.
