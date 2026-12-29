# Vyr Compiler Architecture

**Status:** C-000 accepted — initial implementation baseline (29 December 2026).

This document specifies engineering decisions for `vyrc`, the Vyr compiler. It does not define or amend language semantics. `LANGUAGE.md` V1.0 remains authoritative; `CONFORMANCE.md` derives test requirements from it. Detailed implementation decisions not constrained here may be made during development. Report genuine specification contradictions and request approval before changing accepted semantics or materially changing architecture.

## 1. Technology stack (C-000.1)

- **.1–.2:** Implement the compiler in C# on .NET 10 (LTS).
- **.3:** Generate textual LLVM IR (`.ll`). Use the external LLVM toolchain; do not use LLVMSharp, custom managed/native bindings or an in-process LLVM dependency.
- **.4:** Pin the SDK, NuGet dependencies and compatible external LLVM tools. Validate exact versions and Cortex-M7 support in C-001. Upgrade deliberately with regression testing. Do not assume the host system LLVM version is suitable.
- **.5:** Handwritten lexer and recursive-descent parser with appropriate expression precedence parsing.
- **.6:** LLVM native toolchain, including verification, optimisation, native object generation, LLD and object/firmware inspection and conversion. Retain GNU tool interoperability where appropriate. Target firmware upload is platform tooling.
- **.7:** xUnit for automated tests.

The C# runtime is a dependency of the host compiler, not of compiled Vyr programs.

## 2. Compiler architecture (C-000.2)

- **.1–.2:** A modular, multi-pass compiler with clearly separated responsibilities.

```text
Compiler driver / compilation context
    Source management -> Lexer -> Parser -> AST
    -> Semantic analysis -> Bound tree
    -> Semantic lowering -> Lowered representation
    -> Textual LLVM IR emitter
    -> External LLVM tools -> Object / executable / firmware
```

- **.3:** Select an explicit target profile before semantic analysis. The profile supplies representation and capability information wherever it is needed, including constant evaluation.
- **.4:** The driver orchestrates stages, configuration, output selection and external tools rather than implementing the stages. Support stopping after checking, IR emission, object emission or linking, as appropriate. Exact CLI syntax is deferred.
- **.5:** Each compilation owns its sources, symbols, diagnostics, target and configuration. Avoid global mutable compiler state. Independent compilations in a process must be possible; parallel compilation is not required.
- **.6:** Delegate general optimisation to LLVM. Implement Vyr-mandated constant evaluation and semantic lowering independently. Do not add a separate optimisation framework absent a measured need.
- **.7:** Freestanding output. Required helpers may be emitted or linked, but there is no implicit managed runtime, heap, GC, object-registration, scheduler or OS dependency.

## 3. Internal representations (C-000.3)

### 3.1 Syntax and tooling foundations

- **.1:** Three principal internal representations: AST, bound tree and a lightweight lowered representation. LLVM IR is the backend output.
- **.2 (revised Option C):** Tooling-ready AST. Retain original source text and the complete token stream (including trivia, which may be stored separately). Preserve accurate source spans. Represent missing/erroneous syntax and recover where practical. Support useful partial semantic results for invalid/incomplete input. A conventional AST is sufficient; a full-fidelity CST is not required.
- **.3:** AST immutable after construction. Binding does not modify parsed syntax.
- **.8:** Strongly typed C# classes/records and pattern matching as appropriate. No generic property-dictionary node model or premature arena optimisation.

The compiler frontend must be usable independently of the CLI and external LLVM toolchain. A future language server should reuse this frontend, source positions, symbols, binding and diagnostics. IntelliSense is an architectural objective; the server, incremental parsing/analysis, formatter and refactoring tooling are not C-000/V1 deliverables.

### 3.2 Bound tree and lowering

- **.4:** The bound tree represents resolved language semantics: expression types, symbols, methods/constructors, conversions, referent and value categories, storage-access permissions, readonly/volatile access, and constant classifications. LLVM emission must not perform source-level name resolution or type checking.
- **.5:** Lower complex semantics into explicit execution operations (e.g. temporaries, calls, storage operations, blocks and branches), including evaluation order, checks, scope cleanup, construction, failure/absence, dispatch and aspects. Use a lightweight representation; do not recreate LLVM or build a general-purpose optimisation IR.
- **.6:** Canonical symbol and type identities within a compilation. Preserve nominal identity; do not infer compatibility from matching names or shape.
- **.7:** Preserve source provenance in relevant representations, including synthetic operations where applicable. This provides a basis for later native debug information without requiring comprehensive DWARF support now.

## 4. Semantic analysis (C-000.4)

