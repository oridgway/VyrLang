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
address as lowering operands. Transfers release the affected reservations
inner-to-outer. The stack is a compiler structure and has no runtime
registration. Successful establishment removes the pending operation.
Panic bypasses cleanup. A failed allocation never registers a pending
reservation.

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
Panic during an incomplete acquisition. Physical verification is
pending for both firmware variants.

General user errors, voidability, general failable callables, provider
absence handlers and defer integration remain C-013 work. The cleanup
ordering infrastructure will need to interleave pending defers with
incomplete acquisitions when defer is enabled. Native interoperability
and platform-specific startup placement beyond the supported sections
remain separate. The baseline LLVM and ARM libgcc toolchain remains in
use. C-012R, licensing, physical M4 acceptance and the v0.4.0 release
gate remain pending.
