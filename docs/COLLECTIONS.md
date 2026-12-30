# Native collections and text

C-012 adds [allocator-backed array storage and replacement through mapped slices](ALLOCATORS.md).

C-011 adds interface references to eligible arrays and slices. Collection identity remains invariant across reference conversions. See [dispatch and representation](DISPATCH.md).

C-010 adds ordinary reference arrays and slices and [inline embedded object arrays](CLASSES.md).

The C-008 compiler recognises fixed arrays, qualified slice descriptors, and
inline strings. Constructed types use canonical element types and evaluated
extents or capacities, including across module imports. Multidimensional
extents are outermost first. Representation resolution uses the same dependency
tracking as nominal types and checks multiplication before recording a target
size. On Teensy 4.1 the layouts are:

| Value | Storage |
|---|---|
| `Array<T>[N]` | `N` contiguous elements at the stored size of `T` as stride, aligned as `T` |
| `view Slice<T>`, `writable Slice<T>` | Four-byte address followed by four-byte count, aligned to four bytes |
| `String[N]` | Four-byte occupied length followed by `N` four-byte scalar slots, aligned to four bytes |

Arrays and strings use the private aggregate calling convention from C-007.
Slice parameters and results use the same machinery to copy descriptor bytes.
Elements stay in their original storage. Slice descriptors can be rebound
locally, and reducing permissions requires explicit `view`. Static initial
states support literal-backed slices and constant ranges of static arrays.
Static collections declared `uninitialized` use the platform's
`.vyr.noinit` section.

Array literals initialise fresh elements in source order. Replacement stages
the RHS before writing to the captured destination. Nested copies retain
explicit layout padding. Checked indices are validated at the source width
before narrowing. Ranges capture the source descriptor first, evaluate
explicit endpoints, validate bounds, and then check address arithmetic with
wider intermediates. String indices and ranges read the live occupied length
after their explicit operands. Layout path classification reaches through
array selections and prohibits forming slices and qualified iteration bindings
from layout members, including empty ranges.

`forEach` captures address and extent once. A value iteration copies the
immediate element. Qualified iteration binds to that element subject to
permission and eligibility rules. The iteration body has its own transfer
boundary and `return void;` advances to the next iteration. `fill` captures
the receiver, evaluates its value once even on an empty slice, and writes array
leaves in increasing storage order.

String literals decode to Unicode scalar values and preserve embedded NUL.
String assignment and append validate capacity before modifying the destination.
A freestanding directional character move preserves overlapping sources,
including self-append. String equality uses an occupied character sequence
comparison. String character accesses invalidated by shrinkage remain a
lifetime rule. There is no runtime lifetime tracking.

## Verification

| Specification and vector families | Coverage |
|---|---|
| LANGUAGE.md §5, CV-58 | Nested exact array layout, unaligned access, rejection of slices and qualified iteration along layout member paths |
| §6.1, CV-05 | Constructed identity, multidimensional arrays, value copies, full-width indexing, empty ranges, descriptor capture and rebinding, permission checks, iteration and fill |
| §6.2, CV-06 | Scalar capacity and length, embedded NUL, constant indexing and equality, cross-capacity copy, self-append, live-length checks, literal-backed slices and capacity panic |
| §§7–8, §§11 and 13, CV-51 | Representation queries, named constant extents, static assertions, explicit slice forwarding, iteration control boundary and checked operations |

The clean .NET 10 Release build completed with zero warnings and errors.
All 373 xUnit cases passed with opt-in toolchain checks enabled. The
in-process runner ran the full suite because the sandbox blocked the
`dotnet test` named pipe. LLVM 21.1.8 and ARM libgcc 15.2.0 produced
byte-identical HEX on repeated builds at each optimisation level.

The O0 and O2 regression tests check LLVM verification, ARM object attributes,
ELF symbol resolution, the NOBITS no-initialisation section and Intel HEX
termination. Host-retargeted execution uses a non-PIE executable so static
slice bases fit the 32-bit descriptor. Separate host tests observe bounds,
range and capacity panic reasons and check that failed string capacity
operations preserve the destination. The host tests also exercise overlapping
array copies and check that string indexing and ranges observe the occupied
length after side-effecting operands. The derived address overflow guard is
inspected in IR. Physical execution of the
[Teensy collection witness](../examples/teensy41-collections/README.md)
at both optimisation levels is now user-confirmed; see the acceptance
record below.

C-009 extends collections with explicit slice mappings and volatile-qualified
access. The C-009 mapped-slice witness has also passed physical O0 and O2
verification; see the C-009 acceptance note below and
[storage access and verification](STORAGE.md). Ordinary object and interface
reference collections were deferred at C-008 and are supported within the
C-010/C-011 subset. Voidable-reference collections, complete errors and
general native ABI verification remain assigned to later phases.