- **.1:** Logical stages: declaration collection; declaration/import/type/signature resolution; constant and representation resolution; body binding; semantic validation. Real dependencies may interleave resolution stages. Avoid rigid passes that cannot resolve legitimate dependencies.
- **.2:** Establish symbols before resolving their contents. Forward visibility does not erase specification-defined declaration-order, access or scope restrictions.
- **.3:** Dependency-aware resolution with explicit states (unresolved, resolving, resolved, failed or equivalents). Detect invalid dependency cycles; distinguish recursive reference structures from invalid recursive value containment.
- **.4:** Implement Vyr-specific contextual typing and nominal compatibility. No general inference/constraint solver.
- **.5:** Dedicated constant evaluator implementing source-language arithmetic, conversions, checks, classification and target representations. Distinguish immediately known constants, symbolic link-time values and runtime values. Do not use LLVM optimisation to determine language validity. No general compile-time interpreter.
- **.6:** Central representation service for sizes, alignment, field offsets, padding, collection representations, object layout and required metadata/dispatch layout. Semantic analysis and code generation consume the same authoritative representation facts.
- **.7:** Control-flow analysis of semantically resolved bodies to enforce specified reachability, return/non-return and initialisation/construction constraints. Preserve scope exit semantics. No mandatory comprehensive ownership/lifetime analysis.
- **.8:** Recovery symbols/types and partial results may support diagnostics and future IntelliSense, but invalid compilations must not proceed to code generation.
- **.9 (clarified):** Respect the specification's distinct classifications: mandatory rejection, required runtime panic, recoverable failure, specified behaviour, implementation-defined behaviour and UB. Warn when UB can be identified through practical, sufficiently reliable analysis; prefer high-confidence potential-UB diagnostics over speculative noise. No universal UB detection or instrumentation is required. Optional diagnostics must not change language validity; project-configured warnings-as-errors are a voluntary build policy.

## 5. LLVM integration (C-000.5)

- **.1 (clarified Option B):** Dedicated structured textual IR emitter for ordinary instructions, functions, blocks, globals, attributes and metadata. Direct string emission is acceptable when it is simpler, especially for edge cases. No requirement to model every LLVM instruction as a C# object.
- **.2:** Emit straightforward valid LLVM IR; use SSA values for suitable temporaries and memory slots for mutable locals where appropriate. Delegate eligible promotion to LLVM. Preserve address identity, lifetime, volatile/atomic effects and representation requirements. No separate complete SSA construction framework.
- **.3:** Initially generate one LLVM module per compilation unit comprising participating Vyr modules. Source-module and LLVM-module boundaries are independent. Finer-grained native compilation/caching may be considered later.
- **.4:** Map source semantics deliberately: integer wrapping, checked conversions/bounds, evaluation order, volatile widths/accesses, permitted floating-point flags, aliasing, non-return/loop progress, section placement and alignment. Do not import C/Clang assumptions (e.g. unjustified overflow, noalias or mustprogress attributes) into Vyr. The specification, not convenient LLVM behaviour, defines validity and observability.
- **.5:** Verify generated LLVM IR before optimisation/object emission. Invalid generated IR is an internal compiler defect, not an ordinary source-level diagnostic.
- **.6:** Dedicated toolchain component manages executable paths, arguments, failures, diagnostics and intermediate outputs. Verification/optimisation, object generation (llc or Clang), LLD and objcopy form the initial pipeline; confirm exact commands in C-001.
- **.7:** Provide conventional O0/O1/O2/O3/Os/Oz profiles. Optimisation settings may not change language semantics. Independent semantic options (e.g. permitted floating-point configuration) remain independent.
- **.8:** Link compatible compiler-rt routines or emit Vyr-specific freestanding helpers only as needed; ensure transitive dependencies and ABI meet specification requirements. No implicit OS/heap/runtime service or forbidden atomic fallback. Diagnose unsupported required operations rather than weakening them.
- **.9:** Allow inspection/retention of raw and optimised IR, target assembly, objects and linker maps; no obligation to retain every intermediate in normal builds.

## 6. Targets and project configuration (C-000.6)

