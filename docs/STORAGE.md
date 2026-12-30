# Storage access, addresses and qualifiers

C-012 adds [raw reservations, persistent placement, typed replacement and allocator-backed storage](ALLOCATORS.md).

C-010 adds [local objects and volatile thin-reference slots](CLASSES.md).
Extracting object identity from a volatile reference slot reads that slot once.

C-009 implements ordinary access bindings and explicit mappings for the
supported procedural value types. A binding slot contains one target-width
address. Lowering distinguishes a binding slot from its referent. An
explicit access expression can replace the address in a mutable slot. A
bare assignment through a writable binding captures the referent before
evaluating the RHS. Parameters accept explicit access expressions and keep
their address for the duration of the call. Writable-to-view forwarding
uses explicit `view` and keeps exact target identity and volatility.

`addr` evaluates the designator and performs no referent read. An address
uses target-width wrapping byte arithmetic and retains its distinct source
type. Static-duration and external linker addresses lower to symbol
relocations, including supported constant displacements and
`address`/`usize` round trips. The backend uses non-inbounds address
arithmetic and permits address zero in Vyr functions.

## Mappings and access checks

Explicit ordinary mappings capture the address once. Grouped mappings
designate their target for reads, writes and member access. The binder
checks directly identified typed storage, constant displacements,
constituents and access permissions. It relies on the programmer's
storage and lifetime contract where the origin cannot be established.
There are no runtime type tags or lifetime checks.

Explicit slice mappings evaluate the address and then the count. A count
must fit nonnegative `usize`. Nonempty mappings check element alignment
and use wider intermediates for byte count and exclusive end. Empty
mappings carry an address and count without an element alignment check.
Statically established representation failures are diagnostics. Dynamic
representation failures panic with `InvalidSliceMapping`. The checks
do not make incompatible typed storage or expired storage usable.

Readonly restrictions propagate through fields, elements and bindings.
Volatile operations lower to one LLVM volatile access at the required
width and alignment. The Cortex-M7 target supports 8, 16 and 32 bits.
Unsupported widths are rejected at the access, including in unreachable
code. Otherwise valid uninitialised 64-bit volatile declarations are
allowed. Compiler-placed fields need sufficient declared alignment.
Known misaligned accesses are diagnosed. Dynamic misalignment of an
ordinary volatile access is UB. Volatile bulk copies and fills are
rejected. Volatile accesses do not supply atomic or synchronization
semantics.

Explicit alignment applies to a storage reservation and leaves type
representation and array stride unchanged. The Teensy linker recognises
`.data`, readonly `.rodata`, and `.vyr.noinit` and their suffixed sections.
Uninitialised static storage lives outside startup copy and clear ranges.
Local uninitialised declarations emit no initialisation writes. Simple
warnings cover reliably detectable uninitialised reads. Neither binding
formation nor address extraction extends a storage lifetime.

## Verification

| Authority | Test evidence |
|---|---|
| LANGUAGE.md §§4.1, 5.3, 7.6–7.9 and 8.4, CV-58 and CV-60.1 | Binding and referent assignment, forwarding, aliasing, grouped mappings, typed displacement checks, readonly and layout-path restrictions |
| §§6.1.3 and 13.4, CV-05 | Empty mappings, invalid counts, alignment, byte counts and exclusive ends, with host observation of `InvalidSliceMapping` |
| §§10.4, 13.1–13.3 and 14.8, CV-60.3 | Forward static relocations, linker address round trips, named initialised and uninitialised sections, and ELF NOBITS |
| §§14.2 and 14.9 | Unsupported 64-bit volatile accesses, 8/16/32-bit loads and stores, repeated reads, discarded reads and volatile self-assignment |

