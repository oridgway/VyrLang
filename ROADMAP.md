# Vyr Compiler Development Roadmap

**Baseline:** Vyr V1.0; C-000 architecture accepted 29 December 2026.

## Scope and status

C-000 is complete as a design phase. Use LANGUAGE.md for normative semantics and COMPILER.md for architecture. The C-001 handoff below records host-side results for the driver and toolchain probes.

Status: **Planned**, **In progress**, **Implemented** (verification incomplete), **Verified**, **Blocked**. Design decisions may be accepted without executable verification. Record actual host and target verification separately.

The phases below are work packages, not strict chapter dependencies. Introduce necessary foundations early: minimal entry/panic boundaries, target representation, linking, checked operations and scope cleanup may precede full feature implementation. Each phase must state its supported subset and remaining gaps; do not silently treat unsupported features as valid, implemented or tested.

## Phases

| Phase | Scope | Status |
|---|---|---|
| C-000 | Architecture, engineering decisions and development policy | Design accepted |
| C-001 | Repository, SDK, CLI, external LLVM tooling, testing and target smoke harness | In progress |
| C-002 | Source management, lexer, token/trivia retention and diagnostic foundations | Planned |
| C-003 | Parser, tooling-ready syntax tree and error recovery | Planned |
| C-004 | Symbols, primitive typing, constant evaluation, basic lowering and native code generation | Planned |
| C-005 | Expressions, control flow, static methods and early native execution | Planned |
| C-006 | Modules, imports, visibility and participating-module resolution | Planned |
| C-007 | Composite types, layouts and enums | Planned |
| C-008 | Native arrays, slices and strings | Planned |
| C-009 | Storage access, addresses, readonly/volatile and lifetime-related operations | Planned |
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

Proposed initial subpackages (not new language or architecture decisions):

1. **C-001A — Repository/bootstrap.** Create solution, Vyr.Compiler library, Vyr.Cli executable and Vyr.Tests xUnit project. Establish SDK pin, dependency policy, editor configuration, ignored build outputs, documented build/test commands and basic CI. Include the actual ratified documents in the repository; do not replace LANGUAGE.md/CONFORMANCE.md with summaries.
2. **C-001B — Toolchain discovery and verification.** Select and pin compatible LLVM tools; confirm versions, invocation, diagnostics and target triple/CPU/FPU/ABI options. Verify handwritten, original minimal LLVM IR, optimise it, emit ARM objects and inspect the ELF attributes/disassembly. Exercise representative section/alignment, linkage, volatile and assembly requirements to identify toolchain limitations early. This is a toolchain smoke test, not proof of Vyr conformance.
3. **C-001C — Driver foundations.** Implement small reusable compilation/configuration/toolchain boundaries and basic CLI operations. Decide minimal CLI and vyr.config.json schema within COMPILER.md; report material design uncertainties rather than inventing language semantics. Layout actual directories only as needed.
4. **C-001D — Target smoke harness.** Establish minimal platform startup, linker configuration, required native entry boundaries and helper linkage sufficient for toolchain tests. Link a minimal ARM ELF and generate a Teensy-compatible HEX. Verify execution on actual hardware when available; separately record the host-side results and outstanding hardware work. Do not claim that handwritten LLVM IR constitutes a Vyr program.
5. **C-001E — Acceptance.** Build and test reproducibly; record chosen versions, commands, target settings, evidence, regressions and limitations. If actual Teensy or required tooling is unavailable, mark that verification outstanding and determine whether it blocks the current package or a later named milestone.

### C-001C handoff

C-001C is **Verified (host-side)** on Fedora 43 with .NET SDK 10.0.115, LLVM
21.1.8 and ARM libgcc 15.2.0. The compiler library loads declarative configuration,
selects the Teensy 4.1 profile, discovers external tools and runtime helpers,
and drives verification and object generation from handwritten IR. The CLI
exposes `doctor`.

The Release build completed with zero warnings and errors. All 19 xUnit cases
passed with the pinned-toolchain probes enabled. The sandbox blocked the
`dotnet test` named-pipe connection, so the xUnit executable ran directly.
The suite covers configuration validation, process execution and failure
diagnostics, artifact retention, and all five toolchain fixtures. The O0/O2
probes check ARM ELF attributes, representative machine instructions and
relocatable helper resolution. See [toolchain documentation](docs/TOOLCHAIN.md#7-driver-foundations--c-001c)
for the commands, baseline and the O0 compare-exchange observation.

The relevant language clauses are §§14.2–14.3 and 14.6–14.10. The fixture
probes inform CV-03, CV-52 and CV-59 (AT-05–07 and AT-23), which still require
source-level and native execution coverage. C-001D owns platform startup,
final ELF/HEX and the first hardware smoke test. C-015/C-016 own native helper
execution and closure, atomic lowering and RAM qualification, full ABI and
hardware conformance.

### C-001D handoff

C-001D is **Verified (host-side)** on Fedora 43 with .NET SDK 10.0.115, LLVM
21.1.8 and ARM libgcc 15.2.0. The Teensy 4.1 platform harness includes the
FlexSPI configuration, ROM IVT and boot data, reset and exception vectors,
DTCM stack and static storage setup, and the strict floating-point environment.
The driver links a standalone ELF and converts it to Intel HEX.

The Release build had zero warnings and errors. All 24 xUnit cases passed
with the pinned-toolchain tests enabled. O0 and O2 builds verified the boot
records, ELF and HEX load addresses, section types, vector and native boundary
symbols, linker map and libgcc helper closure. The negative link probe
verified that an undefined dependency prevents HEX conversion.

Coverage traces to LANGUAGE.md §§4.7, 8 (native entry and panic), 10.4,
14.6 and 14.8–14.10, and to the related CV-03 native boundary vectors.
The [platform guide](platforms/teensy41/README.md) records how to build and
flash manually. Physical Teensy boot, LED results and arithmetic remain
outstanding. Record those at the C-001E acceptance review when hardware
results are available. C-001E is pending approval.

C-001 does not implement the full lexer/parser, complete semantics or language server. Keep the smoke harness separate from the eventual Raenix implementation.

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
| M1 | First source-authored Vyr program produces valid native ARM code (C-004/005; not merely C-001 IR smoke) |
| M2 | First native Vyr program runs on actual Teensy 4.1 (as early as practical after M1) |
| M3 | Core structured data, collections, methods, modules and memory operations operational |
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
