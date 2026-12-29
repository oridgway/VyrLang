# C-004 source compilation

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

The single-module path supports static classes, primitive module and class
constants, ordinary methods of static classes, qualified direct calls,
and primitive parameter, local and return types. Parameters and readonly
locals cannot be assigned. Mutable locals can be explicitly uninitialized.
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
numeric `reinterpret` and narrowing integer `truncate`. Character literals
require exactly one Unicode scalar. Storage and value representations share
one target service. In particular, boolean has an i1 value and canonical
i8 storage, and `usize`, `isize`, `address` and fixed-width integers have
different nominal identities. The compiler-provided `PanicInfo` parameter
and fields support the native panic boundary.

Statements include local declarations, assignment, invocation, discard,
returns, static assertion, if/else and while without loop transfers.
Return coverage uses structural reachability and only prunes a condition
that is fully evaluable under the source constant rules. Binding and
mandatory diagnostics still run in statically skipped and unreachable
subexpressions. Expression and statement nesting are bounded for recovery.

Excluded features produce diagnostics. These include imports, ordinary
object classes, static or instance fields, aggregates and collections,
general storage access and volatile storage, callable references,
voidable/failable operations, accessors, ordinary native symbol declarations,
inlining directives, loop transfers and other control-flow forms, general
defer, and assembly and atomic lowering. `canCast`, explicit FMA, and
relocatable constant evaluation are deferred. The only text values supported
are character literals and diagnostic text at static assertions and
`Panic.raise`.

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
| Reachability, short-circuit and returns | §§8.3, 8.9, 11.3 and L-007.16, L-006V.2 |
| Source entry/panic IR, ARM ELF and helper linkage | §§11.2, 11.6, 14.6, 14.8–14.10 and L-006.20, FR-PAN-01–03 (layout and generated boundary portions) |

The O0/O2 tests verify and inspect ARM objects, ELF/HEX, native boundary
symbols, division helper resolution and absence of undefined dependencies
in the linked witness. A separate host-retargeted IR test runs wrapping
division/remainder, shifts, short-circuit and conversion edge cases with
a test panic stub at O0/O2. This host execution covers scalar lowering
semantics. Physical ARM smoke execution is recorded separately below;
full native ABI conformance remains outstanding.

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
