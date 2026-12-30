# Native collections and text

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
inspected in IR. Direct mappings that can supply invalid addresses remain
C-009 work. Physical execution is pending for the
[Teensy collection witness](../examples/teensy41-collections/README.md).

Explicit address mapping, general storage bindings and volatile collection
operations remain C-009 work. Object and voidable-reference collections,
complete errors and general native ABI verification remain assigned to
later phases.
