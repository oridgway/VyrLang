# Vyr — Development agent instructions

## Purpose

Implement `vyrc`, a native systems-language compiler for Vyr V1.0. Initial host Fedora/Linux, initial output target Teensy 4.1 / Cortex-M7 (RT1062). The compiler is C#/.NET 10 with handwritten lexer/parser and textual LLVM IR; execute external LLVM tools. No LLVMSharp.

## Authority and scope

- Read the relevant LANGUAGE.md clauses before implementing a feature. It is the frozen normative language contract; compiler behaviour or historical discussions do not supersede it.
- Follow accepted COMPILER.md architecture. CONFORMANCE.md supplies derivative test vectors, not independent semantic authority. ROADMAP.md defines current work packages and progress.
- Implement the assigned phase/subset only. Make ordinary engineering decisions autonomously; local refactoring is permitted. Do not independently change language semantics, weaken guarantees, add deferred syntax/features or materially change architecture.
- If a genuine specification issue blocks work, report the exact clauses, conflict, implementation impact and possible resolutions. Stop affected work pending explicit approval; continue unaffected work where practical.
- Keep the end goal in view: conforming, performant embedded Vyr for Raenix/Musique. Do not build a general-purpose framework, optimisation engine, package manager, full language server or additional mandatory target prematurely.

## Architecture invariants

- Separate source/lexer/parser, semantic binding, lightweight lowering, textual LLVM IR generation and external toolchain execution.
- AST immutable after construction; retain source text, full token/trivia stream and accurate spans. Recover from incomplete syntax; partial semantic results support future IntelliSense. Never emit code from an invalid compilation. Keep the reusable compiler library independent of the CLI.
- Per-compilation state and canonical symbols/types. Target profile selected before semantics. Dedicated source-semantic constant evaluator and shared representation/layout service.
- Structured IR emitter with direct string emission where simpler. LLVM handles general optimisation and eligible SSA promotion. Verify emitted IR. Preserve evaluation order, checked operations, cleanup, aliasing, volatile/atomic semantics, floating-point permissions and representation contracts; do not assume C/Clang semantics.
- Board/platform owns startup, memory map, linker scripts and peripheral/OS policy. No implicit managed runtime, heap, scheduling, forbidden atomic fallback or hidden services in Vyr output.
- Keep diagnostics structured and source-located; distinguish errors, warnings and info from syntax/semantic/etc. categories. Codes can change before stabilisation. Warn on reliably detectable UB without changing validity; no blanket UB rejection or mandatory comprehensive analysis.

## Repository and tests

- Initial projects: src/Vyr.Compiler, src/Vyr.Cli, tests/Vyr.Tests. Use .NET SDK and pinned NuGet/LLVM dependencies, standard `dotnet build` and `dotnet test`, xUnit and standalone .vyr fixtures for integration tests. Add projects/directories only for a demonstrated need.
- Test each feature alongside implementation. Trace conformance fixtures to normative clauses and applicable vector identifiers; keep known coverage gaps explicit.
- Distinguish acceptance/rejection, specified values/effects, panic, recoverable failure, implementation-defined outcomes and UB. UB is not a test requiring a particular execution outcome or rejection. Verify suitable code-generation properties without insisting on exact sequences absent a requirement.
- Run relevant existing regressions. Add a regression test for reproducible defects before or alongside the fix. Never change a correct expectation solely to obtain a pass.
- Separate host test results, native ABI verification and actual Teensy hardware results. Do not claim a test was run or passed when it was not. Optimisation-sensitive tests must check semantics at appropriate levels (broad O0/O2).
- Preserve reproducibility. Do not commit generated temporary objects, IR, firmware or results except deliberate fixtures. Do not bundle LLVM binaries into the repository.

## Work package handoff

1. Identify scope, prerequisites, relevant clauses and acceptance criteria.
2. Implement, build and run applicable tests; fix regressions.
3. Record changes, evidence, supported subset, coverage gaps, unresolved blockers and outstanding target verification.
4. Update ROADMAP.md and implementation documentation as needed. Keep normative semantics in LANGUAGE.md, without unauthorised edits.
5. Report succinctly. Await acceptance at phase boundaries before advancing beyond the assigned scope. Provide buildable, regression-tested checkpoints for version control.

Prefer simple, readable implementation over speculative abstraction. Keep detailed technical explanations in repository documentation rather than duplicating it in progress messages.