The clean .NET 10 Release build completed with zero warnings and errors.
All 400 xUnit cases passed with opt-in toolchain checks enabled using
LLVM 21.1.8 and ARM libgcc 15.2.0. The sandbox blocked the test CLI named
pipe, so verification used the xUnit in-process runner. Repeated firmware
builds produced byte-identical HEX at each optimisation level. The opt-in
tests verify raw and optimised IR and inspect ARM machine code
for byte, halfword and word operations at O0 and O2. They run the RAM path
on a host-retargeted non-PIE executable with target-width static addresses.
The [Teensy witness](../examples/teensy41-storage/README.md) also reads the
GPIO7 direction register already configured by startup for digital pin 13.
Physical execution at both optimisation levels is now user-confirmed;
see the acceptance record below.

General raw reservations and typed-storage replacement, object-reference
lifetime rules, atomic operations and wider native interoperability remain
outside this implementation. Arbitrary linker section startup contracts
require platform support. Nonempty static slice mappings need a
representation the compiler can validate from a numeric address or known
static storage.

## Hardware acceptance — C-009

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-storage/main.vyr`, using
`vyr.O0.json` and `vyr.O2.json`.

| Optimisation | Host RAM path and ARM artifact verification | Initial physical result | Physical result after startup fix |
|---|---|---|---|
| O0 | Passed | Rapid pin 13 LED flashing | User-confirmed pass; solid orange pin 13 LED |
| O2 | Passed | Rapid pin 13 LED flashing | User-confirmed pass; solid orange pin 13 LED |

The initial images entered the platform failure indication. The witness
checks bit 3 of GPIO7_GDIR, but the original reset handler configured the
LED only after calling `__vyr_entry`. The correction adds a call to
`configure_led` before that entry call in
`platforms/teensy41/startup.S`. The existing post-success configuration
and busy-idle loop are unchanged. This establishes the GPIO prerequisite
before the witness reads the direction register and leaves the standard
success/failure indication intact. The exact original failure code was
not captured; no compiler or normative language change was required.

The user reported that the LED stayed solid after rebuilding and confirmed
both firmware tests passed. Successful execution covers the witness as a
whole: aligned no-init RAM, volatile byte, halfword and word access,
repeated and discarded reads and self-assignment, aliasing and rebinding,
writable parameter forwarding, address arithmetic and round trips,
explicit ordinary and slice mappings, static data and an external linker
address, and the read of the actual GPIO7 direction register.

**C-009 physical smoke acceptance is complete; M3 is achieved.** The
400 passing xUnit cases, clean Release build, reproducible HEX and native
artifact inspections are the previously recorded automated evidence. No
post-fix automated regression run, individual instruction trace or
independent red bootloader LED observation is claimed.

The physical result does not establish exhaustive lifetime, mapping,
alignment, volatile ordering, panic, section or native ABI conformance.
General raw reservations and replacement were deferred at C-009 and
are implemented within the C-012 subset. Atomic and wider native
interoperability remain C-015 work, and full conformance and
performance verification remain C-016 work.

See the [roadmap](../ROADMAP.md#c-009-physical-hardware-acceptance--m3),
[semantic notes](SEMANTICS.md#hardware-acceptance--c-009) and
[witness guide](../examples/teensy41-storage/README.md).

## Hardware acceptance — C-012 storage integration

On 30 December 2026, the user confirmed physical O0 and O2 execution
of the C-012 allocator witness on the Teensy 4.1. This extends the
C-009 storage witness with persistent reservation reuse and repeated
initialization, aligned raw reservations, non-initializing typed
replacement, allocator-backed passive storage and runtime raw capacity.

The witness observes exact allocation size and alignment independently:
four bytes at alignment 16, six bytes at alignment 2, and a 13-byte raw
reservation at alignment 1. It also verifies that raw reservation
metadata remains queryable after release without reading expired
contents. The zero-length replacement mapping affects no live contents.

The 494 passing automated cases, native inspections and host execution
are separate C-012 evidence. No post-implementation automated rerun is
claimed. This physical result is not exhaustive verification of stale
access, replacement coverage, lifetime or ABI rules.

See [ALLOCATORS.md](ALLOCATORS.md#hardware-acceptance--c-012) for the
full acceptance record. C-012R and final M4 acceptance remain pending.
