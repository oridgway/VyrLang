# Inheritance and dispatch

C-012 adds [polymorphic release](ALLOCATORS.md). Its lowering passes the complete object address to the chosen allocator without consulting dispatch metadata.

C-011 extends the class model with single inheritance, abstract classes,
explicit overrides, and nominal interfaces. The binder resolves bases and
interface names across participating modules before checking contracts. An
effective member view incorporates inherited methods and accessors. Static
lookup continues to use the declaring class. Visibility is checked against
each member's declaration and, for private or protected instance access,
the direct `this` expression.

## Representation

Derived objects preserve the full base prefix, including its trailing
padding and inherited field offsets. Direct fields and embedded objects
follow in declaration order. A final derived class or final interface
implementer retains the four-byte object header. A standalone final class
without interfaces has no header. Class and interface references remain one
four-byte word. Upcasts and eligible interface conversions preserve the
complete object address and need no pointer adjustment. Complete object
representation is an internal layout dependency for abstract bases. Source
queries for abstract and interface object size and alignment are rejected.

## Slot assignment and calls

For each class, resolution starts with the base class's slot list. A valid
override replaces that slot. A newly overridable method or accessor
appends a slot. A sealed override keeps its inherited slot. New statically
selected methods and accessors have no class slot. A getter and setter
are separate contracts.

The object header points to a stable anchor in the shared read-only
`.vyr.descriptors` section. Class dispatch slot `k` is at word offset
`-(k + 1)` from that anchor. The anchor word points to the concrete class's
interface table when it participates in any interfaces. Otherwise the
anchor word is zero.

The compiler assigns a dense whole-compilation index to every declared
interface method and accessor. The class's read-only
`.vyr.interface_tables` table maps each implemented index to the effective
concrete method or accessor, including eligible final implementations.
Unimplemented indices use zero entries and are unreachable through a valid
typed reference. Index assignments follow deterministic module and member
collection order. They are private to the compilation.

Class dispatch loads the descriptor and a fixed slot. Interface dispatch
loads the descriptor, then its table address, then a fixed slot. Neither
path depends on inheritance depth or interface count at runtime.
Function and table addresses are linker relocations. Objects contain no
per-interface data. Metadata contains dispatch entries only.

## Construction

Allocation installs the actual concrete descriptor before evaluating
constructor arguments. A derived constructor's pre-super statements and
arguments execute before its direct call to the base constructor. The
derived field initialisers then execute before the remaining derived
statements. A base constructor never replaces the descriptor, so its
virtual calls use the actual concrete implementation. Readonly
initialisation authority remains with the declaring constructor. Direct
`super` method and accessor calls bypass dispatch for that invocation.
Calls within the selected implementation use normal dispatch.

## Verification

| Authority | Coverage |
|---|---|
| LANGUAGE.md §§3 and 9.6, CV-31 | Imported bases and interfaces, complete base-prefix padding, cycles, protected access and exported contracts |
| §§9.4, 9.6 and 9.7, CV-32 and CV-34 | Constructor sequencing, base-call restrictions, actual-class dispatch, override exactness and sealing |
| §§9.3 and 9.7, CV-33 | Independent getter and setter overrides, direct super accessors and dynamic properties |
| §§9.8–9.9, CV-35 and CV-37 | Abstract fulfilment, inherited participation, multiple interfaces, final implementations, thin conversions and fixed slots |
| §§8.1, 9.5 and 9.9, CV-38–42 where applicable | Reference collections, argument sequencing, embedded derived objects, ELF sections and linker relocations |

The clean .NET 10 Release build passed with zero warnings and errors.
All 456 xUnit cases passed with the opt-in toolchain fixtures enabled.
Package restore used the local cache with NuGet audit disabled because the
audit endpoint was unreachable. The in-process runner avoids the sandbox's
named-pipe restriction.