- **.1:** Separate compiler semantics, target architecture/ABI/capabilities and board/platform policy.
- **.2:** Initial target per LANGUAGE.md §14.8–14.10: NXP i.MX RT1062 / Teensy 4.1, Cortex-M7, Armv7E-M Thumb, little-endian 32-bit, FPv5-D16, AAPCS32 VFP hard-float ABI, freestanding. Confirm exact LLVM triple, CPU, feature flags and data layout in C-001; do not substitute host representations.
- **.3–.4:** Explicit profile data and specialised code only where needed. Expose primitive sizes/alignments, ABI, operation capabilities (including atomics and volatile), assembly constraints, section, symbol/relocation requirements. Do not build a comprehensive hypothetical multi-architecture framework.
- **.5:** Platform owns boot records, vectors, FlexRAM, memory map, stacks, linker script, cache/FPU startup and related policy. Compiler implements specified entry/panic boundaries, required passive initialisation, storage/section retention and ABI contracts. Use a minimal platform test harness initially; existing Raenix experience may inform it.
- **.6:** Keep compiler-managed internal ABI distinct from prescribed native interoperability ABI. Use conventional LLVM calling conventions where compatible. Do not impose foreign aggregate/object ABI or weaken Vyr representation requirements.
- **.7:** Inline assembly and standalone assembly are separate facilities. Standalone bodies must not acquire compiler-inserted body instructions. Use LLVM/native assembler tooling; verify concrete emission mechanisms in C-001 and relevant feature phases.
- **.8:** Preserve future multicore compatibility: no single-core-derived atomic guarantees, no implicit interrupt masks or scheduler dependencies. Target capabilities and specified memory ordering govern lowering. Platform/OS supplies policy.
- **.9:** Cortex-M7 first. Cortex-M33/RP2350 and x64 native execution are not required V1 targets. Optional host-native test support may be considered if useful without diverting from initial target requirements.

### 6.10 Project configuration

- **.10a:** Standard project manifest: `vyr.config.json`, declarative and initially simple. Describe participating sources, target, output kind, compiler settings, native link inputs/script and artefact settings as needed.
- **.10b:** Retain direct compilation of `.vyr` files without a manifest.
- **.10c:** Resolve project-relative paths relative to the manifest directory.
- **.10d:** Explicit CLI options may override eligible project settings.
- **.10e:** Validate configuration and report unknown/invalid properties.
- **.10f:** Reuse configuration loading for the future language server.
- **.10g:** Configuration cannot override normative target representations or ABI.
- **.10h:** No package management, dependency downloading or executable build scripts in the initial manifest.

Detailed JSON property names/schema are deferred to driver design. Future versions may consider declarative linker-script generation or replacement; no such facility is mandated in V1.

## 7. Diagnostics (C-000.7)

- **.1:** Structured diagnostics: identifier, severity, message, primary source span, optional related spans and explanatory notes. Presentation is separate from detection.
- **.2 (clarified):** Diagnostic codes (e.g. VYR2001) aid testing and configuration. Codes are provisional during development; stabilise before a mature release. Exact wording is not normative unless the language specification explicitly prescribes it.
- **.3:** Central source manager using source identity and offsets in decoded text. Convert centrally to accurate line/column and future editor positions; implement Vyr UTF-8 and line-break rules faithfully.
- **.4:** Recover from errors and report independent failures, suppressing misleading cascades. Do not generate code for an invalid compilation.
- **.5 (clarified):** Initial severity: error, warning, info. Related notes can accompany any. Severity and category are independent (e.g. syntax error, UB warning). Categories may grow organically; no exhaustive scheme required now.
- **.6:** Support enabling/disabling individual optional warnings, per-warning or global warnings-as-errors, and project warning policy. Mandatory errors cannot be disabled. Defer elaborate warning groups/suppression constructs.
- **.7:** Distinguish user source diagnostics, configuration, toolchain/linker failures and internal compiler errors. Do not misrepresent compiler defects as invalid source.
- **.8:** Human-readable terminal and machine-readable JSON diagnostic output.

## 8. Testing and verification (C-000.8)

- **.1:** Five suites: unit, language conformance, code generation, target verification, performance. xUnit where practical; external execution/hardware harnesses as needed.
- **.2:** Map executable conformance fixtures to relevant normative clauses and applicable CONFORMANCE vector labels. Preserve regression issue IDs where relevant. Implement coverage alongside features; track omitted/blocked tests explicitly.
- **.3:** Standalone `.vyr` fixtures with expected outcomes for integration/conformance. Small embedded source fragments are acceptable in unit tests. No custom testing language.
- **.4:** Test acceptance, rejection, defined value/effect, panic, recoverable failure, implementation-defined choices and UB classification separately. UB fixtures do not demand execution, a particular result or mandatory rejection. Use real runtime inputs for checks that must not be constant-folded.
- **.5:** Test token/syntax, bound semantics, IR, machine-code/ABI and execution at suitable levels. Avoid brittle exact output requirements unless mandated by a representation or boundary contract.
- **.6:** Most tests run without hardware; execute applicable native/ABI tests on the actual target before declaring target conformance. Add hardware harness incrementally, potentially via USB serial.
- **.7:** Broad execution coverage at O0 and O2, targeted coverage at other levels and optimisation-sensitive operations (including LTO where available and relevant to a required contract). Investigate and regress incorrect lowering.
- **.8:** Compare equivalent defined Vyr/C workloads using matching Clang/LLVM target settings. Measure cycles, code size, stack use, dispatch, memory and DSP loops. Investigate disproportionate regressions; do not impose speculative fixed thresholds.
- **.9:** Reproducible compiler defects should receive a regression test before or alongside their fix. Test changes require a genuine test defect or an approved specification correction; never change expectations merely to pass.

