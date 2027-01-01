# Vyr Compiler Development Roadmap

**Baseline:** Vyr V1.0; C-000 architecture accepted 29 December 2026.

## Scope and status

C-000 is complete as a design phase. Use LANGUAGE.md for normative semantics and COMPILER.md for architecture. The C-001 and C-004 through C-016 handoffs below record host regression results separately from user-confirmed physical smoke tests.

Status: **Planned**, **In progress**, **Implemented** (verification incomplete), **Verified**, **Blocked**. Design decisions may be accepted without executable verification. Record actual host and target verification separately.

The v0.3.0 development snapshot records M3. The `V0.4.0` M4 developer
preview tag records C-010–C-012R, physical M4 verification and Apache 2.0
licensing. C-013 work follows that checkpoint. Compiler release versions
are independent of the normative Vyr V1.0 language specification.

The phases below are work packages, not strict chapter dependencies. Introduce necessary foundations early: minimal entry/panic boundaries, target representation, linking, checked operations and scope cleanup may precede full feature implementation. Each phase must state its supported subset and remaining gaps; do not silently treat unsupported features as valid, implemented or tested.

## Phases

| Phase | Scope | Status |
|---|---|---|
| C-000 | Architecture, engineering decisions and development policy | Design accepted |
| C-001 | Repository, SDK, CLI, external LLVM tooling, testing and target smoke harness | Verified |
| C-002 | Source management, lexer, token/trivia retention and diagnostic foundations | Verified |
| C-003 | Parser, tooling-ready syntax tree and error recovery | Verified |
| C-004 | Symbols, primitive typing, constant evaluation, basic lowering and native code generation | Verified |
| C-005 | Expressions, control flow, static methods and early native execution | Verified |
| C-006 | Modules, imports, visibility and participating-module resolution | Verified |
| C-007 | Composite types, layouts and enums | Verified |
| C-008 | Native arrays, slices and strings | Verified |
| C-009 | Storage access, addresses, readonly/volatile and lifetime-related operations | Verified |
| C-010 | Classes, constructors and embedded composition | Verified |
| C-011 | Inheritance, class polymorphism, interfaces and metadata | Verified |
| C-012 | Allocators, providers, acquisition and release | Verified |
| C-012R | Runtime dependency migration (LLVM compiler-rt builtins) | Verified |
| C-013 | Voidability, recoverable failure, panic and defer | Verified |
| C-014 | Compile-time aspects and signals | Host and physical witnesses verified; diagnostic coverage follow-up in C-016 |
| C-015 | Hardware operations, atomics, assembly and native interoperation | Host and physical witnesses verified; remaining conformance and hardware coverage in C-016 |
| C-016 | Conformance, ABI, hardware and performance verification for v0.5.0 beta | Complete for scoped v0.5.0 beta checkpoint; physical O0/O2 benchmarks verified; residual qualification deferred to C-019/C-020. |
| C-017 | VS Code extension and basic developer tooling | Complete (interactive VS Code acceptance pending) |
| C-018 | Raenix port to Vyr | Planned |
| C-019 | Practical language and compiler refinements | Planned |
| C-020 | Production readiness and release preparation | Planned |

## C-001 — First implementation package

Goal: establish a reproducible, buildable repository and prove the external toolchain can generate machine code for the initial target, before substantial compiler implementation.

Work packages:

1. **C-001A — Repository/bootstrap.** Create solution, Vyr.Compiler library, Vyr.Cli executable and Vyr.Tests xUnit project. Establish SDK pin, dependency policy, editor configuration, ignored build outputs, documented build/test commands and basic CI. Include the actual ratified documents in the repository; do not replace LANGUAGE.md/CONFORMANCE.md with summaries.
2. **C-001B — Toolchain discovery and verification.** Select and pin compatible LLVM tools; confirm versions, invocation, diagnostics and target triple/CPU/FPU/ABI options. Verify handwritten, original minimal LLVM IR, optimise it, emit ARM objects and inspect the ELF attributes/disassembly. Exercise representative section/alignment, linkage, volatile and assembly requirements to identify toolchain limitations early. This is a toolchain smoke test, not proof of Vyr conformance.
3. **C-001C — Driver foundations.** Implement small reusable compilation/configuration/toolchain boundaries and basic CLI operations. Decide minimal CLI and vyr.config.json schema within COMPILER.md; report material design uncertainties rather than inventing language semantics. Layout actual directories only as needed.
4. **C-001D — Target smoke harness.** Establish minimal platform startup, linker configuration, required native entry boundaries and helper linkage sufficient for toolchain tests. Link a minimal ARM ELF and generate a Teensy-compatible HEX. Verify execution on actual hardware when available; separately record the host-side results and outstanding hardware work. Do not claim that handwritten LLVM IR constitutes a Vyr program.
5. **C-001E — Acceptance.** Build and test reproducibly; record chosen versions, commands, target settings, evidence, regressions and limitations. If actual Teensy or required tooling is unavailable, mark that verification outstanding and determine whether it blocks the current package or a later named milestone.

### C-001E acceptance

**C-001 is complete.** The review covered COMPILER.md §§1–2 and 5–10 and the AGENTS.md handoff requirements.

| Package | Acceptance evidence |
|---|---|
| C-001A | The compiler library, CLI and xUnit solution build cleanly. SDK and dependencies are pinned, host CI is configured, and generated firmware stays outside version control. |
| C-001B | LLVM 21.1.8 and ARM libgcc 15.2.0 validate for the Cortex-M7 profile. The toolchain fixtures pass at O0 and O2, including ARM object inspection and relocatable helper resolution. |
| C-001C | Manifest validation, structured failures, subprocess execution, artifact retention, and handwritten IR verification and object emission pass regressions. |
| C-001D | O0/O2 ELF and HEX checks pass for boot records, sections, load addresses, symbols, linker maps and helper linkage. An undefined dependency stops HEX conversion. The user confirmed O2 smoke execution on a physical Teensy 4.1. |

