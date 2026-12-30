# Classes, constructors and embedded composition

C-012 adds [persistent and allocator-backed construction and explicit release](ALLOCATORS.md).

C-011 extends this root-class model with [inheritance and interface dispatch](DISPATCH.md). The root layout and hardware observations below record C-010. The C-011 multi-module dispatch witness has also passed on physical Teensy 4.1 hardware at O0 and O2.

C-010 supports ordinary and standalone final root classes alongside
existing static classes. Imports preserve the declaration's nominal
identity. Static and instance members share a namespace. Static access
uses the declaring class. A private or protected instance member requires
direct `this` in the declaring class. Getter and setter access checks
are independent. Properties have no backing storage and an assignment
invokes only the setter, with the receiver captured before the RHS.

## Representation and calls

A reference is four bytes on Cortex-M7. Copying a reference preserves
identity and never copies the complete object. A readonly reference slot
protects the slot. Mutation of a designated object follows the permissions
of its fields. `addr` of a reference produces the complete object address.
An individual volatile reference slot uses a single word operation.

The shared representation service holds both the reference representation
and complete object size/alignment. An ordinary root begins with a
four-byte descriptor binding. A standalone final root has no header.
Fields follow in declaration order with natural or explicitly strengthened
placement alignment. The final size includes tail padding and has a
positive minimum. Reference cycles are independent of object layout.
Embedded containment and representation-query cycles are diagnosed.

The linker emits immutable class dispatch tables in `.vyr.descriptors`.
Each public or protected overridable instance method or accessor occupies
a compiler-assigned slot. Dispatch loads the slot from the receiver's
descriptor in constant time. Private methods, explicit final methods and
methods on standalone final roots use direct calls. The descriptors contain
dispatch entries only. The internal calling convention passes the thin
receiver as the first source argument, following the private output buffer
in aggregate-returning methods.

## Construction and lifetime

A local construction site reserves aligned object storage in the method
frame. The descriptor is established before constructor argument evaluation,
then the constructor runs declaration initialisers in order and executes its
body. A root without an explicit constructor or embedded fields receives
an implicit public constructor. Locally constructed objects have lexical
duration. Fixed frame reservations let loop iterations reuse storage after
each iteration's lifetime ends, while recursive invocations have separate
frames. Returning a direct local construction produces a lifetime warning.

Direct assignments in the declaring constructor can initialise readonly
fields and their inline constituents. This permission stays with direct
`this` and does not pass through another object reference, a binding, or an
accessor. Partial construction and escape remain governed by source-level
lifetime rules.

Embedded fields store complete objects inline. Embedded arrays use
`OBJECT_SIZE` stride regardless of stronger placement of the array base.
One outermost `construct` is required for every embedded field. A constructor
cannot complete normally before these statements, and a direct embedded
reference cannot be evaluated before its construction. Arrays capture
constructor arguments once and initialise elements in increasing index order.
Indexing returns an ordinary reference and value iteration copies references.
The embedded array itself cannot be copied, rebound, sliced or filled.

## Verification and limits

| Authority | Covered behaviour |
|---|---|
| LANGUAGE.md §§9.1–9.3, CV-08–10 and CV-19 | Reference identity and aliasing, class categories, private instance access, field and property semantics |
| §§9.4–9.5 and 10.6, CV-23 and CV-25–30 | Constructors, readonly initialisation, local duration, containment cycles, inline fields and arrays, argument capture, required diagnostics and lifetime classification |
| §9.9, CV-37–42 and final V1 reconciliation | Thin references, reference and object representation queries, descriptor placement, dispatch and volatile reference slots |

The clean .NET 10 Release build completed with zero warnings and errors.
Restore used the cached packages with NuGet audit disabled because the audit
endpoint was unreachable. All 422 xUnit cases passed, including the opt-in
toolchain cases. The sandbox blocked the test CLI named pipe, so verification
used the xUnit in-process runner.

The O0 and O2 tests build ARM objects and linked ELF/HEX images, check
descriptor sections and indirect ARM calls, and run the same source witness
on a host-retargeted executable. The host harness uses a low-address thread
stack and a non-PIE image to preserve 32-bit references. The witness checks
ordinary and final objects, aliased mutation, instance accessors, explicit
and implicit construction, embedded order, reference arrays and slices,
recursion, and repeated loop construction. Host execution and ARM inspection
are separate from physical execution. Both ELF images have a 12-byte,
four-byte-aligned read-only descriptor section and no undefined symbols.
Raw and optimised LLVM IR passed verification, raw stack reservations occur
in method entry blocks, and repeated builds produced byte-identical HEX
at each optimisation level.

