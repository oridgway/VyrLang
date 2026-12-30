# Storage providers, acquisition and release

C-012 adds local, persistent and user-defined allocator providers.
`Memory.local` uses the existing compiler-managed frame. An executable
`Memory.static` declaration or construction site has one private linker
reservation. Its initializer or constructor runs on every execution.
Persistent construction retires the previous object identity. There are
no runtime identity tokens. Executable persistent reservations and static
raw reservations use the Teensy no-initialisation section family.
Placement alignment does not change a type's representation or the size
requested from an allocator.

`Storage[N]` reserves bytes without establishing typed contents. Fixed
reservations work locally, in persistent storage and inline in classes
and allocators. Allocator-backed standalone reservations can capture a
runtime `usize` capacity. `SIZE`, `ALIGNMENT` and `addr` describe the
reservation without reading its contents. Raw reservations cannot be
copied, indexed, assigned or supplied as values. Writable typed mappings
can establish passive contents. An executable `[replace]` mapping changes
the contents lifetime after evaluation and checked slice representation
validation. It performs no implicit load, store or initialization. The
binder checks known bounds, typed origins, full coverage and readonly
restrictions. It tracks exact direct mappings in straight-line code.
Unknown origins and stale accesses remain governed by the source storage
contract. An empty replacement slice affects no contents.

## Allocator contracts and failure ABI

Static and instance allocator declarations must provide the exact
`allocate(usize, usize): address` contract with
`failable: AllocationError` and ordinary `deallocate(address): void`.
Instances use thin references and have no class header. Allocator methods
and properties are statically selected. The source program supplies the
allocation algorithm.

The compiler considers AllocationError a nominal value with two
four-byte fields, the distinct `AllocationError.ID` enumeration and the
`usize` payload. A failable allocation function returns a private LLVM
`i1` status and writes to a caller-supplied outcome buffer. A true status
selects the address word. A false status selects the error identifier
and payload. This keeps address zero independent of failure and leaves
the outcome layout private. Direct calls and managed acquisitions require
explicit `failed` handlers. A named handler binding is immutable. A
continuing value-producing handler yields a compatible replacement.
Passive and raw acquisition handlers must transfer control or fail to
complete normally.

## Sequencing and cleanup

Lowering captures capacity first and then the provider. It invokes
`allocate` with exact byte count and alignment. A failure branches to the
handler before any initializer or constructor argument executes. On the
success path object creation installs the concrete descriptor before
evaluating arguments. Passive initialisation writes the captured storage
directly. The new slot designates storage when establishment completes.

A pending incomplete acquisition records the captured provider and base
address in the lexical cleanup list. Transfers execute inner defers,
deallocate each abandoned acquisition and continue outer cleanup.
Successful establishment removes its pending operation. Panic bypasses
cleanup and failed allocation registers no reservation. Grouped
voidable and failable provider expressions resolve before allocation.
See [FAILURE.md](FAILURE.md) for the shared completion and cleanup ABI.

Explicit release captures the base address before evaluating the selected
provider and invokes `deallocate` with that address alone. Class, base,
interface and allocator references already carry the complete address.
The code does not load a class descriptor for release. Releasing storage
does not clear reference slots or release independent referenced objects.
Indirect invalid origins, stale references, wrong providers, backing
lifetimes and allocator ordering remain the caller's responsibility.

## Coverage and verification

| Authority | Evidence |
|---|---|
| LANGUAGE.md §§7.9 and 10.1–10.4, CV-24 and CV-60.1/.3 | Persistent site reuse, repeated initialization, raw capacity and placement, typed mappings and replacement |
| §§10.5–10.6 and 11.5, CV-24–25 and CV-38–42 | Exact allocator contracts, destination-first request capture, independent status and error payload, failure handlers and yielded references |
| §§9.9 and 10.7, CV-36 | Headerless instance allocators, allocator-backed objects and polymorphic release through thin references |
| §§10.6 and 11.6, CV-24 and final reconciliation | Nested abandoned-acquisition cleanup in reverse order and Panic bypass |