The multi-module witness runs at O0 and O2 with host-retargeted execution
on a low-address stack. ARM tests inspect class and interface slot loads,
direct super calls, indirect branch instructions, read-only metadata
sections, function and table relocations, and resolved ELF symbols.
The witness checks receiver capture by changing the original interface slot
while evaluating a setter argument. Repeated builds produce byte-identical
HEX at each optimisation level.
Physical execution of the
[Teensy dispatch witness](../examples/teensy41-dispatch/README.md)
at both optimisation levels is now user-confirmed; see the acceptance
record below.

Voidable references, general recoverable-failure contracts, aspects, section
placement of individual methods and general native interoperability remain
outside this subset. Interface contract flags requiring those later
features are diagnosed. The [allocator record](ALLOCATORS.md) covers
C-012 acquisition and release. C-012R remains the runtime migration phase.

## Hardware acceptance — C-011

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-dispatch/main.vyr` and its imported
`contracts.vyr` and `instruments.vyr` modules, using `vyr.O0.json`
and `vyr.O2.json`.

Following the manual build and flash instructions, the user confirmed:
“Both builds work as expected.”

| Optimisation | Host execution and ARM artifact verification | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The witness constructs an embedded Leaf through a three-level hierarchy
and checks the pre-super, base and derived constructor trace and virtual
dispatch on the actual concrete class during base construction. It checks
abstract contracts, preserved base prefix and inherited offsets, a sealed
override, direct super method/accessor calls, virtual property getter and
setter dispatch, inherited interface participation and a standalone final
interface implementer. Class and interface conversions preserve the
complete object address; interface arrays and slices retain thin references.
The setter test changes the source interface slot during argument
evaluation and confirms mutation of the originally captured receiver.

Compile-time checks include four-byte Base and Readout references,
20-byte Middle and Leaf objects and an eight-byte final Gauge object
with a required descriptor header. Separate ARM artifact tests verify
the read-only descriptor/interface-table sections, fixed slot loads,
direct super calls, indirect branch instructions, function and table
relocations and resolved symbols. The physical witness establishes
successful execution as a whole, not independent proof of every
instruction or exhaustive representation, lifetime or ABI conformance.

**C-011 physical smoke acceptance is complete.** The clean Release build,
456 passing automated cases, host-retargeted execution, IR/native
inspection and reproducible HEX are previously recorded results. No
additional automated test run, exact LED states, instruction trace or
measured dispatch latency is claimed.

C-012 acquisition and release were deferred at C-011 and are implemented
within the C-012 subset. C-012R remains pending, as do complete voidability
and failure contracts, wider native interoperability, and full target and
performance verification. M4 has not yet been accepted.

See the [roadmap](../ROADMAP.md#c-011-physical-hardware-acceptance)
and [semantic notes](SEMANTICS.md#hardware-acceptance--c-011).

## Hardware acceptance — C-012 polymorphic release

On 30 December 2026, the user confirmed successful physical execution
of both O0 and O2 C-012 allocator firmware variants. The witness
allocates derived objects, dispatches through base references and releases
through base and interface references. In each release, it verifies that
the allocator receives the original complete-object address. The lowering
uses the thin reference itself; no descriptor lookup, size query or
provider metadata is required for release.

This extends C-011 physical dispatch evidence with explicit release,
without changing the descriptor or interface-table representation.
C-012 records 494 passing automated cases; no additional automated
run or measured dispatch/release latency is claimed.

See [ALLOCATORS.md](ALLOCATORS.md#hardware-acceptance--c-012). C-012R
and final M4 acceptance remain pending.

## Completion contracts

C-013 matches voidability and exact nominal failure contracts in override
and interface signatures. Virtual, interface and indirect calls use the
same internal result storage and status conventions as direct calls.
See [FAILURE.md](FAILURE.md).

## Selected implementation composition

Dispatch selects the composed implementation. A signal registration
retains its object identity and selected implementation address, so
matching can cross compatible base and interface aliases. See
[ASPECTS.md](ASPECTS.md) and [SIGNALS.md](SIGNALS.md).