## Hardware acceptance — C-008

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-collections/main.vyr` with the
`vyr.O0.json` and `vyr.O2.json` manifests.

Following the manual build and flash instructions, the user reported:
“Ok both tests seem to run fine.”

| Optimisation | Host execution and ARM artifact verification | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The source witness computes a signed multiply-and-sum using a nested
numeric array and checks preservation of the original values. It also
exercises writable and observational slices, slice return and local
rebinding, empty-slice fill evaluation, descriptor capture before an
index expression changes the static descriptor, value and qualified
iteration, Unicode scalar strings including embedded NUL, cross-capacity
copying, self-append, literal-backed character slices and writing previously
uninitialised static array storage. Startup indicates success after the
source entry returns zero.

**C-008 physical smoke acceptance is complete.** Both reported firmware
tests passed. This confirms the collection witness as a whole at both
optimisation levels; exact LED states and instrumented target traces were
not separately reported.

The existing 373 passing xUnit cases and clean Release build are unchanged.
Host panic and overlap tests, IR overflow checks and reproducible HEX
are separate evidence. This board result does not independently verify
all bounds, range, capacity, lifetime, representation or native ABI
edge cases. No additional automated test run is claimed.

See the [roadmap](../ROADMAP.md#c-008-physical-hardware-acceptance)
and [semantic notes](SEMANTICS.md#hardware-acceptance--c-008).

## Hardware acceptance — C-009 collection integration

On 30 December 2026, the user confirmed that both O0 and O2
`examples/teensy41-storage/main.vyr` images ran successfully on a physical
Teensy 4.1 after the platform GPIO initialisation ordering fix. Both
reported a solid orange pin 13 success LED.

The witness derives the address of a static array, round-trips it through
`usize`, establishes a writable slice of three elements using explicit
`at` and `length`, writes through the slice, and observes the same storage
through an explicitly mapped ordinary view. A subsequent grouped writable
mapping is also observed through that view. This adds physical evidence
for the integration of C-008 collections with C-009 typed storage and
address operations.

The separate C-009 automated tests also cover empty mappings, invalid
counts, alignment, byte-count and exclusive-end overflow and
`InvalidSliceMapping` panic behaviour. Those cases are not claimed as
physical board tests. The C-008 and C-009 automated results remain 373 and
400 passing cases respectively, with no additional regression run
claimed after the platform fix. Full lifetime and target conformance
remain later verification tasks.

See [C-009 storage hardware acceptance](STORAGE.md#hardware-acceptance--c-009)
for the full startup correction and acceptance record.

## Hardware acceptance — C-010 and C-011 reference collections

The C-010 class witness passed physical O0 and O2 testing on 30 December
2026; it uses ordinary reference arrays and slices and an embedded array
of complete class objects. See [CLASSES.md](CLASSES.md#hardware-acceptance--c-010).

On the same date, the user confirmed that both O0 and O2
`examples/teensy41-dispatch/main.vyr` firmware builds worked as expected on
a physical Teensy 4.1. The witness constructs an Array of Readout references
from two unrelated implementing classes, forms a view slice and dispatches
through an element. It also uses an explicit array of Base references
containing a derived object and selects an interface result from distinct
implementations with the required context.

Class and interface reference elements remain four-byte reference values;
copying a collection copies its reference elements, not the complete
objects. Compatible element conversions do not imply array or slice
covariance. This physical evidence supplements the previous collection
and class witnesses. The recorded automated counts are 422 for C-010 and
456 for C-011; no additional automated test run is claimed.

See [DISPATCH.md](DISPATCH.md#hardware-acceptance--c-011) for the C-011
scope, native checks and remaining verification.

## Hardware acceptance — C-012 collection integration

On 30 December 2026, the user confirmed that both O0 and O2 C-012
allocator firmware tests passed on a physical Teensy 4.1.

The witness acquires an Array of three u16 elements through a Vyr-authored
allocator, verifies a six-byte allocation request with alignment two,
reads an initialized element and explicitly releases the allocation.
It also establishes a writable Array of u32 over raw bytes, fills it
and explicitly replaces its typed contents with a writable Slice of f32.
A subsequent zero-length replacement mapping does not affect the
established contents.

This adds physical evidence for allocator-backed collections as single
reservations and explicit replacement of mapped slices. The 494
automated passing cases, verified ARM artifacts and host results are
separate C-012 evidence. No additional automated test run is claimed.
See [ALLOCATORS.md](ALLOCATORS.md#hardware-acceptance--c-012) for the full
acceptance record and remaining limitations.

## Absence and error elements

C-013 supports ordinary complete-error array and slice elements, and
explicitly voidable reference elements with unchanged element stride.
Independently voidable complete-error elements remain prohibited.
See [FAILURE.md](FAILURE.md).