On Fedora 43 with .NET SDK 10.0.115, the clean Release build had zero warnings
or errors. The default run passed 18 cases and skipped six opt-in cases.
The direct xUnit run passed all 24 with `VYR_TEST_TOOLCHAIN=1` after the
busy-idle fix. Two O2 builds produced byte-identical ELF and HEX files.
The firmware test now guards the reset handler against reintroducing `wfi`.
See the [toolchain and hardware record](docs/TOOLCHAIN.md#9-acceptance--c-001e).

The user uploaded the O2 image using `teensy_loader_cli --mcu=TEENSY41`.
The original `wfi` loop produced a repeating eight-flash red bootloader
diagnostic. With busy-idle in its place, the orange pin 13 LED stayed on
continuously and the red bootloader LED stayed off.

Coverage relates to LANGUAGE.md §§4.7, 8, 10.4 and 14.2–14.10 and
CONFORMANCE.md CV-03, CV-52 and CV-59 (AT-05–07 and AT-23). C-015 retains the
O0 compare-exchange observation (the mismatch path omits the explicit `clrex`
seen at O2), native atomic lowering and DTCM/OCRAM qualification. C-015/C-016
retain full ABI/native linkage, helper and hardware conformance tests, and
performance verification. Source-authored Vyr execution is recorded separately in the C-004 handoff.

## C-002 — Lexical analysis handoff

C-002A–E are implemented and host-verified. The compiler library now has
immutable UTF-8 source snapshots and UTF-16 coordinates (A), lossless
tokens and trivia (B), the ordinary Vyr lexer (C), an explicit raw assembly
cursor and source-located recovery diagnostics (D), and xUnit regressions
traced to the normative clauses and conformance vectors (E).

The Release build passed with zero warnings or errors. All 104 cases passed
with the pinned LLVM and firmware probes enabled, including 80 source/lexer
cases. The sandbox blocked the `dotnet test` named pipe, so the built xUnit
executable was run directly. C-002 involved host verification only.

The [lexer implementation notes](docs/LEXING.md) record the coordinate
conventions, parser integration contract and the AUD-08.005 token boundary for `1._5`. C-003 covers type closers and raw operand syntax. Literal typing remains for binding.

## C-003 — Syntax analysis handoff

C-003A–H are implemented and host-verified. The library exposes a typed,
immutable module AST (A), a recursive-descent parser over the lexer cursor
(B), declarations and types (C), expressions (D), statements (E), special
grammar and assembly integration (F), bounded recovery with source
diagnostics (G), and syntax regression tests (H).

The Release build had zero warnings or errors. All 148 xUnit cases passed
with the pinned LLVM and firmware probes enabled, including 44 new parser
cases. The [parser notes](docs/PARSING.md) document grammar coverage,
conformance traceability and the binding contract. The AUD-08.005 test
establishes the member-access tree for `1._5`; semantic rejection stays
in the vector. No hardware verification was performed in C-003.

## C-004 — First source compilation handoff

C-004A–H are implemented and host-verified for the supported single-module
primitive subset. Per-compilation symbols and target representation (A–B)
feed the bound tree and source constant evaluator (C–D). Guarded lowering
and textual IR (E–F) feed the existing driver and source-authored entry and
panic adapters (G). Unit tests, host executions of scalar checks and O0/O2
ARM artifact regressions cover the path (H).

The Release build passed with zero warnings or errors. All 215 xUnit
cases passed with the pinned LLVM and firmware probes enabled, including
67 new semantic, lowering and native verification cases. The sandbox blocked
the `dotnet test` named pipe, so xUnit ran directly. The
[source witness](examples/teensy41-first/main.vyr) produced verified ARM
objects and a linked ELF and HEX with resolved ARM libgcc helpers. **M1
is met.**

### C-004 physical hardware acceptance — M2

On 29 December 2026, the user reported a continuously illuminated orange
pin 13 LED after the source-authored firmware smoke test on a physical
Teensy 4.1. The witness manifest selects O2 and the existing board startup
turns the success LED on only after `__vyr_entry()` returns zero. This
confirms successful execution of the source-authored witness through the
entry boundary and meets **M2**. The C-001 handwritten LLVM IR test remains
a separate earlier result.

The observed success indicator is end-to-end smoke evidence, not proof of
every individual instruction, helper, panic path, floating-point edge case
or native ABI property. The red bootloader LED state was not separately
reported for this run. Full target conformance and representative performance
verification remain assigned to the later phases.

The [C-004 notes](docs/SEMANTICS.md) record precise scope, conformance
evidence, the physical result and deferred features.

## C-005 — Procedural subset handoff

C-005A–G are implemented and host-verified. The single-module static-class
subset covers checked cast predicates and explicit FMA, primitive
expressions, loop transfers and switch return coverage, initialized static
fields, primitive accessors, recursive methods, required inlining and
primitive-signature callable references. Uninitialized static fields and
the later language features remain diagnosed as unsupported.

The clean Release build finished with zero warnings or errors. All 246
xUnit cases passed with the pinned tools enabled, including the C-004
source witness. The sandbox blocked the opt-in named pipe, so xUnit ran
directly. The new O0/O2 procedural source witness passed host-retargeted
execution, and its ARM object, ELF and HEX builds verified with no
undefined symbols. The [source notes](docs/SEMANTICS.md) describe the
subset, architecture and conformance evidence. The [procedural witness
guide](examples/teensy41-procedural/README.md) contains manual flash steps.

### C-005 physical hardware acceptance

On 29 December 2026, the user confirmed that both the O0 and O2
procedural witness firmware tests passed on a physical Teensy 4.1.
The witness exercises nested loop transfers, switch evaluation, static
storage and accessors, mutual recursion, mandatory inlining, direct and
indirect calls, callee capture, fused floating-point operations and checked
conversion predicates. Both images completed the reported smoke test
successfully.

This is separate user-confirmed target evidence in addition to the 246
passing automated host and artifact cases recorded above. It establishes
successful execution of the procedural witness at both optimisation
levels, not exhaustive instruction-by-instruction, native ABI or
floating-point conformance. Those remaining checks, and the explicitly
unsupported features, retain their later-phase assignments.

**C-005 is complete and hardware-verified for its procedural witness.**
The C-004 hardware result remains the original M2 achievement.
See the [C-005 hardware acceptance notes](docs/SEMANTICS.md#hardware-acceptance--c-005).

## C-006 — Modules and imports handoff

C-006A–G are implemented and host-verified for the supported procedural
subset. The driver discovers canonical sources from selected paths and
explicit imports. The binder resolves declarations, aliases and constant
dependencies across the graph, and the backend emits one LLVM module.
The [module guide](docs/MODULES.md) records architecture, configuration
and conformance coverage.

The clean Release build had zero warnings or errors. All 302 xUnit cases
passed, including 56 new C-006 cases and the C-004/C-005 regressions. The
sandbox blocked the opt-in named pipe, so xUnit ran directly. The
[multi-module witness](examples/teensy41-modules/README.md) passed O0/O2
host-retargeted execution and ARM object, ELF and HEX checks.

### C-006 physical hardware acceptance

On 29 December 2026, the user confirmed that the orange pin 13 LED was
illuminated for both the O0 and O2 multi-module witness images on a
physical Teensy 4.1. The platform harness illuminates the success LED
after the source entry returns zero. The witness checks imported constants,
canonical module identity and shared static storage through aliases from
overlapping logical roots, static accessors, cross-module indirect calls,
mandatory cross-module inlining and mutual recursion through a legal
import cycle. It also distinguishes same-named declarations in separate
modules.

Both optimisation levels passed the user-confirmed physical smoke test.
This supplements the recorded 302 passing host regression cases and ARM
artifact checks; earlier C-004 and C-005 hardware results remain separate
evidence. It does not establish exhaustive path-resolution, visibility,
native ABI or target instruction conformance. Coverage involving
unsupported declaration categories remains deferred to the relevant
later phases.

**C-006 is complete and hardware-verified for its multi-module witness.**
See the [C-006 hardware acceptance record](docs/SEMANTICS.md#hardware-acceptance--c-006).
### C-007 — Composite types, layouts and enums

C-007A–H implement nominal values, target representations, initialisation
and copying, checked enum conversions, and aggregate lowering and code
generation. The Release build passed with zero warnings and errors. All
349 tests passed with opt-in toolchain checks. The O0 and O2 composite
witnesses passed host execution and ARM artifact checks. See
[composite implementation and test coverage](docs/COMPOSITES.md) and the
[witness build and flashing guide](examples/teensy41-composites/README.md).

### C-007 physical hardware acceptance

On 29 December 2026, the user confirmed that the C-007 composite firmware
tests passed on a physical Teensy 4.1 at both O0 and O2. The witness checks
ordinary and exact representations, nested composite values, compile-time
size/alignment/offset assertions, unaligned field access, field defaults and
initialisation order, independent copies, aggregate properties and callable
arguments/results, checked enum conversions and exhaustive enum switches.

This is separate user-confirmed physical smoke evidence in addition to
the recorded 349 passing automated tests and ARM artifact inspections.
Overlapping copies with nonzero explicit layout padding were separately
verified in host-retargeted tests; the board result is not a claim that
every padding case, generated instruction or native ABI contract has been
verified on target.

**C-007 is complete and hardware-verified for its composite witness.**
Deferred collections, general storage mappings, volatile operations, error
contracts and native ABI verification retain their later-phase assignments.
M1 and M2 remain the original C-004 achievements. At C-007, M3 was still
scheduled after the core collections and memory operations work.

See the [C-007 hardware acceptance record](docs/COMPOSITES.md#hardware-acceptance--c-007).
### C-008 — Native arrays, slices and strings

C-008 implements fixed arrays, qualified slice descriptors, inline strings
and their checked operations. The clean Release build passed with zero
warnings and errors, and all 373 tests passed with opt-in toolchain checks.
The O0 and O2 witnesses passed host execution and ARM artifact checks.
Both optimisation levels produced reproducible HEX. See
[representation and conformance coverage](docs/COLLECTIONS.md) and the
[build and flashing instructions](examples/teensy41-collections/README.md).

### C-008 physical hardware acceptance

On 30 December 2026, the user confirmed that both the O0 and O2 collection
firmware tests ran successfully on a physical Teensy 4.1. The witness checks
multidimensional numeric buffers and a signed multiply-and-sum computation,
array value copies, qualified slices and rebinding, descriptor capture
before side effects, empty-slice fill evaluation, qualified and value
iteration, Unicode scalar strings and embedded NUL, cross-capacity copies,
overlapping self-append, literal-backed slices and explicit initialisation
of previously uninitialised static collection storage.

Both optimisation levels passed the reported physical smoke test. This
adds target evidence to the recorded 373 passing automated cases, host
execution and ARM artifact inspections. Separate host tests cover bounds,
range and capacity panic paths, overlap and destination preservation; the
board result does not establish that all such cases were exercised on
hardware or that full target conformance has been achieved.

**C-008 is complete and hardware-verified for its collection witness.**
Explicit address mappings, general storage bindings and volatile operations
were deferred at C-008 and are now implemented within the C-009 subset.
M1 and M2 remain the original C-004 accomplishments.

See the [C-008 hardware acceptance record](docs/COLLECTIONS.md#hardware-acceptance--c-008).
### C-009 — Storage access, addresses, qualifiers and lifetime

C-009 adds ordinary non-owning bindings, explicit address and slice
mappings, symbolic relocations, placement, and target-width volatile
accesses. The clean Release build passed with zero warnings and errors.
All 400 tests passed with the opt-in toolchain checks enabled. LLVM and ARM
artifact checks and the RAM host witness passed at O0 and O2. These are the
recorded automated results from the C-009 implementation before the platform
startup ordering correction described below.
See the [storage implementation record](docs/STORAGE.md) and
[build and flashing instructions](examples/teensy41-storage/README.md).

### C-009 physical hardware acceptance — M3

On 30 December 2026, the user initially reported rapid orange pin 13 LED
flashing on both O0 and O2 images. Inspection identified a platform
startup ordering defect: the witness reads GPIO7_GDIR to confirm that pin
13 is configured as an output, but startup originally configured the LED
only after the Vyr entry returned. The fix calls `configure_led` before
`__vyr_entry` in `platforms/teensy41/startup.S`, retaining the existing
post-success call and failure signalling.

After rebuilding and flashing, the user confirmed that both O0 and O2 ran
with a solid orange pin 13 LED. This confirms successful execution of the
storage witness as a whole, including address arithmetic and round trips,
binding aliasing, rebinding and forwarding, ordinary and slice mappings,
8/16/32-bit volatile RAM accesses, static storage and linker addresses,
and the GPIO7 direction-register read.

The initial failure was a platform harness ordering defect; the correction
did not require a change to the language or compiler. The exact original
failure code was not independently observed. The physical smoke results
supplement the recorded 400 automated tests and native artifact checks;
no new automated regression run after the startup correction is claimed.

**C-009 is complete and hardware-verified for its storage witness. M3 is
met** for the supported core structured data, collections, methods,
modules and memory operations subset. General allocation, replacement,
object-reference lifetime, atomic operations, wider native interoperability
and full target/ABI conformance retain their later-phase assignments.

See [storage hardware acceptance](docs/STORAGE.md#hardware-acceptance--c-009)
and [semantic acceptance](docs/SEMANTICS.md#hardware-acceptance--c-009).
### C-010 — Classes, constructors and embedded composition

C-010 adds root classes, thin references, descriptor dispatch, instance
members, local construction and embedded objects and arrays. The O0 and
O2 class witnesses passed host execution and ARM artifact checks. The
clean .NET 10 Release build passed with zero warnings and errors, and all
422 xUnit cases passed with opt-in toolchain checks enabled (22 additional
cases since C-009). Repeated builds produced byte-identical HEX at each
optimisation level. See the [class implementation record](docs/CLASSES.md)
and [build and flashing instructions](examples/teensy41-classes/README.md).

### C-010 physical hardware acceptance

On 30 December 2026, the user confirmed that both O0 and O2 class
firmware tests passed on a physical Teensy 4.1. The witness exercises
ordinary header-bearing and standalone final headerless root objects,
implicit and explicit constructors, readonly constructor initialisation,
independent and aliased references, descriptor-based method and accessor
dispatch, reference forwarding, volatile reference slots, reference
arrays and slices, nested embedded composition, embedded-array argument
capture and construction order, recursion, and 500 iterations of local
construction.

The reported success confirms execution of the witness as a whole at
both optimisation levels. It supplements the 422 passing automated
cases, host execution and ARM artifact inspections. Exact LED states,
instrumented instruction traces and target stack measurements were not
separately reported; no additional automated test run is claimed.

**C-010 is complete and hardware-verified for its class witness.**
Inheritance, overrides, abstract classes and interfaces were deferred at C-010
and are now implemented within the C-011 subset.
Persistent and allocator-backed construction, raw reservations, replacement
and release were subsequently implemented in C-012. Runtime migration and
post-migration hardware verification were completed in C-012R and M4.

See the [class acceptance record](docs/CLASSES.md#hardware-acceptance--c-010)
and [semantic acceptance](docs/SEMANTICS.md#hardware-acceptance--c-010).
### C-011 — Inheritance, polymorphism and interfaces

C-011 implements base-prefix layout, derived construction and super
selection, abstract contracts, overrides, and class and interface dispatch.
The clean Release build passed with zero warnings and errors, and all 456
tests passed with opt-in toolchain checks. The O0 and O2 multi-module
witness passed host execution and ARM artifact checks, with reproducible
HEX at each optimisation level. The 456 passing cases include 34 additional
cases since C-010. See the [dispatch implementation record](docs/DISPATCH.md)
and [build and flashing instructions](examples/teensy41-dispatch/README.md).

### C-011 physical hardware acceptance

On 30 December 2026, the user confirmed that both O0 and O2 dispatch
firmware builds worked as expected on the physical Teensy 4.1. The
multi-module witness checks a three-level hierarchy, complete base-prefix
layout, constructor sequencing and actual-class dispatch during base
construction, abstract contracts and explicit overrides, a sealed
override, virtual getters and setters, direct super calls, inherited
interface participation, multiple interfaces and concrete implementations,
identity-preserving thin reference conversions, reference collections,
embedded derived objects, and receiver capture across a side-effecting
setter argument.

This is separate user-confirmed physical smoke evidence in addition to
the recorded 456 passing automated tests, clean Release build,
host-retargeted execution and ARM metadata, relocation and instruction
inspections. Exact LED states, instruction traces and measured dispatch
latencies were not separately reported. No additional automated test run
is claimed.

**C-011 is complete and hardware-verified for its dispatch witness.**
C-012 subsequently implemented persistent and allocator-backed acquisition,
raw storage, replacement and release. Voidability, recoverable failure, aspects and
other later-language features retain their respective milestone
assignments. Full ABI, target conformance and performance verification
remain later work. C-012, C-012R and M4 verification are now complete.

See the [dispatch hardware acceptance record](docs/DISPATCH.md#hardware-acceptance--c-011)
and [semantic acceptance](docs/SEMANTICS.md#hardware-acceptance--c-011).
### C-012 — Allocators, providers, acquisition and release

C-012 implements persistent and allocator-backed reservations and
construction, fixed and runtime raw storage, typed replacement, recoverable
AllocationError handling, explicit release and incomplete acquisition cleanup.
The clean Release build passed with zero warnings and errors. All 494
tests passed with opt-in toolchain checks. The O0 and O2 allocator witness
passed host execution and ARM artifact checks and produced reproducible HEX.
The 494 passing cases include 38 additional cases since C-011.
See the [allocator implementation record](docs/ALLOCATORS.md) and
[build and flashing instructions](examples/teensy41-allocators/README.md).

### C-012 physical hardware acceptance

On 30 December 2026, the user confirmed that both the O0 and O2
allocator firmware tests passed on a physical Teensy 4.1. The witness
uses bounded Vyr-authored static and instance allocators, repeated
persistent initialization, aligned raw storage, typed and slice
replacement, exact acquisition size and alignment, runtime raw capacity,
allocator-backed passive values and objects, provider capture, release
through concrete, base and interface references, recoverable
AllocationError handling and yielded replacement references, and
reverse-order cleanup of two nested abandoned acquisitions.

The reported results establish successful execution of the witness as
a whole at both optimisation levels. They supplement the recorded 494
passing automated cases, clean Release build, host execution and native
artifact verification under the then-current LLVM/ARM libgcc baseline.
The separate host panic fixture establishes panic bypass of incomplete
acquisition cleanup. No additional automated test run, exact LED states
or instrumented execution traces were separately reported.

**C-012 is complete and hardware-verified for its allocator witness.**
C-013 extends this baseline with general user errors, voidability, general failable
callables, provider absence handlers and defer integration. C-012R
runtime migration and post-migration M4 verification are now complete.
The v0.4.0 release checkpoint is recorded below.
Full V1, ABI and lifetime conformance remain later work.

See the [allocator hardware acceptance record](docs/ALLOCATORS.md#hardware-acceptance--c-012)
and [semantic acceptance](docs/SEMANTICS.md#hardware-acceptance--c-012).
## C-012R — Runtime dependency migration

**Status:** Verified. Implementation, host verification and physical
Teensy 4.1 verification at O0 and O2 are complete.

The Teensy pipeline now discovers and validates pinned LLVM 21.1.8
compiler-rt builtins. The per-user setup script builds reproducible
bare-metal archives. The runtime path is configurable and the legacy
ARM GNU discovery and link route has been removed.

Release verification passed 464 managed cases with 35 opt-in cases
skipped, and all 499 cases with the toolchain suite enabled. At O0 and
O2 the representative firmware linked with no undefined symbols.
Independent runtime, class, dispatch and allocator builds reproduced
their ELF and HEX bytes. Cortex-M7 emulation exercised the runtime
witness's signed and unsigned division and remainder at both levels.
The [toolchain record](docs/TOOLCHAIN.md#11-c-012r-host-verification)
lists the helper inventory, archive provenance and remaining memory
helper coverage.

### C-012R physical hardware acceptance

On 30 December 2026, the user confirmed a successful Release build,
passing tests and a successful `doctor` check on Fedora. All eleven
LLVM tools and compiler-rt builtins 21.1.8 validated. The installed
archive SHA-256 matched the host verification record, and both AAPCS
64-bit division helper exports were reported.

The user then confirmed that the runtime, class, dispatch and allocator
witnesses each produced a solid orange pin 13 LED at O0 and O2 on a
physical Teensy 4.1: eight successful firmware runs in total. The runtime
witness exercises signed and unsigned 64-bit quotient and remainder with
runtime operands. This is separate physical evidence supplementing the
recorded 499 automated cases, artifact checks and emulation.

**C-012R is complete and physically verified for the supported witnesses.**
The default firmware pipeline no longer requires ARM GCC or libgcc.
See the [runtime witness instructions](examples/teensy41-runtime/README.md)
and [physical verification record](docs/TOOLCHAIN.md#12-c-012r--m4-physical-verification).
Full native interoperability and hardware performance verification remain
assigned to C-015/C-016. Apache 2.0 adoption and the v0.4.0 release
checkpoint were subsequently completed.

## M4 and v0.4.0 release gate

**Status:** M4 verified. The `V0.4.0` tag identifies the developer-preview
checkpoint used as the C-013 baseline.

### M4 — Physical hardware verification

**Met on 30 December 2026.** C-010, C-011, C-012 and C-012R are complete
for their supported subsets. After migration to compiler-rt builtins
21.1.8, the user confirmed a solid orange pin 13 LED for every witness
at both optimisation levels on a physical Teensy 4.1.

| Firmware witness | O0 | O2 |
|---|---|---|
| C-012R — [Runtime helpers](examples/teensy41-runtime/README.md) | Pass | Pass |
| C-010 — [Classes](examples/teensy41-classes/README.md) | Pass | Pass |
| C-011 — [Dispatch](examples/teensy41-dispatch/README.md) | Pass | Pass |
| C-012 — [Allocators](examples/teensy41-allocators/README.md) | Pass | Pass |

The eight physical smoke results supplement the clean Release build,
499 passing automated cases with opt-in toolchain checks enabled,
native artifact inspections, reproducibility and emulated runtime
arithmetic checks. No instrumented execution traces, target timings or
stack measurements were reported. These results establish the scoped
object-model, dispatch, allocation and helper-dependent witness evidence,
not full V1, ABI or target conformance. Later language features remain
assigned to C-013 onwards.

### Apache 2.0 licensing

The repository adopts Apache License 2.0 (`Apache-2.0`) for Vyr-owned
compiler, CLI, tests, specifications, documentation, examples and platform
material ahead of v0.4.0. The historical v0.3.0 snapshot retains its
original licensing status.

The official [licence](LICENSE), [NOTICE](NOTICE), [dependency and platform
audit](THIRD-PARTY-NOTICES.md) and copied upstream notices are present.
Local package and CLI publish checks confirmed licence metadata and notice
files. A clean Release build passed with zero warnings. The managed suite
passed 464 cases with 35 opt-in cases skipped, and all 499 passed with the
toolchain suite enabled. The O0 and O2 runtime witness ELF and HEX matched
the pre-licensing artifacts byte for byte.

The Teensy platform provenance review is closed. The owner confirmed
Raenix's independent implementation. The [platform audit](THIRD-PARTY-NOTICES.md#teensy-reference-platform)
records the source boundaries and retains PJRC's terms for the boot
configuration material. The review found no additional identifiable
third-party expression with unresolved licensing.

### Tagged v0.4.0 checkpoint

Release only after the following are complete:

- [x] C-010 — Classes, constructors and embedded composition (host and physical O0/O2 witness verification complete).
- [x] C-011 — Inheritance, class polymorphism, interfaces and metadata (host and physical O0/O2 witness verification complete).
- [x] C-012 — Allocators, providers, acquisition and release (host and physical O0/O2 witness verification complete).
- [x] C-012R — Runtime dependency migration (host and physical O0/O2 witness verification complete).
- [x] Clean Release build and complete automated regression suite at C-012R,
      including all 499 cases with opt-in LLVM/toolchain checks.
- [x] M4 physical hardware verification at O0 and O2 (eight successful runs).
- [x] Apache 2.0 project licensing, dependency audit and distribution notices.
- [x] Confirm Teensy platform provenance and record the applicable PJRC terms.
- [x] Update the compiler version to 0.4.0, the README, roadmap,
      implementation/toolchain notes and release notes.
- [x] Create and publish annotated Git tag `v0.4.0` on the verified
      release commit and publish the corresponding GitHub developer
      preview/pre-release.

v0.4.0 is the first formally open-source Vyr compiler release,
not the final V1 compiler. Maintain clear distinction between implemented
semantics, tested behaviour and deferred conformance. A possible future
repository or organisation migration is independent of this release gate.

## C-013 — Voidability, recoverable failure, panic and defer

The source compiler supports nominal complete errors, explicit voidability,
failable ordinary and dispatched calls, handlers and lexical defers. The
[implementation record](docs/FAILURE.md) documents the completion ABI,
cleanup ordering, conformance coverage and C-014/C-015 boundaries.

Both [normal](examples/teensy41-failure/README.md) and
[panic](examples/teensy41-panic/README.md) witnesses passed Cortex-M7
emulation at O0 and O2. Native ELF and HEX reproducibility was checked
at each level. The Release build passed without warnings. The managed run
passed 488 tests with 41 opt-in cases skipped, and all 529 passed with LLVM
checks enabled.

### C-013 physical hardware acceptance

On 30 December 2026, the user confirmed a solid orange pin 13 LED for
all four C-013 firmware builds on a physical Teensy 4.1.

| Witness | O0 | O2 |
|---|---|---|
| Normal failure and defer | Pass | Pass |
| Fatal panic and cleanup bypass | Pass | Pass |

The normal witness exercises successful, absent and failed outcomes
through virtual, interface and callable-reference invocations, voidable
storage and collections, a present zero-valued error, provider resolution,
defer capture, loop and recursive exits, deferred release and the ordering
of inner defers, abandoned acquisition deallocation and outer defers.
The panic witness deliberately raises a panic and checks its reason,
unavailable location, retained UTF-8 bytes (including embedded NUL),
interrupted initialization and skipped defers and deallocation before
signalling success.

**C-013 is complete and physically verified for these witnesses.** The
four physical runs supplement the recorded 529 automated cases,
Cortex-M7 emulation and reproducible native artifacts. No fresh automated
test run or instrumented target trace is claimed by this hardware report.
C-014 extends the source compiler with aspect hooks and signals. Native interoperability,
the full native caller matrix and broader target conformance remain
C-015/C-016 work. See [FAILURE.md](docs/FAILURE.md#hardware-acceptance--c-013).

## C-014 — Compile-time aspects and signals

C-014 adds implementation-level aspect composition and fixed-capacity
signals. See [ASPECTS.md](docs/ASPECTS.md) for configuration and completion
ordering and [SIGNALS.md](docs/SIGNALS.md) for inline storage, binding
identity and dispatch rules. Native boundaries are implemented in C-015.

The Release build finished without warnings. The managed suite passed
509 cases and skipped 51 opt-in cases. All 560 passed with the LLVM suite
enabled. The five normal and fatal witnesses built at O0 and O2 and
passed Cortex-M7 emulation. Repeated builds reproduced ELF and HEX bytes.

### C-014 physical hardware acceptance

On 30 December 2026, the user confirmed a solid orange pin 13 LED for
all C-014 firmware witness tests on a physical Teensy 4.1, at O0 and O2.

| Witness | O0 | O2 |
|---|---|---|
| Aspect composition | Pass | Pass |
| Aspect panic | Pass | Pass |
| Signal operations | Pass | Pass |
| Signal mutation panic | Pass | Pass |
| Signal dispatch-depth panic | Pass | Pass |

All ten physical runs passed. The aspect witnesses exercise composed
hook ordering, captured completion, independent recursive state, deferred
cleanup and fatal bypass. The signal witnesses exercise subscription
identity, ordering, reentrant delivery and copied arguments, and the
fatal mutation and depth-overflow checks. The depth witness uses a
128 KiB DTCM stack and expects 255 deliveries before the overflow panic.

**C-014 physical smoke acceptance is complete.** These scoped witness
results supplement the recorded clean Release build, 560 automated
passing tests, native artifact checks and Cortex-M7 emulation. No
additional automated test run or instrumented target trace is claimed.

C-016 must audit mixed configuration-dependent unapplied aspect bodies
against LANGUAGE §12.1.2, ensuring that independently resolvable rules
are diagnosed without a concrete application. Rules genuinely dependent
on configuration remain checked at each application. This diagnostic
coverage boundary is not closed by the physical witness results.

See [aspect acceptance](docs/ASPECTS.md#hardware-acceptance--c-014) and
[signal acceptance](docs/SIGNALS.md#hardware-acceptance--c-014).
C-015 subsequently implements native export and native interoperation.

## C-015 — Hardware operations and native interoperation

The Cortex-M7 implementation covers native exact-width atomics and fences,
inline and standalone assembly, AAPCS32 VFP scalar interoperation, native
symbols and relocations, and independently configurable floating-point
policies. See [atomics](docs/ATOMICS.md), [assembly](docs/ASSEMBLY.md) and
[native interoperation](docs/NATIVE.md) for supported capabilities and the
platform contracts. The new tests cover LANGUAGE §§4.7 and 14.3–14.9 and
applicable cases from CV-03, CV-37, CV-52, CV-59 and CV-60.4.

The Release build completed with zero warnings or errors. The default
suite passed 537 tests and skipped 65 opt-in tests. The LLVM 21.1.8 suite
passed all 602 tests. O0/O2 and O2 LTO artifact checks covered native
instructions, DTCM/OCRAM placement, retention, undefined symbols and
ELF/HEX reproducibility. The native ABI witness links against independent
Clang C and assembly. The region witness returned success under Cortex-M7
emulation. ABI and floating-point witnesses returned success under
Cortex-A15 Thumb emulation.

### C-015 physical hardware acceptance — M5

On 30 December 2026, the user confirmed successful physical execution of all
five C-015 witness variants on a Teensy 4.1 at O0 and O2. Every
accepted run produced a solid orange pin 13 LED.

| Witness | O0 | O2 |
|---|---|---|
| [Atomic RAM regions](examples/teensy41-atomics/README.md) | Pass | Pass |
| [Atomic interrupt interference](examples/teensy41-atomic-irq/README.md) | Pass (adjusted reload) | Pass (adjusted reload) |
| [Native ABI and assembly](examples/teensy41-native/README.md) | Pass | Pass |
| [Strict floating-point](examples/teensy41-floating/README.md) | Pass | Pass |
| [FTZ floating-point](examples/teensy41-floating/README.md) | Pass | Pass |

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

**C-015 physical witness acceptance is complete. M5 is met as the
language-feature implementation checkpoint for the supported target.**
The DTCM/OCRAM result is scoped to the tested operations, memory
attributes and standalone harness. Nested interrupt and FPU-context
interference, the full native ABI/caller matrix, broader section/startup
compatibility, the C-014 diagnostic boundary and comprehensive
conformance/performance verification remain C-016 work. This checkpoint
does not establish full V1 conformance, Raenix integration or M6 release
readiness. See [ATOMICS.md](docs/ATOMICS.md#board-qualification),
[NATIVE.md](docs/NATIVE.md) and [TOOLCHAIN.md](docs/TOOLCHAIN.md#c-015-firmware-verification).

## C-016 — Conformance and beta readiness

[C-016A audit](docs/CONFORMANCE-AUDIT.md) records the fresh Release build,
537 passing default tests with 65 opt-in skips, and 602 passing tests with
LLVM enabled. Both suites had zero failures. The build had zero warnings
and errors. The audit inventories specification sections and 1,558
conformance table rows, retaining repeated historical identifiers by
source location. Candidate evidence requires case-level review before
Verified status. This evidence inventory does not close whole-language
conformance.

| Package | Scope | Status |
|---|---|---|
| C-016A | Whole-language audit and evidence inventory | Complete (CV-01–CV-60, 1,558 rows classified; zero Unreviewed). Language conformance verification remains open in C-016B–F. |
| C-016B | Frontend diagnostics, mixed configuration-dependent aspects, recovery and vector traceability | Complete (A-01, A-10, A-12 closed; A-07 and frontend A-03 expanded; 651/651 toolchain suite pass) |
| C-016C | Representation, native ABI, section placement and linker contracts | Complete (A-02 and A-13 closed; A-09 closed for pure native-boundary libraries; A-06 ABI expanded; 671/671 toolchain suite pass) |
| C-016D | Runtime interactions, cleanup, floating point and optimization | Complete (A-11 closed; A-03/A-04/A-06 runtime & FP expanded; A-09 multi-graph residual preserved; 686/686 toolchain suite pass) |
| C-016E | Physical memory, interrupt, ABI and platform qualification | Verified on physical Teensy 4.1 (all 8 O0/O2 images solid orange; `irq-fpu` re-verified after `Atomic<boolean>.load` fix; `A-09` multi-graph deferred to C-019) |
| C-016F | Integrated closure, practical workload performance and beta readiness | Complete for beta checkpoint: reported 697/697 host suite pass; all 7 workload correctness checks pass at O0 and O2 on physical Teensy 4.1; 32 complete GPIO frames checksum-verified. See [BENCHMARKS.md](docs/BENCHMARKS.md). |

The first bounded continuation reviewed CV-01–CV-10 against normative
clauses, implementation paths and actual test inputs/assertions. Its 383
inventory rows comprise 96 Verified, 278 Implemented but insufficiently
tested, one Implementation discrepancy and eight informative/aggregate
entries marked Not applicable. Verified UB entries establish classification
only. Later implementation claims remain Unreviewed. Existing findings
A-01–A-08 are preserved. New A-09 assigns the unconditional separate Vyr
source-graph link collision to C-016C. Its existing targeted regression
passed, confirming current rejection. No compiler remediation was made.
The second bounded continuation began with CV-11 at CONFORMANCE.md line 491.

The CV-11–CV-20 continuation reviewed 272 additional inventory entries.
Cumulative CV-01–CV-20 status is 139 Verified, 499 Implemented but
insufficiently tested, five Implementation discrepancy rows and 12
informative/header/aggregate entries marked Not applicable. New findings
A-10–A-12 cover invalid primitive voidable forwarding, dropped effects from
fixed array receiver properties and loop-header transfers accepted through
outer-loop targets. Four audit compiler probes and an O0/O2 host execution
check provide the new evidence. Earlier regression and physical records
retain their scope. Resume at CV-21, CONFORMANCE.md line 861.

The CV-21–CV-30 continuation reviewed 150 additional table-inventory
entries and the separate CV-27 positive source example. Cumulative totals
are 805 inventory entries with 182 Verified, 596 Implemented but
insufficiently tested, six Implementation discrepancy rows and 21 entries
marked Not applicable. CV-22 is a coverage index and CV-26 is an umbrella
heading. New medium-severity A-13 assigns false rejection of representable
embedded arrays at the ordinary reference-array size boundary to C-016C.
The checked positive example passed host O0/O2 execution. Boundary probes
queried representations without allocating or executing large objects.
Earlier tests and physical records retain their scope. Resume at CV-31,
CONFORMANCE.md line 1154.

The CV-31–CV-40 continuation reviewed 282 additional rows. Cumulative
status is 1,087 inventory entries with 292 Verified, 763 Implemented but
insufficiently tested, one Partially implemented, seven Implementation
discrepancy rows, two Target verification required and 22 Not applicable.
CV-38 is an umbrella heading with no independent table vector.
No new numbered finding or specification ambiguity was established.
Additional vectors trace accepted A-09 compatible-component linkage and
A-02 persistent section restrictions. Three focused positive compiler
probes passed LLVM verification and host O0/O2 execution. Eight focused
negative inputs were correctly rejected. C-016B/C retain contract and
representation evidence gaps, C-016D retains interrupted/volatile/deferred
interaction coverage and C-016E retains physical metadata-placement
qualification. Resume at CV-41, CONFORMANCE.md line 1546.

The CV-41–CV-50 continuation reviewed 166 additional rows. Cumulative
status is 1,253 inventory entries with 368 Verified, 848 Implemented but
insufficiently tested, one Partially implemented, eight Implementation
discrepancy rows, two Target verification required and 26 Not applicable.
CV-43 is an umbrella heading with no independent table vector, and CV-42
lists four informative validation responsibility categories. No new
numbered finding or specification ambiguity was established. CV-45
ASP-N16 reuses accepted A-01 for mixed configuration-dependent deferred
hook checking in `Binder.Aspects.cs`. Ten focused negative probes were
correctly rejected by `vyrc emit-ir`, and `ERR-06` and `SIG-08` were
confirmed against `Lowerer.Allocators.cs` and `LANGUAGE.md` §12.2.2.
Resume at CV-51, CONFORMANCE.md line 1803.

The CV-51–CV-60 continuation completed the remaining 305 inventory rows
(including CV-60.1–CV-60.6 and the amendment coverage index) and reconciled
all 124 specification coverage matrix rows with zero `Unreviewed` entries.
Final cumulative C-016A totals across all **1,558** ledger rows are:
409 Verified, 1,073 Implemented but insufficiently tested, 2 Partially
implemented, 10 Implementation discrepancy (consolidated into A-01, A-09,
A-10, A-11, A-12 and A-13), 12 Target verification required and 52 Not
applicable. No new numbered finding or specification contradiction was
established. Fourteen focused scratch probes ran against Release
`vyrc emit-ir`. The CV-41–CV-50 probe count wording was reconciled to
10 negative probes plus 2 positive semantic-binding probes. **C-016A is
complete as an audit baseline. C-016B–F establish the scoped beta
checkpoint, not exhaustive V1.0 language conformance.** Residual case-level
evidence and the deferred full Vyr source-graph linkage work remain for
C-019/C-020.

### C-016F — Physical benchmark acceptance (31 December 2026)

The owner flashed the O0 and O2 benchmark firmware on a physical Teensy
4.1. GPIO logic-analyser captures yielded 32 complete frames, all with
valid XOR checksums and reported integer ratios. All seven workload
return-value correctness checks passed at both optimisation levels.
The two complete O2 reports were identical (repeated reports of stored
medians, not independent trials). Raw captures are not required in the
repository; [BENCHMARKS.md](docs/BENCHMARKS.md) records the decoded
measurements and checksums.

O2 measured Vyr/C cycle ratios range from 86.1% to 174.2%. The anomalous
increase in interface/function-pointer dispatch timings at O2 in both
languages is deferred to C-019 for investigation. Stack high-water
measurement, post-hardening artifact sizing and broader qualification
remain open. These results establish representative workload acceptance,
not general performance parity or production-level conformance.

C-016 completion establishes v0.5.0 beta readiness as a development
checkpoint; this record does not bump the version or create a tag.
C-017 adds a VS Code
extension and basic developer tooling. C-018 ports Raenix to Vyr. C-019
addresses practical language and compiler refinements informed by that
work. C-020 covers production readiness and release preparation.
v1.0.0 is reserved for a production-ready language and compiler validated
through real software development.

## Phase-level acceptance direction

- C-002–003: source/lexical and syntax fixtures, invalid-input recovery, diagnostics and traceable source spans. Build progressively from the formal grammar; do not claim acceptance of unimplemented syntax.
- C-004–005: native Vyr programs with a demonstrable subset of static methods, primitive operations, evaluation, control flow and required entry/check behaviour. Verify IR and target execution early.
- C-006–009: participating-module resolution, nominal data and representations, collections, checked operations and storage permissions; verify layouts/ABI and observable memory behaviour.
- C-010–012: construction and object model, dispatch, storage providers and release; verify specified metadata/identity, pointer representations, allocation paths and explicit lifetime responsibility.
- C-012R: validated LLVM compiler-rt builtins, no mandatory ARM GNU runtime/toolchain dependency, helper ABI/symbol and reproducibility regressions, O0/O2 physical verification and v0.4.0 release prerequisites.
- C-013–014: absence, recoverable failure, panic, defer, aspects and signals; test evaluation, result capture, cleanup order and non-return semantics under optimisation.
- C-015: native boundaries, assembly, volatile, atomics, target capabilities, sections, relocations and platform contracts. Ensure no illegal fallback behaviour.
- C-016: close all required V1 coverage gaps (including independently resolvable diagnostics in mixed configuration-dependent unapplied aspect bodies) and verify actual hardware, ABI and representative workloads. Compare Vyr with equivalent defined Clang workloads, including DSP, memory, dispatch, stack and code size; investigate major regressions.
- C-017: VS Code extension and basic developer tooling.
  - **C-017A** — Compiler workspace and source snapshot infrastructure (**Complete**, 31 December 2026; `docs/WORKSPACE.md`, `WorkspaceInfrastructureTests.cs`)
  - **C-017B** — Partial semantic recovery and symbol query APIs (**Complete**, 31 December 2026; `SemanticModel.cs`, `SemanticRecoveryAndQueryTests.cs`, `docs/WORKSPACE.md`)
  - **C-017C** — VS Code extension foundation and TextMate grammar (**Complete**, 31 December 2026; `extensions/vscode/`, 9/9 `vscode-textmate` grammar tests passing)
  - **C-017D** — Language server, document synchronisation and diagnostics (**Complete**, 31 December 2026; `src/Vyr.LanguageServer/`, `tests/Vyr.LanguageServer.Tests/`, `docs/LANGUAGE-SERVER.md`, 8/8 protocol integration tests & 9/9 extension tests passing)
  - **C-017E** — IntelliSense and signature help (**Complete**, 31 December 2026; canonical member identity fix, C-017D sync/race fixes, `IntelliSenseProvider.cs`, `IntelliSenseAndRegressionTests.cs`, 13/13 LS tests & 9/9 extension tests passing)
  - **C-017F** — Navigation, references, hover and semantic highlighting (**Complete**, 31 December 2026; forward-ref fix, instance-scoped access, serialized diagnostic delivery, `NavigationProvider.cs`, `NavigationAndSemanticTests.cs`, 18/18 LS tests & 9/9 extension tests passing)
  - **C-017G** — Build integration and developer commands (**Complete**, 31 December 2026; `extensions/vscode/src/{compiler,buildTasks}.ts`, `test/build.test.mjs`, 5/5 build tests & 9/9 grammar tests passing)
  - **C-017H** — Integration testing, performance and VSIX packaging (**Complete**, 31 December 2026; `IntegrationQualificationTests.cs`, self-contained `linux-x64` VSIX `extensions/vscode/vyr-vscode-0.0.1-linux-x64.vsix` 32.18 MB, cold startup 64.5 ms, interactive VS Code follow-ups **C-017H.1** nominal type refs & **C-017H.2** `type`/`layout` fields, `writable`/`view` binding unwrapping and local assignment tokens verified 1 January 2027)
- C-018: Raenix port to Vyr.
- C-019: Practical language and compiler refinements.
- C-020: Production readiness and release preparation, with v1.0.0 dependent on validation through real software development.

## Milestones

| Milestone | Acceptance goal |
|---|---|
| M1 | Met in C-004. Source-authored Vyr produced verified native ARM code and linked Teensy firmware. |
| M2 | Met in C-004 on 29 December 2026. The user confirmed the solid orange success LED after running source-authored Vyr firmware on a physical Teensy 4.1. |
| M3 | Met in C-009 on 30 December 2026. Core structured data, collections, methods, modules and memory operations are operational for the supported subset; the user confirmed solid orange success LEDs on O0 and O2 storage firmware after the startup ordering fix. |
| M4 | Met on 30 December 2026 after C-010–C-012R. Object model, dispatch, explicit allocation and runtime helper witnesses passed on physical Teensy 4.1 at O0 and O2 with compiler-rt 21.1.8 (eight solid orange LED results). v0.4.0 is the subsequent developer-preview checkpoint. |
| M5 | Met on 30 December 2026 after C-013–C-015: the V1 feature implementation checkpoint for the supported Teensy 4.1 target, with ten successful C-015 O0/O2 physical runs after the interrupt witness timing adjustment. Remaining required conformance, ABI and hardware/performance verification are explicitly assigned to C-016. |
| v0.5.0 beta checkpoint | Scoped C-016 audit/remediation and physical O0/O2 benchmark acceptance complete on 31 December 2026; remaining limits documented. |
| M6 | Not yet met: production V1 release requires conformance and ABI evidence, actual target execution and performance validated through real software development. |

## Coverage and phase handoff

For each work package, record:
- Applicable LANGUAGE.md sections, CONFORMANCE.md vectors and accepted architecture decisions.
- Scope, prerequisites, work performed and supported subset.
- Tests added/results, exact build/toolchain environment, host checks and target results (not conflated).
- Coverage gaps, defects, blocked decisions and named future acceptance work.
- Changes to implementation documents and checkpoint/commit information when applicable.

A phase cannot be accepted with unresolved blocking defects. Deferred target checks must be explicitly assigned to a subsequent milestone; never report skipped tests as passed. Existing regressions must pass. Read AGENTS.md before implementation.

## Out of scope

Self-hosting, general-purpose optimisation framework, package management, full language server/formatter/refactoring, mandatory RP2350 or x64 native output, comprehensive ownership analysis and any other V1-deferred semantics. Preserve future architectural flexibility without implementing these.
