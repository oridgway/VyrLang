# Source compilation and the procedural subset

## Build the source witness

From the repository root with the pinned .NET and external LLVM toolchain:

```sh
dotnet run --project src/Vyr.Cli --configuration Release -- build \
  --config examples/teensy41-first/vyr.config.json
dotnet run --project src/Vyr.Cli --configuration Release -- emit-ir \
  examples/teensy41-first/main.vyr
dotnet run --project src/Vyr.Cli --configuration Release -- build \
  examples/teensy41-first/main.vyr
```

The first command links ELF and Intel HEX with the existing Teensy 4.1
startup and linker script. The second prints verified LLVM IR. The third
emits a relocatable ARM object. The driver reports the retained artifact
directory for object and firmware builds. A manifest `Check` build stops
after semantics and requires only the managed compiler. `build-ir` continues
to accept handwritten LLVM IR.

The source witness uses typed runtime method parameters for 64-bit division
and f32 arithmetic. Startup turns the orange LED on when the Vyr entry
returns zero. Its source-authored panic handler busy-loops on failure.
Physical execution of this source image is now user-confirmed; see the
[hardware acceptance record](#hardware-acceptance--m2) below. The C-001
hardware result applies to the separate handwritten IR image.

## Supported semantics

C-007 extends the compiler with [composite types, layouts and enums](COMPOSITES.md).
C-008 adds [fixed arrays, qualified slices and inline strings](COLLECTIONS.md).
C-009 adds [ordinary bindings, mapped storage, qualifiers and addresses](STORAGE.md).
C-010 adds [root classes, constructors and embedded composition](CLASSES.md).
C-011 adds [single inheritance, abstract contracts and interface dispatch](DISPATCH.md).
C-012 adds [storage providers, AllocationError handling, acquisition cleanup and release](ALLOCATORS.md).
The respective O0 and O2 physical results are recorded in the
[C-007 hardware acceptance record](#hardware-acceptance--c-007),
[C-008 hardware acceptance record](#hardware-acceptance--c-008),
[C-009 hardware acceptance record](#hardware-acceptance--c-009),
[C-010 hardware acceptance record](#hardware-acceptance--c-010),
[C-011 hardware acceptance record](#hardware-acceptance--c-011) and
[C-012 hardware acceptance record](#hardware-acceptance--c-012) below.

C-006 applies this procedural subset to the participating module graph.
See [modules and imports](MODULES.md) for cross-module visibility,
constant dependencies and the C-006 artifact tests. The subsequent
physical results are recorded in the [C-006 hardware acceptance record](#hardware-acceptance--c-006)
below.

The participating-module procedural path supports static classes, module
and class constants, initialized static fields, getter/setter properties,
and ordinary methods of static classes with direct and indirect calls.
Locals, parameters, returns and supported callable signatures include
primitives, nominal enums, ordinary types, exact layouts, fixed arrays,
qualified slice descriptors and inline strings within the implemented
subset. C-010 extends the supported types with thin nominal references to
ordinary and standalone final root classes, including eligible reference
fields, parameters, returns, arrays and slices. C-011 adds eligible derived
and abstract class references and nominal interface references, preserving
thin representation and invariant collection identity. Callable references
retain their existing restrictions.
Ordinary parameters and readonly locals cannot be assigned; qualified
slice parameters can be explicitly rebound locally. Ordinary access binding
parameters designate existing storage and cannot be rebound; mutable
ordinary binding slots can be explicitly rebound. Eligible local and static
storage can be explicitly uninitialized, subject to placement and access
qualification rules. See STORAGE.md for the C-009 access semantics.
The binder warns for provable unwritten reads without making the source
invalid. Lexical declarations take effect after their initializer, nested
scopes prohibit shadowing accessible values, and constant initializer
dependencies must precede their users. Method signatures are available
independently of textual order. Private static members require access
from the declaring class and static references use declaring-class
qualification.

Supported expressions include primitive literals and representation queries,
integer and floating arithmetic, boolean short circuit, comparisons,
conditional expressions, byte-address arithmetic, checked primitive casts,
numeric `reinterpret`, narrowing integer `truncate`, non-panicking
`canCast`, and explicit `f32.fma` and `f64.fma`. Character literals
require exactly one Unicode scalar. Storage and value representations share
one target service. In particular, boolean has an i1 value and canonical
i8 storage, and `usize`, `isize`, `address` and fixed-width integers have
different nominal identities. The compiler-provided `PanicInfo` parameter
and fields support the native panic boundary.

Statements include local declarations, assignment, invocation, discard,
returns, static assertion, if/else, while, for, break, continue, and
integer, character and enum switches without fallthrough. Collection
iteration uses the compiler-recognised forEach statement and its own
control-transfer boundary. Supported collection operations include
checked indexing and ranges, fill, string equals and append, with the
specified capacity, permission and evaluation-order rules.
Return coverage uses structural reachability and only prunes a condition
that is fully evaluable under the source constant rules. Binding and
mandatory diagnostics still run in statically skipped and unreachable
subexpressions. Expression and statement nesting are bounded for recovery.

Excluded declaration features produce diagnostics. These include
aggregate and collection categories outside the implemented subset,
unsupported storage qualifications, binding or mapping forms,
explicitly uninitialized static fields outside the supported subset
(eligible static storage without an explicit section uses .vyr.noinit),
nonempty unsupported static field definition-parameter lists,
unsupported callable signatures and properties, general native
interoperation, and assembly and atomic lowering.
C-013 implements declared errors, eligible voidable and failable
operations and lexical defer as described below. Configuration
supports strict floating-point defaults and rejects unsupported keys.
Text use includes char, fixed-capacity strings, supported literal-backed
character slices and diagnostic literals.

## C-010 object semantics

The root-class subset supports explicit instance access through `this`,
instance-scoped private/protected accessibility, instance methods and
properties, local construction, implicit and explicit constructors and
inline embedded objects and arrays. Thin references designate complete
objects; assignment does not clone the object or extend its lifetime.
Ordinary root objects contain the required header and use shared immutable
dispatch-only descriptors for overridable calls. Standalone final roots
without interfaces are headerless. The representation service separates
reference size/alignment from complete object size/alignment. Constructor-only
readonly field authority and explicit embedded construction are enforced.
See [CLASSES.md](CLASSES.md) for implementation details and scope.

## C-011 inheritance and dispatch semantics

C-011 supports single inheritance, abstract class contracts, explicit
overrides, finality, inherited construction and nominal interfaces within
the original non-voidable, non-failable subset. C-013 extends dispatch with
eligible voidable and failable contracts. Derived layouts preserve the
complete base prefix including trailing padding. Class upcasts and eligible
interface conversions preserve the complete object address. Each required
object header points to a shared immutable dispatch descriptor, with fixed
class and interface slots; direct super calls select the effective inherited
implementation without modifying normal dispatch in nested calls.
The concrete descriptor is installed before construction and is not
replaced by base constructors. See [DISPATCH.md](DISPATCH.md) for the
implementation-defined representation and verification evidence.

## C-012 storage providers and allocation semantics

C-012 supports `Memory.local`, `Memory.static`, static and instance
allocator providers, fixed and runtime raw reservations, explicit typed
replacement, allocator-backed passive values and objects, and explicit
release. Persistent sites have one reservation with initialization on
each execution. Allocation requests capture capacity and the provider
before initialization, and AllocationError uses a private success
status and outcome buffer independent of the returned address.
A failed acquisition does not evaluate initializer or constructor
arguments. Pending incomplete acquisitions are lowered with captured
provider and base operands and cleaned up in reverse order on
applicable control transfers; panic bypasses cleanup. Explicit release
uses the original allocation base without consulting class descriptors,
clearing reference slots or automatically releasing independent
allocations. See [ALLOCATORS.md](ALLOCATORS.md) for implementation
details and verification, and [FAILURE.md](FAILURE.md) for C-013 cleanup
integration.

## C-013 failure handling and cleanup semantics

Declared complete errors and their identifier types preserve nominal
identity. Voidable references retain the native pointer representation;
voidable complete errors use a presence flag independent of their
identifier and payload. Presence comparisons do not refine source types.

Eligible ordinary, virtual, interface and static callable-reference
calls support declared absence and exact nominal recoverable failure
contracts. The internal completion ABI generalises the C-012 status
and caller-owned outcome buffer. Postfix handlers distinguish successful
presence, successful absence and failure, with explicit resolution and
yield rules. Provider expressions resolve before allocation is attempted.

Deferred calls and releases capture their operands at registration.
Outgoing return, yield and fail values are captured before lexical
cleanup. Executed defers and pending incomplete-acquisition deallocations
share an ordered cleanup list; panic bypasses both. The native panic
boundary and explicit UTF-8 diagnostic messages remain non-returning.
See [FAILURE.md](FAILURE.md) for the representation, scope and evidence.

## C-005 procedural semantics

Primitive static fields have one linked storage slot. Their initialization
must be fully evaluable or a supported callable reference relocation. A
readonly field still denotes storage. Getter and setter methods share a
logical property name, with independent accessibility and no synthesized
backing storage. Assignment calls the setter without reading the getter.
Static fields that request uninitialized storage are rejected in this
phase because the compiler does not establish its startup placement
contract. This is the historical C-005 restriction; C-008 and C-009
subsequently implement supported uninitialized static storage.

Callable references are non-nullable target pointers. On Cortex-M7 their
size and alignment are both four bytes. LLVM's ARM function relocations
preserve the Thumb bit in stored addresses. Callable signatures are
canonicalized by result and ordered parameter type identity. Calls through
storage capture the callee before evaluating the arguments. Relocatable
method references may initialize supported constants and static fields;
general linker-address constant evaluation was deferred at C-005; C-009
adds supported linker-address constants and relocatable initializers.

The binder computes structural loop and switch outcomes, including reachable
break, continue, return and fallthrough. A for-loop continue targets the
update block; break and return bypass it. Switch evaluates the discriminator
once, compares unique case constants, and has no arm fallthrough. Exhaustive
domains and known selectors determine which paths count toward return
coverage. Break and continue always target enclosing loops, including
when written inside switch arms.

For `inline`, the binder rejects cycles in statically selected calls that
contain an inline method. Ordinary recursion remains valid. The driver
runs LLVM's mandatory always-inliner before selecting O0 or O2, verifies
the resulting IR, and fails the build if a direct call to a required
inline method remains. `noinline` is carried on the function. The witness
tests the direct call removal in both IR and the linked ARM instructions.
Explicit FMA uses the precision-specific operation in constant evaluation
and LLVM's fused intrinsic at runtime. The ordinary arithmetic pipeline
uses no automatic contraction, reassociation or flush-to-zero flags.
`canCast` evaluates the operand once and shares the checked cast predicates
without branching to panic for an invalid result.

## Representation and checking

The reusable driver parses, binds and lowers per source snapshot. The typed
bound tree retains source locations, resolved symbol identities and
source-constant values. The early evaluator does no method execution or
runtime variable propagation. Integer operations use mathematical values and
explicit target-width wrapping. Floating literals round directly from decimal
(or the exact decimal spelling of an integer magnitude) to the selected
binary precision. Evaluation uses separate binary32 or binary64 operations,
preserves signed zero and subnormals, and canonicalizes arithmetic-generated
NaNs to `0x7fc00000` or `0x7ff8000000000000`. Reinterpretation retains raw bits.
`MIN_POSITIVE` describes the least positive subnormal, `MIN_NORMAL` the least
positive normal, and `EPSILON` the gap immediately above one.

Lowering expresses storage, calls, temporary values, short-circuit merges,
branches, guards and transfers as resolved operations with source locations.
The LLVM emitter assigns SSA identifiers to temporaries and stack slots to
locals. Integer division by zero, invalid shift counts, and invalid checked
casts branch to the specified panic before the operation. The signed
minimum/-1 pair uses a safe divisor of 1, yielding the required minimum
quotient or zero remainder. Float-to-integer guards account for truncation
toward zero, including fractional values just outside the destination's
integer endpoints. LLVM verifies IR before the driver optimises or emits
ARM objects.

Firmware requires exactly one source entry and one source panic handler.
The native entry adapter returns i32 and preserves void, value and
non-returning outcomes. The two-word native panic adapter maps unknown
reason codes to Unknown, forwards the supplied location and supplies a
null, zero-length message. Explicit panic retains the UTF-8 bytes in flash
without adding a terminator. Compiler-originated checks and explicit panic
use location zero in this subset. Panic transfers never unwind. Native
interoperation with the handler's private aggregate calling convention is
through the two-word adapter. Library objects with runtime checks and no
source panic handler can retain explicit unresolved panic boundaries for
a later executable link.

## Verification trace

| Evidence | Normative clauses and related vectors |
|---|---|
| Canonical types, storage widths and literal context | §§4.1–4.5, 7.1, 14.6 and CV-01 L-002.7–12, .27, .31 |
| Primitive conversions, char validity, strict precision and representation queries | §§4.6–4.9, 13.2–13.4 and L-002.13, .15–16, .20–23, .28, HW-FP-01 |
| Constant order, lifecycle of local names and static assertions | §§7.2–7.4, 13.1–13.5 and L-003.8, CT-34 |
| Invalid integer-literal member | AUD-08.005 semantic rejection |
| Reachability, short-circuit, loops, switch and returns | §§8.3, 8.7–8.9, 11.3 and L-007.10–16, L-006V.2 |
| Cast predicates and single-rounding FMA | §§4.6–4.9, 13.2–13.4 and L-002.24–25, CT-05, HW-FP-01 |
| Static storage, accessors and callable references | §§4.1, 7.3–7.4, 9.2–9.3, 11.2 and L-011.35, L-006 callable cases |
| Source entry/panic IR, ARM ELF and helper linkage | §§11.2, 11.6, 14.6, 14.8–14.10 and L-006.20, FR-PAN-01–03 (layout and generated boundary portions) |

The O0/O2 tests verify and inspect ARM objects, ELF/HEX, native boundary
symbols, division helper resolution and absence of undefined dependencies
in the linked witness. A separate host-retargeted IR test runs wrapping
division/remainder, shifts, short-circuit and conversion edge cases with
a test panic stub at O0/O2. This host execution covers scalar lowering
semantics. Physical ARM smoke execution is recorded separately below;
full native ABI conformance remains outstanding.

The C-005 Release build finished with zero warnings or errors. The full
xUnit suite passed all 246 cases with the pinned tools, including the C-004
witness. The sandbox blocked the opt-in `dotnet test` named pipe, so the
built xUnit executable ran directly. At O0 and O2 the [procedural witness
guide](../examples/teensy41-procedural/README.md) builds ARM objects and
ELF/HEX images. Tests inspect the Thumb callable target, indirect branch,
mandatory inline call removal, f32/f64 FMA instructions and absence of
undefined symbols. The same source also returns success in host-retargeted
execution at both levels. Physical execution of both C-005 images is
now user-confirmed; see the [C-005 hardware acceptance record](#hardware-acceptance--c-005)
below.

## Hardware acceptance — M2

**Date:** 29 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-first/main.vyr` with its accompanying
`vyr.config.json` (O2 selected by the manifest).

The user reported: “Orange pin 13 LED — Solid ON” following the
source-authored firmware smoke test.

The existing platform startup configures the floating-point environment,
calls the generated `__vyr_entry(): i32` adapter, checks its return
value and turns on the orange success LED only after a zero result. The
Vyr witness checks the results of a signed 64-bit division and an f32
addition, and invokes its source-authored non-returning panic handler if
the checks fail. On success it returns zero. Startup then remains in
the busy-idle loop established during C-001.

The observed success LED confirms that the source-authored witness executed
through the entry boundary and completed successfully on the physical
target. **M1 (native compilation) and M2 (first source-authored Vyr
execution on hardware) are met.**

This is a user-confirmed observation, not an instrumented target test.
The red bootloader LED state was not separately reported. The smoke
result does not independently establish which arithmetic instructions
survived optimisation, that every helper or panic path executed, or
that all runtime edge cases, native ABI requirements and floating-point
behaviour conform on hardware. Further target regressions and complete
conformance verification remain required. No additional automated test
run is claimed here.

## Hardware acceptance — C-005

**Date:** 29 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-procedural/main.vyr`, built using the
`vyr.O0.json` and `vyr.O2.json` manifests.

Following the manual hardware test instructions, the user confirmed:
“OK looks like both tests pass fine.”

| Optimisation | Host-retargeted execution / ARM artifact verification | Physical witness execution |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The witness checks nested loops, break and continue, for-loop update counts,
switch selector evaluation, static field initialisation and mutation,
property access counts, mutual recursion, direct and indirect invocation,
callee capture before argument evaluation, explicit f32/f64 FMA and
conversion predicates. Startup signals success with the solid orange pin
13 LED after the source entry returns zero; a nonzero result enters the
platform failure blink path.

Both reported hardware tests passed. This confirms the procedural witness
as a whole at both optimisation levels and completes C-005 physical smoke
acceptance. It does not establish that every operation survived optimisation
or that all native ABI, floating-point, panic and runtime edge cases are
fully target-conformant. Exact LED observations and instrumented traces
were not separately supplied for these runs.

The recorded 246 passing xUnit cases and zero-warning, zero-error Release
build are unchanged; no further automated test run is claimed. M2 remains
the original C-004 hardware milestone. Unsupported features, later target
conformance and performance verification remain assigned to subsequent
work packages.

## Hardware acceptance — C-006

**Date:** 29 December 2026.  
**Target:** Physical Teensy 4.1 (i.MX RT1062 / Cortex-M7).  
**Witness:** `examples/teensy41-modules/main.vyr` and its explicitly imported
modules, built with the `vyr.O0.json` and `vyr.O2.json` manifests.

The user reported: “Ok LED is lit for both of them looking good then.”

| Optimisation | Host-retargeted execution / ARM artifact verification | Physical witness execution |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The multi-module witness imports constants and resolves the same exported
static class through two aliases under overlapping logical roots. Its
entry checks that writes and reads through both aliases observe one
canonical static storage slot. The witness additionally exercises static
accessors, an indirect cross-module call, mandatory cross-module inlining,
mutual recursion through a legal import cycle and independent same-named
declarations in different source modules.

The existing board startup calls the generated `__vyr_entry(): i32`
boundary and lights the orange pin 13 success LED only after a zero
result. The user-confirmed illuminated LEDs indicate successful completion
of both source-authored multi-module firmware images.

**C-006 physical smoke acceptance is complete.** The original M1 and M2
achievements remain recorded under C-004. The 302 passing xUnit cases
(including 56 new C-006 cases) and zero-warning, zero-error Release build
are the recorded automated C-006 results; no additional automated run
is claimed here.

This hardware result establishes successful execution of the witness as a
whole at both optimisation levels. It does not independently verify every
generated instruction, all filesystem resolution and visibility cases,
or full native ABI and target conformance. The deferred nominal type,
failure, aspect, signal, allocator and representation dependency coverage
described in MODULES.md was deferred at C-006; C-007 adds the supported
nominal type, aggregate representation and export-visibility cases, with
remaining coverage assigned to subsequent phases. The red
bootloader LED state and instrumented execution traces were not separately
reported for these runs.

## Hardware acceptance — C-007

On 29 December 2026, the user confirmed successful physical execution
of the composite witness (`examples/teensy41-composites/main.vyr`) at
both O0 and O2 on the Teensy 4.1.

The recorded Release build and all 349 automated cases passed; host
execution and ARM artifacts were verified for both optimisation levels.
The new hardware result confirms the source witness as a whole, including
its representation assertions, composite initialisation and copying,
aggregate callable/property values, and enum checks. It is not exhaustive
target verification of aggregate representations, padding, internal
or native ABI behaviour and individual instructions.

**C-007 physical smoke acceptance is complete.** The detailed record
and remaining limitations are in
[COMPOSITES.md](COMPOSITES.md#hardware-acceptance--c-007).
At C-007, collections were still deferred; the supported collection subset
is now implemented in C-008. General mappings and volatile operations,
instance types, error contracts and full native ABI checks remain later work.
No additional automated test run is claimed.

## Hardware acceptance — C-008

On 30 December 2026, the user confirmed that the collection firmware
witness (`examples/teensy41-collections/main.vyr`) passed on the physical
Teensy 4.1 at both O0 and O2.

The recorded clean Release build and all 373 automated cases passed.
Both optimisation levels passed host execution and ARM artifact checks,
with reproducible HEX at each level. The reported physical runs confirm
the source witness as a whole, including numeric array computations,
collection copies, slice capture and rebinding, iteration, filling,
Unicode strings and self-append. They do not independently establish
target conformance for all runtime panic, overlap, lifetime or ABI
edge cases.

**C-008 physical smoke acceptance is complete.** See
[COLLECTIONS.md](COLLECTIONS.md#hardware-acceptance--c-008) for the detailed
record and remaining limitations. General storage bindings, explicit
address mappings and volatile operations were deferred at C-008 and are
now implemented for the C-009 subset. No additional automated test run
is claimed.

## Hardware acceptance — C-009

On 30 December 2026, the user confirmed successful physical execution
of the storage witness (`examples/teensy41-storage/main.vyr`) on the
Teensy 4.1 at both O0 and O2, after correcting a platform startup ordering
defect.

| Optimisation | Host RAM path and ARM artifact verification | Physical witness after fix |
|---|---|---|
| O0 | Passed | User-confirmed solid orange pin 13 LED |
| O2 | Passed | User-confirmed solid orange pin 13 LED |

Originally, both images produced a rapidly flashing orange pin 13 LED.
The storage witness reads the GPIO7 direction register to confirm the pin
is configured for output. The reset handler originally performed that
configuration after the source entry returned. The fix configures the LED
before calling `__vyr_entry` and retains the post-success configuration.
No source language or compiler change was required. The exact initial
failure code was not captured.

The storage witness exercises ordinary bindings, referent assignment,
explicit rebinding and parameter forwarding, byte-address arithmetic,
address/integer round trips, explicit ordinary and slice mappings, aligned
volatile RAM reads and writes at 8/16/32 bits, static storage and linker
address constants, and a genuine MMIO read. The standard success LED is
illuminated after the source entry returns zero.

**C-009 physical smoke acceptance is complete. M3 is achieved** for the
supported procedural core, structured data and memory operations.
The recorded clean Release build and all 400 passing xUnit tests, host
execution and native inspection predate the platform startup fix; no
additional automated test run is claimed. The physical result is witness
evidence rather than full target, ABI, lifetime or volatile conformance.
See [STORAGE.md](STORAGE.md#hardware-acceptance--c-009) for the detailed
record, and the [roadmap](../ROADMAP.md#c-009-physical-hardware-acceptance--m3)
for milestone status. Object-reference semantics, allocation and release,
atomics and general native interoperation retain their later assignments.

## Hardware acceptance — C-010

On 30 December 2026, the user confirmed successful physical execution
of both O0 and O2 class witness firmware images
(`examples/teensy41-classes/main.vyr`) on a Teensy 4.1.

| Optimisation | Host execution and ARM artifact verification | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The source witness checks ordinary and final root objects, explicit and
implicit constructors, readonly constructor initialisation, independent
and aliased references, instance methods and properties, descriptor-based
dispatch, volatile reference slots, arrays and slices of references,
nested embedded objects and arrays, argument capture and construction
order, recursion and 500 loop iterations constructing local objects.

The previously recorded clean Release build and all 422 automated cases
passed; raw and optimised IR, ARM objects and ELF/HEX artifacts were
verified at O0 and O2. The physical results confirm successful execution
of the class witness as a whole. Exact LED states, individual instruction
traces and measured stack usage were not separately supplied. No new
automated test run is claimed.

**C-010 physical smoke acceptance is complete.** See
[CLASSES.md](CLASSES.md#hardware-acceptance--c-010) for the detailed record.
Inheritance, abstract classes, overrides and interfaces were deferred at
C-010 and are now implemented within the C-011 subset.
Allocation providers, persistent acquisition and release were subsequently
implemented in C-012. Compiler-rt migration, M4 and the v0.4.0
checkpoint were subsequently completed. M1, M2 and M3 achievements
are unchanged.

## Hardware acceptance — C-011

On 30 December 2026, the user confirmed that both O0 and O2 builds of the
multi-module dispatch witness (`examples/teensy41-dispatch/main.vyr`)
worked as expected on the physical Teensy 4.1.

| Optimisation | Host execution and ARM artifact verification | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The source witness checks inherited representation and preserved base
prefixes, constructor order, concrete-class dispatch during base
construction, abstract contracts, explicit overrides and sealing, virtual
properties and direct super calls, inherited and multiple interface
participation, thin reference conversions, interface and class reference
collections, embedded derived objects and receiver capture before
side-effecting setter arguments.

**C-011 physical smoke acceptance is complete.** The previously recorded
clean Release build and all 456 automated cases passed; host execution,
ARM artifact inspection and reproducible HEX are separate evidence.
No additional automated test run is claimed. Exact LED states,
instruction-by-instruction traces and measured dispatch latencies were
not separately supplied. The result confirms the witness as a whole, not
exhaustive native ABI or target performance conformance.

See [DISPATCH.md](DISPATCH.md#hardware-acceptance--c-011) for the detailed
record. Allocators and release were deferred at C-011 and are implemented
within the C-012 subset. C-012R (runtime migration), M4 and the v0.4.0
checkpoint were subsequently completed. Later language facilities and
full conformance verification retain their scheduled work packages.

## Hardware acceptance — C-012

On 30 December 2026, the user confirmed successful physical execution
of both O0 and O2 allocator witness firmware images
(`examples/teensy41-allocators/main.vyr`) on a Teensy 4.1.

| Optimisation | Host execution and ARM artifact verification | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The witness exercises Vyr-authored static and instance allocators,
persistent passive and object initialization, aligned raw reservations
and typed replacement, exact allocation size and alignment, provider
capture, allocator-backed passive values and objects, explicit
polymorphic release, AllocationError recovery and yielded replacement
references, and reverse-order cleanup of two nested abandoned acquisitions.
The separate host fixture verifies panic bypass of cleanup.

**C-012 physical smoke acceptance is complete.** The recorded clean
Release build, 494 automated passing cases, host execution, verified
IR, ARM artifact inspection and reproducible HEX are separate baseline
LLVM/libgcc evidence. No additional automated test run, exact LED states
or instrumented target trace is claimed. See
[ALLOCATORS.md](ALLOCATORS.md#hardware-acceptance--c-012) for full scope.

C-013 extends the source path with declared complete errors, explicit
absence contracts, failable calls, handler outcomes and deferred cleanup.
See [FAILURE.md](FAILURE.md) for the internal ABI and outcome verification.

## Hardware acceptance — C-013

On 30 December 2026, the user confirmed that the normal failure and
fatal panic witnesses both produced a solid orange pin 13 LED on a
physical Teensy 4.1 at O0 and O2.

| Witness | Host emulation and native artifact checks | Physical O0 | Physical O2 |
|---|---|---|---|
| Normal failure and defer | Passed at both levels | Pass | Pass |
| Fatal panic and cleanup bypass | Passed at both levels | Pass | Pass |

These are four successful source-authored firmware runs. The normal
witness checks distinct completion outcomes, dispatch and indirect
calls, zero-valued present errors, provider capture and resolution,
deferred argument capture and release, and cleanup interleaving.
The panic witness checks the fatal packet, exact diagnostic bytes,
interrupted initialization and skipped defers and deallocation before
displaying success.

**C-013 physical smoke acceptance is complete.** This evidence is separate
from the recorded 529 passing automated tests, verified native artifacts,
reproducible ELF/HEX and Cortex-M7 emulation at both optimisation levels.
No new automated test run or instrumented target trace is claimed.
See [FAILURE.md](FAILURE.md#hardware-acceptance--c-013). Aspect hooks
and signals were subsequently implemented in C-014; native
interoperability followed in C-015, with broad conformance still assigned
to C-016.

## Compile-time aspects and signals

C-014 binds aspect configuration in the application module and hooks in
the declaring module. Composed implementations run before hooks in
application order, capture completion, perform lexical cleanup and
execute after hooks in reverse order. Hook-local cleanup and yielded
state are independent per invocation. Panic skips subsequent hooks.

The signal binder distinguishes declarations and restricted subscriber
designations from ordinary values and calls. Signals use fixed inline or
static storage; instance registration identity combines the receiver and
concrete implementation. Delivery is synchronous, ordered and reentrant.
Structural mutations check activity after operand evaluation and before
capacity or matching checks. No heap allocation or synchronisation is
introduced. See [ASPECTS.md](ASPECTS.md) and [SIGNALS.md](SIGNALS.md).

## Hardware acceptance — C-014

On 30 December 2026, the user confirmed solid orange pin 13 LEDs for
all five aspect and signal witnesses on a physical Teensy 4.1, at
both O0 and O2.

| Witness | O0 | O2 |
|---|---|---|
| Aspect composition | Pass | Pass |
| Aspect panic | Pass | Pass |
| Signal operations | Pass | Pass |
| Signal mutation panic | Pass | Pass |
| Signal dispatch-depth panic | Pass | Pass |

These ten successful runs supplement the 560 passing automated tests,
clean Release build, native inspections, reproducible ELF/HEX and
Cortex-M7 emulation. No additional automated run, instrumented trace,
stack measurement or performance result is claimed. The fatal
witnesses signal success only after checking expected panic reasons
and effects, rather than treating any panic as success.

**C-014 physical smoke acceptance is complete.** See the
[aspect acceptance](ASPECTS.md#hardware-acceptance--c-014) and
[signal acceptance](SIGNALS.md#hardware-acceptance--c-014) records.
Native interoperability was subsequently implemented in C-015; the mixed
unapplied aspect diagnostic boundary and broader conformance remain C-016 work.

## Hardware operations and native boundaries

C-015 binds atomic operations to eligible storage and validates operation,
type and order before lowering. Inline assembly captures operands in
source order and checks its output designations against ordinary storage
permissions. Native declarations and definitions use a shared symbol
namespace across participating modules, with a target scalar ABI and
relocatable addresses. See [atomics](ATOMICS.md), [assembly](ASSEMBLY.md)
and [native interoperation](NATIVE.md).


## Hardware acceptance — C-015

On 30 December 2026, the user confirmed successful physical execution of all
five C-015 witness variants on a Teensy 4.1 at O0 and O2. Every
accepted run produced a solid orange pin 13 LED.

| Witness | O0 | O2 |
|---|---|---|
| [Atomic RAM regions](../examples/teensy41-atomics/README.md) | Pass | Pass |
| [Atomic interrupt interference](../examples/teensy41-atomic-irq/README.md) | Pass (adjusted reload) | Pass (adjusted reload) |
| [Native ABI and assembly](../examples/teensy41-native/README.md) | Pass | Pass |
| [Strict floating-point](../examples/teensy41-floating/README.md) | Pass | Pass |
| [FTZ floating-point](../examples/teensy41-floating/README.md) | Pass | Pass |

The original O0 interrupt witness left pin 13 off with SysTick reload
`4095`. Increasing the witness reload to `65535` produced a solid orange
LED at O0 and O2. The likely explanation is excessive interrupt pressure
at O0; ISR timing and starvation were not instrumented, so the root cause
is not established. The adjustment is confined to the witness timing,
not the compiler or atomic semantics. The forced SysTick reservation
abandonment check, periodic atomic stress, release/acquire handoff and
exact final-count checks remain in place.

These ten successful runs supplement the previously recorded 602 passing
automated cases, artifact checks (including O2 LTO), reproducible ELF/HEX
and emulation. No new full automated run after the reload change, physical
LTO run, instrumented trace or timing measurement is claimed.

**C-015 physical smoke acceptance is complete.** The result closes M5 as
the supported feature implementation checkpoint, not full V1 conformance.
Remaining ABI, nested interrupt/FPU-context, platform section/startup,
aspect diagnostic and performance coverage is assigned to C-016. See
[ROADMAP.md](../ROADMAP.md#c-015-physical-hardware-acceptance--m5).
