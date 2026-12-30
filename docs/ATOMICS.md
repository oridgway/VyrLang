# Native atomics

C-015 implements LANGUAGE §§14.3 and 14.6.1 for the Teensy 4.1 target.
`Atomic<T>` binds a storage designation, captures its address, then
captures the value operands in source order. The operation uses the
existing location without a preliminary ordinary read or any storage
metadata. An observational location permits loads only.

| Operands on Teensy 4.1 | Width and alignment | Operations |
| --- | --- | --- |
| `i8`, `u8` | 1 byte | All integer operations |
| `i16`, `u16` | 2 bytes | All integer operations |
| `i32`, `u32`, `isize`, `usize` | 4 bytes | All integer operations |
| `boolean` | 1 byte | Load, store, exchange, strong compareExchange |
| `address` | 4 bytes | Load, store, exchange, strong compareExchange |
| `f32` | 4 bytes | Load, store, exchange, strong compareExchange, add/subtract and corresponding fetch forms |

The binder rejects unsupported types and operation combinations, invalid
permissions, volatile paths, layout-derived locations and statically
established invalid numeric locations. Dynamic region, alignment, lifetime
and access contracts remain the caller's responsibility.

## Ordering and lowering

`MemoryOrder` is a nominal one-byte enum. Ordering arguments must be
immediately evaluable. The default is sequentially consistent. The binder
enforces the operation/order matrix from §14.3.2 and rejects relaxed
fences. LLVM uses `monotonic`, `acquire`, `release`, `acq_rel` or
`seq_cst`, with the derived read ordering for compareExchange failure.
Fences use LLVM's full supported software synchronisation scope.

Atomics use exact-width volatile LLVM atomic operations. Volatility here
preserves observable operations and polling. The atomic ordering determines
synchronisation and processor ordering. Booleans are converted at the
boundary to and from canonical bytes. Floating load, store, exchange
and compareExchange use integer bit representations.

The LLVM compareExchange is strong. An explicit ARM CLREX intrinsic after
the instruction clears any local reservation left by the mismatch path
at O0. The compiler delegates exclusive-store retry to LLVM. FTZ float
arithmetic uses a bitwise compareExchange loop to apply the configured
signed-zero policy to each candidate while reusing captured operands.
The inspected binaries contain native exclusives and barriers with no
external atomic helpers.

## Board qualification

The [region witness](../examples/teensy41-atomics/README.md) places separate
objects in DTCM and OCRAM and uses 8-, 16- and 32-bit operations. The
[interrupt witness](../examples/teensy41-atomic-irq/README.md) pends SysTick
during a raw exclusive pair, checks reservation abandonment, then
stresses exact-width atomics and a one-shot release/acquire handoff under
periodic interrupts. Only this platform witness enables and masks
interrupts explicitly. Ordinary atomic operations have no such fallback.

The linker maps OCRAM at `0x20200000` and DTCM at `0x20000000`.
ELF checks verify distinct region symbols. On 30 December 2026 the user
confirmed solid orange pin 13 LEDs for both the RAM-region and interrupt
witnesses at O0 and O2 (four successful runs, with the interrupt witness
using reload `65535`). DTCM and OCRAM are physically verified for the
operations and memory configuration exercised by the region witness.
Emulation and instruction inspection alone cannot qualify RT1062 memory,
exceptions or cache behavior.
The platform must supply the required memory attributes and preserve
the execution context. DMA ownership and cache maintenance are separate
platform responsibilities. Nested interrupt and FPU-context interference
remain separate physical coverage.
[Arm Cortex-M7 exclusive monitor](https://support.arm.com/documentation/ddi0489/d/programmers-model/exclusive-monitor).

### Interrupt witness timing

The original O0 interrupt witness left pin 13 off with SysTick reload
`4095`. Increasing the witness reload to `65535` produced a solid orange
LED at O0 and O2. The likely explanation is excessive interrupt pressure
at O0; ISR timing and starvation were not instrumented, so the root cause
is not established. The adjustment is confined to the witness timing,
not the compiler or atomic semantics. The forced SysTick reservation
abandonment check, periodic atomic stress, release/acquire handoff and
exact final-count checks remain in place.

The supported qualification is not a guarantee of arbitrary interrupt
rates, DMA atomicity, cache coherency or every RAM mapping. Nested
interrupt and FPU-context interference remain C-016 hardware coverage.
See the [witness README](../examples/teensy41-atomic-irq/README.md).