Separate compiler verification, language conformance, target ABI verification and hardware/performance validation. Passing host tests is not proof that firmware is correct.

## 9. Repository organisation (C-000.9)

- **.1–.3:** Single repository with few C# projects. `src/Vyr.Compiler` reusable library, `src/Vyr.Cli` executable `vyrc`, `tests/Vyr.Tests` xUnit tests and `tests/fixtures`. Organise compiler components in namespaces/directories; split projects only for a real architectural/dependency reason.
- **.4:** Root documents: LANGUAGE.md, CONFORMANCE.md, COMPILER.md, ROADMAP.md, AGENTS.md, README.md. Avoid duplicating semantics; reference normative clauses. Supporting docs in `docs/`.
- **.5:** Pin SDK (global.json) and dependencies; document external LLVM version and executable configuration. Do not commit LLVM binaries.
- **.6:** Standard dotnet build/test; supplementary scripts where required for toolchain validation, benchmarking and firmware/hardware workflows.
- **.7:** Ignore generated C# outputs, IR, objects, firmware, transient results and benchmark output. Deliberately curated test/regression fixtures are exceptions.
- **.8:** Fedora/Linux-first development; avoid avoidable host-specific dependencies. Automate host builds/regressions; hardware validation separately executed. No obligation to support every host OS initially.

Suggested initial layout (create only directories that have a use):

```text
Vyr/
  src/Vyr.Compiler/
    Source/ Lexing/ Syntax/ Parsing/ Symbols/ Semantics/
    Lowering/ CodeGen/ Targets/ Diagnostics/ Toolchain/
  src/Vyr.Cli/
  tests/Vyr.Tests/
  tests/fixtures/
  benchmarks/
  examples/
  tools/
  platforms/
  docs/
  LANGUAGE.md
  CONFORMANCE.md
  COMPILER.md
  ROADMAP.md
  AGENTS.md
  README.md
  global.json
  .editorconfig
  .gitignore
  Vyr.sln
```

## 10. Implementation process (C-000.10)

- **.1:** LANGUAGE.md governs semantics; COMPILER.md governs accepted architecture within that contract; CONFORMANCE.md derives test requirements; AGENTS.md governs development workflow; ROADMAP.md records scope/progress. Resolve conflicts in favour of the normative language contract; report discrepancies. Existing compiler behaviour is not authoritative.
- **.2:** Bounded agent autonomy. Implement ordinary algorithms, organisation and details within accepted constraints. Do not change language semantics, weaken guarantees, add features, materially change architecture or remove required tests without approval.
- **.3:** Implement scoped, reviewable work packages: define prerequisites and acceptance criteria, implement, test, review, accept and record. Target working/testable states at boundaries.
- **.4:** On a genuine specification ambiguity/conflict, identify clauses, explain impact, propose options and defer affected work until explicitly resolved. Continue unaffected work where practical. Corrections require explicit approval and specification revision.
- **.5:** Status vocabulary: Planned, In progress, Implemented (verification incomplete), Verified, Blocked. Record host verification separately from outstanding target verification.
- **.6:** Phase acceptance requires scope delivered, applicable conformance and regression tests passing, docs updated, no unresolved blocking defects and explicit outstanding verification/limitations. Deferred target verification may be assigned to a named subsequent milestone; do not call unperformed verification passed.
- **.7:** Permit necessary local refactoring; discuss material architectural changes first.
- **.8:** Meaningful version-control checkpoints at accepted phase boundaries: buildable, applicable tests passing, roadmap up to date and clear changes recorded.
- **.9:** Scope V1 toward a conforming, performant Cortex-M7 compiler for Raenix/Musique. Do not implement self-hosting, general optimisation frameworks, package management, full language server, additional mandatory targets, comprehensive lifetime analysis or deferred language features merely for possible future use.

## Deferred engineering decisions

Exact pinned toolchain versions, CLI commands, manifest schema, concrete emission strategy, diagnostic numbering, fixture metadata format, internal private ABI details where the specification allows freedom, and performance thresholds are not ratified here. Resolve within accepted architecture and language semantics. Target capabilities and native ABI claims require evidence, not assumptions.