Inheritance, overrides, abstract classes, interfaces, and interface tables
are covered by the [C-011 dispatch record](DISPATCH.md). The
[C-012 allocator record](ALLOCATORS.md) covers persistent and allocator-backed
construction, raw reservations, replacement and release. Voidable
reference contracts and later language facilities remain deferred. No runtime
ownership or lifetime tracking is required for the implemented model.

The [Teensy class witness](../examples/teensy41-classes/README.md) has
passed user-confirmed physical verification at both optimisation levels;
see the acceptance record below.

## Hardware acceptance — C-010

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-classes/main.vyr`, using
`vyr.O0.json` and `vyr.O2.json`.

Following the manual build and flash instructions, the user confirmed
that both tests passed.

| Optimisation | Host execution and ARM artifact verification | Physical witness execution |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The source witness checks independent and aliased objects, constructor
initialisers and readonly field assignment, descriptor dispatch, instance
methods and properties, implicit construction, thin-reference forwarding,
volatile reference-slot access, reference arrays and slices, nested
embedded objects and embedded arrays with strengthened base alignment,
single evaluation of embedded constructor arguments, ascending construction
order, recursion and repeated construction over 500 loop iterations.
The existing platform success signalling is unchanged.

The representation assertions include a four-byte Counter reference and a
12-byte complete Counter object, a two-byte headerless Cell and a one-byte
empty final Tag. Separate native tests inspect the read-only descriptor
section, indirect calls and volatile word operations. The physical witness
establishes successful execution of the supported code as a whole, rather
than independently proving every emitted representation or instruction.

**C-010 physical smoke acceptance is complete.** The recorded clean
Release build, 422 passing automated cases, host execution, IR verification,
ARM artifact inspections and reproducible HEX are unchanged. No further
automated test run is claimed. Exact LED states, target stack measurements
and instrumented execution traces were not separately reported.

Inheritance, overrides, abstract classes and interfaces were deferred at
C-010 and are now implemented within the C-011 subset; persistent and
allocator-backed construction, replacement and release were deferred at C-010
and are implemented within the C-012 subset. C-012R and full M4 acceptance
remain pending. Exhaustive
object layout, lifetime, native ABI and performance conformance remain
subject to later verification.

See the [roadmap](../ROADMAP.md#c-010-physical-hardware-acceptance) and
[semantic acceptance notes](SEMANTICS.md#hardware-acceptance--c-010).

## Hardware acceptance — C-011 class integration

On 30 December 2026, the user confirmed successful physical O0 and O2
execution of the C-011 multi-module dispatch witness. This extends the
C-010 root-class result with a three-level hierarchy, base-prefix layout,
derived construction sequencing, concrete-class dispatch during base
construction, virtual properties, explicit overrides, a sealed override,
direct super calls, interface participation, and an embedded derived object.

The separate C-011 automated record contains 456 passing cases. Its ARM
metadata and call inspection and host-retargeted results are distinct
from the physical witness. No additional automated run or measured
target dispatch latency is claimed.

**C-011 physical smoke acceptance is complete.** See
[DISPATCH.md](DISPATCH.md#hardware-acceptance--c-011) for the full
record. The C-010 evidence above remains unchanged. Explicit memory
providers and release were deferred at C-011 and are implemented within
the C-012 subset; C-012R and M4 remain pending.

## Hardware acceptance — C-012 class integration

On 30 December 2026, the user confirmed that both O0 and O2 C-012
allocator firmware tests passed on physical Teensy 4.1 hardware.

The witness extends the local and embedded class results with repeated
persistent construction, allocator-backed ordinary and derived objects,
allocator instance construction and release, exact complete-object
size and alignment requests, and release via base and interface
references. Failure suppresses construction effects, and a handler
can yield an existing compatible object reference.

The 494 passing automated cases, host-retargeted execution and ARM
artifact checks are previously recorded C-012 evidence; no additional
automated run is claimed. The result confirms the witness as a whole.
See [ALLOCATORS.md](ALLOCATORS.md#hardware-acceptance--c-012) for the
full acceptance record. General voidability and failure/defer integration,
C-012R and final M4 acceptance remain pending.

## Voidable references

C-013 adds explicit voidable reference fields, parameters, getters and
absence-aware setters. Optional references use the existing thin pointer
representation and zero for absence. Presence tests do not refine the
reference type. See [FAILURE.md](FAILURE.md).

## Signal layout and construction

Instance signals contribute fixed aligned storage to object size and
establish empty headers in member order at the declaring construction
level. Inherited signals retain their original offsets. See
[SIGNALS.md](SIGNALS.md).
