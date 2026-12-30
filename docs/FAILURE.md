# Voidability, recoverable failure, panic and defer

C-013 implements these operations for the source compiler and the Teensy 4.1
target. LANGUAGE §§8–11 and 14.9 define their semantics. The representations
below describe the compiler's internal ABI.

## Error values and absence

A complete error is nominal, with a four-byte identifier at offset 0 and a
four-byte `usize` payload at offset 4. Its separately nominal `E.ID` uses the
declared `u32` values. The compiler checks reserved names, duplicate names
and values, implicit numbering overflow and nominal identity. Error
construction, comparison and eligible by-value storage use the same
machinery for declared errors and `AllocationError`. Projection of `id`
and `data` is readonly even when the containing error may be replaced.

Ordinary and voidable object references are four bytes with four-byte
alignment. Only the voidable contract interprets zero as absent.
Voidable complete errors use a one-byte presence flag, three bytes of
padding and the eight-byte error value, for size 12 and alignment 4.
A present error with both fields zero has its flag set. The same tagged
scheme for other voidable callable value results places the payload at
its natural alignment. Presence tests do not refine later expression types.

## Callable completion and handlers

An ordinary voidable callable returns its reference word or writes its
tagged result to the ordinary aggregate-result pointer. A failable
callable returns an LLVM `i1` and takes a leading pointer to caller-owned
completion storage. True selects the successful payload, if any, and
false selects the declared complete error. The caller allocates storage
large and aligned enough for either payload. For a voidable failable
callable, successful absence is encoded in the successful payload, so
failure, absence and success remain distinct.

This ABI applies to direct, virtual, interface and static callable-reference
calls in a compilation. Function, override and interface contracts compare
the full parameter and result types and exact nominal failure type. It
preserves the C-012 allocation convention, including successful allocation
at address zero. The completion ABI is internal to Vyr.

The binder requires explicit failure handling and validates the ordered
`void` and `failed` siblings. Value-consuming handlers require a yield on
every continuing path. Non-consuming handlers can fall through. Named
failure bindings are readonly, addressable copies scoped to their handler.
Allocator-backed construction resolves a grouped provider expression before
invoking `allocate`. A failure in evaluating the provider or a transfer from
its absence handler skips the acquisition.

## Cleanup and fatal containment

The lowerer captures receiver or callee, arguments, and deferred release
operands at registration. Each lexical block retains its compile-time
cleanup depth. An exiting edge emits the applicable suffix in reverse
registration order. Consequently, each executed loop body and recursive
activation has its own effective registrations without adding a native
registration runtime.

Return, yield and fail capture their outgoing values before emitting
cleanup. Defers and pending deallocations use the same ordered list.
Abandoning an acquisition emits inner defers, deallocation of the captured
base through the captured provider, then the applicable outer defers.
Panic bypasses all of these. The ordinary return and failure exits provide
the integration point for C-014 aspect exit hooks.

The retained native `__vyr_panic(u32, address)` normalizes unknown reason
codes and supplies zero message fields. The explicit raise path retains
UTF-8 bytes with their exact byte count, including embedded NUL, and
currently supplies zero for the unavailable code location. Both paths enter
the designated non-returning handler with the four-field `PanicInfo`.
The emitted code uses no unwinder.

## Verification and scope

| Specification and vectors | Coverage |
| --- | --- |
| §§8.8–8.9, 10.6–10.7 and 11.5, CV-17, CV-18 and CV-49 | Positive and negative binding tests, host event trace at O0/O2, ARM checks for sibling outcomes, provider capture, deferred release, recursive and loop exits, and interleaved deallocation |
| §§11.4–11.5, CV-11, CV-12, CV-49 and CV-60.2 | Error numbering and conversions, exact nominal contracts, zero-valued present errors, presence checks, readonly bindings, thin reference storage and rejection of voidable error elements |
| §§11.6 and 14.9, CV-07, CV-21, CV-46 and CV-60.2 | Existing native boundary and panic classification regressions, byte-level message check and positive panic witness that requires both cleanup forms to be skipped |

The Release build passed without warnings. The managed suite passed 488 tests
and skipped 41 opt-in cases. The full LLVM/toolchain suite passed all 529.

The [normal witness](../examples/teensy41-failure/README.md) and
[panic witness](../examples/teensy41-panic/README.md) were built twice at each
of O0 and O2. The ELF and HEX files matched across each pair. Native inspection
found no undefined ELF symbols. Cortex-M7 emulation with Unicorn 2.1.4 entered the linked images
through `__vyr_entry`. The normal witness returned zero and the fatal witness
wrote the LED set register after checking the panic packet and skipped cleanup.
The subsequent physical boot and LED results are recorded below.

Native interoperation, including eligible deferred native, external and
standalone assembly calls, was subsequently implemented in C-015.
The representative native witness passed on hardware at O0 and O2.
The full native caller matrix remains C-016 work; separately compiled
Vyr source graphs are not supported for linking together. See
[NATIVE.md](NATIVE.md).
Signal operations and aspect hooks are documented in C-014. The regressions exercise
representative paths and outcome classes. They do not exhaust the conformance
vectors or establish the behaviour of undefined source operations.

## Hardware acceptance — C-013

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witnesses:** `examples/teensy41-failure/main.vyr` and
`examples/teensy41-panic/main.vyr`, each with O0 and O2 configurations.

The user confirmed “**Solid orange pin 13 LED** for all builds.”

| Witness | O0 physical | O2 physical |
| --- | --- | --- |
| Normal failure and defer | Pass | Pass |
| Fatal panic and cleanup bypass | Pass | Pass |

The normal witness exercises the distinct completion outcomes,
voidable storage and elements, zero-valued present errors,
provider resolution, deferred capture and release, loop and recursive
completion and lexical ordering of cleanup around abandoned acquisitions.
The panic witness deliberately enters the fatal handler during
initialization of an acquired object. Its success LED requires the
expected explicit panic reason, unavailable location, four retained
UTF-8 bytes (including NUL), a trace showing initialization was
interrupted, one acquisition and zero deallocations. Neither pending
defer may execute.

**C-013 physical smoke acceptance is complete.** All four successes
supplement the previously recorded clean Release build, 529 automated
passing cases, native artifact inspections, reproducibility and
Cortex-M7 emulation. The user reported the LED result, not instrumented
traces, measured timing, exhaustive failure cases or stack usage.
No additional automated test run is claimed. C-014/C-015 boundaries
and C-016 conformance obligations are unchanged.

## Aspect hooks and signal errors

C-014 runs after hooks following method-local cleanup and before
delivering the captured completion (ordinary, absent or failed).
Panic bypasses pending cleanup and subsequent hooks. Signal add
and remove use the existing explicit error-handler machinery;
structural mutations during active dispatch and dispatch-depth
overflow are fatal panics, not recoverable failures.

On 30 December 2026 the user confirmed solid orange pin 13 LEDs for
all five C-014 witnesses at O0 and O2. The aspect panic witness
checks before-hook and method-body execution with skipped method-local
defer and after hooks. The signal mutation witness verifies that a
structural mutation panics after operand evaluation rather than taking
the recoverable capacity-failure path. The signal depth witness verifies
the overflow panic after exactly 255 deliveries. Normal aspect and
signal witness runs also passed at both levels.

These physical results extend the scoped C-013 evidence but do not
exhaust panic or cleanup conformance. See the
[aspect hardware record](ASPECTS.md#hardware-acceptance--c-014) and
[signal hardware record](SIGNALS.md#hardware-acceptance--c-014).
The C-014 aspect diagnostic boundary remains assigned to C-016.