The clean .NET 10 Release build completed with zero warnings and errors
using cached packages and NuGet audit disabled. All 494 xUnit cases passed
with opt-in toolchain checks enabled. The sandbox blocked the test CLI
named pipe, so the full suite used the xUnit in-process runner.

The [Teensy allocator witness](../examples/teensy41-allocators/README.md)
uses Vyr-authored bounded allocators. O0 and O2 are checked through
host-retargeted execution, verified LLVM IR, ARM objects and linked
ELF/HEX. Both images have a 16-byte-aligned NOBITS no-initialisation section,
retain the class and interface metadata, and have no undefined symbols.
Repeated builds at each optimisation level produced byte-identical HEX.
A separate host fixture distinguishes explicit release from
Panic during an incomplete acquisition. Physical verification is now
user-confirmed for both firmware variants; see the record below.

General user errors, voidability, general failable callables, provider
absence handlers and defer integration were assigned to C-013. See
[FAILURE.md](FAILURE.md) for their implementation. Native interoperability
and platform-specific startup placement beyond the supported sections
remain separate. The original hardware acceptance used LLVM and ARM
libgcc. See the [C-012R toolchain record](TOOLCHAIN.md#11-c-012r-host-verification)
for the rebuilt witnesses and [completed post-migration hardware checks](TOOLCHAIN.md#12-c-012r--m4-physical-verification).

## Hardware acceptance — C-012

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-allocators/main.vyr`, using
`vyr.O0.json` and `vyr.O2.json`.

Following the manual build and flash instructions, the user confirmed:
“OK both tests pass.”

| Optimisation | Host execution and ARM artifact verification | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The source witness uses two bounded Vyr-authored providers: a static
Pool with aligned raw backing storage and a headerless Small instance
allocator. It verifies repeated persistent passive and object initialization,
stable persistent reservation addresses, aligned local raw storage,
explicit scalar and slice replacement, and zero-length replacement.
Acquisitions check exact requests of four bytes at alignment 16, six
bytes at alignment 2, and runtime raw capacity 13 at alignment 1. It
also checks allocator instance construction, one evaluation of a provider
per acquisition or release, and release through base and interface
references using the complete allocation address.

The witness observes AllocationError identifiers and payloads on
unsatisfied requests, confirms that a failed construction suppresses
constructor effects, yields an existing compatible replacement reference,
and verifies two nested abandoned reservations are deallocated exactly
once each in reverse order. A separate host fixture verifies that a
panic during an incomplete acquisition performs no cleanup. That panic
case is not claimed as part of the C-012 board test; C-013 adds a separate
physically verified panic witness.

**C-012 physical smoke acceptance is complete.** The previously recorded
clean Release build, 494 automated passing cases, host execution, ARM
artifact checks and reproducible HEX use the existing LLVM/ARM libgcc
baseline. No new automated test run, exact LED states or instrumented
target trace is claimed. The board result confirms the witness as a
whole, not exhaustive lifetime, allocator, ABI or failure conformance.

The later [C-013 implementation](FAILURE.md) covers general failure,
provider resolution and deferred cleanup. On 30 December 2026 the user
confirmed solid orange pin 13 LEDs for both the normal failure/defer
and fatal panic witnesses at O0 and O2. The normal witness checks
ordering of inner defers, abandoned acquisition deallocation and outer
defers, as well as deferred release and provider resolution. The panic
witness checks that both pending defers and the captured allocation's
deallocation are bypassed. These four successes are C-013 physical smoke
evidence, not exhaustive allocator or lifetime conformance. See the
[C-013 hardware acceptance](FAILURE.md#hardware-acceptance--c-013).

See the [roadmap](../ROADMAP.md#c-012-physical-hardware-acceptance)
and [semantic notes](SEMANTICS.md#hardware-acceptance--c-012).

## Composition on allocator methods

Aspects on `allocate` and `deallocate` execute when the allocator is
actually called, including deferred or incomplete-acquisition
deallocation. The exact request and completion ABI remain the same.
See [ASPECTS.md](ASPECTS.md).
