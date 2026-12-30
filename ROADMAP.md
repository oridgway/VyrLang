# Vyr Compiler Development Roadmap

**Baseline:** Vyr V1.0; C-000 architecture accepted 29 December 2026.

## Scope and status

C-000 is complete as a design phase. Use LANGUAGE.md for normative semantics and COMPILER.md for architecture. The C-001 and C-004 through C-009 handoffs below record host regression results separately from user-confirmed physical smoke tests.

Status: **Planned**, **In progress**, **Implemented** (verification incomplete), **Verified**, **Blocked**. Design decisions may be accepted without executable verification. Record actual host and target verification separately.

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
| C-010 | Classes, constructors and embedded composition | Planned |
| C-011 | Inheritance, class polymorphism, interfaces and metadata | Planned |
| C-012 | Allocators, providers, acquisition and release | Planned |
| C-013 | Voidability, recoverable failure, panic and defer | Planned |
| C-014 | Compile-time aspects and signals | Planned |
| C-015 | Hardware operations, atomics, assembly and native interoperation | Planned |
| C-016 | Complete language conformance, ABI and hardware/performance verification | Planned |
| C-017 | Compiler V1.0 release preparation | Planned |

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
C-010 awaits approval.

## Phase-level acceptance direction

- C-002–003: source/lexical and syntax fixtures, invalid-input recovery, diagnostics and traceable source spans. Build progressively from the formal grammar; do not claim acceptance of unimplemented syntax.
- C-004–005: native Vyr programs with a demonstrable subset of static methods, primitive operations, evaluation, control flow and required entry/check behaviour. Verify IR and target execution early.
- C-006–009: participating-module resolution, nominal data and representations, collections, checked operations and storage permissions; verify layouts/ABI and observable memory behaviour.
- C-010–012: construction and object model, dispatch, storage providers and release; verify specified metadata/identity, pointer representations, allocation paths and explicit lifetime responsibility.
- C-013–014: absence, recoverable failure, panic, defer, aspects and signals; test evaluation, result capture, cleanup order and non-return semantics under optimisation.
- C-015: native boundaries, assembly, volatile, atomics, target capabilities, sections, relocations and platform contracts. Ensure no illegal fallback behaviour.
- C-016: close all required V1 coverage gaps and verify actual hardware, ABI and representative workloads. Compare Vyr with equivalent defined Clang workloads, including DSP, memory, dispatch, stack and code size; investigate major regressions.
- C-017: stabilise release-facing toolchain, CLI/configuration and diagnostics as appropriate; verify the release build and document supported target/profile, limitations and test evidence. Do not claim V1 conformance if required cases remain unsupported or unverified.

## Milestones

| Milestone | Acceptance goal |
|---|---|
| M1 | Met in C-004. Source-authored Vyr produced verified native ARM code and linked Teensy firmware. |
| M2 | Met in C-004 on 29 December 2026. The user confirmed the solid orange success LED after running source-authored Vyr firmware on a physical Teensy 4.1. |
| M3 | Met in C-009 on 30 December 2026. Core structured data, collections, methods, modules and memory operations are operational for the supported subset; the user confirmed solid orange success LEDs on O0 and O2 storage firmware after the startup ordering fix. |
| M4 | Object model, dispatch and explicit allocation operational |
| M5 | All required V1 language features implemented; remaining verification explicitly identified |
| M6 | V1 release: required conformance and ABI verified, actual target execution and performance validated |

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
