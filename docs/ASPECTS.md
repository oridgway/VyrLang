# Compile-time aspects

C-014 implements §12.1 in the source compiler. An aspect names a module
declaration. Imports preserve its identity, including duplicate-application
checks through aliases. Configuration values are evaluated at the application
site. Hook names and aspect constants bind in the declaring module, with
independent lexical scopes and no target-class privileges.

For a concrete application, the binder substitutes configuration constants
and resolves hook state types and local extents. It checks exact before and
after state identity. An unapplied aspect is checked for configuration
eligibility, declaration structure, independently bindable constants and
hooks, and direct forbidden transfers or reservations. In mixed
configuration-dependent code it also checks independent expression
statements and static assertions that can bind without unresolved locals.
Diagnostics that require a configuration-dependent local or expression are
completed when a concrete application is bound. There is no symbolic
constant evaluator for unapplied bodies.

## Lowering and completion

Each concrete application binds private synthesized before and after methods.
The composed callable invokes its before hooks in declaration-list order.
A stateful before method captures its yield before running its local defers
and returns the state by the existing scalar or aggregate ABI. The composed
invocation saves that value independently of other applications and
recursive invocations. Nested handlers retain their own yield targets.

Each ordinary, absent or failed completion captures its outgoing value,
runs method-local defers and incomplete-acquisition cleanup, and calls
after hooks in reverse order before returning the completion. Hook-local
defers complete before the next step. Panic has no path to any remaining
hook or cleanup. Neither binding nor execution requires aspect objects or
dynamic registration.

The composed implementation is the target of direct, super, virtual,
interface, callable-reference and signal delivery paths. Overrides choose
their own composition. Entry adapters and allocator calls invoke the same
composed implementation. C-015 subsequently implemented native export composition.

## Verification

The [normal witness](../examples/teensy41-aspects/README.md) observes
CV-43/CV-44 ordering, independent recursive state, nested handler yields,
result delivery after cleanup, implementation selection and composition on
accessors, entry and allocator calls. The [fatal witness](../examples/teensy41-aspect-panic/README.md)
checks before-hook delivery and skipped method cleanup and after hooks.
The managed suite covers representative CV-45 declaration, configuration
and application rejection. Both witnesses built reproducibly at O0 and
O2 and passed Cortex-M7 emulation. The subsequent physical results are
recorded below.

## Hardware acceptance — C-014

**Date:** 30 December 2026.  
**Target:** Physical Teensy 4.1.  

The user confirmed a solid orange pin 13 LED for both aspect witnesses
at O0 and O2.

| Witness | O0 | O2 |
|---|---|---|
| Normal aspect composition | Pass | Pass |
| Fatal aspect panic | Pass | Pass |

The normal witness checks ordered hooks, independent recursive state,
nested handler yields, method and hook defers, failable completion and
composition through entry, accessors, allocation, virtual, super,
interface and indirect calls. The fatal witness deliberately raises
a panic; the success LED requires the expected message length and
trace of before hooks and body, with method-local defer and after hooks
skipped.

These four hardware results supplement the C-014 host record of 560
passing automated tests across all features, reproducible native
artifacts and Cortex-M7 emulation. No fresh automated run, instrumented
trace or latency measurement was reported.

## C-016B diagnostic remediation

C-016B resolved **A-01** in
[Binder.Aspects.cs](../src/Vyr.Compiler/Semantics/Binder.Aspects.cs) by
replacing the flat descendant scan for deferred configuration-dependent hooks
with scoped recursive checking (`CheckDeferredBlock` /
`CheckDeferredStatement`). Locals, constants, conditions, nested blocks,
loops and switches that do not depend on configuration parameters or
unavailable locals are bound and diagnosed normally without inventing
configuration values. Genuinely dependent constructs remain deferred until
concrete application. Regressions live in
[FrontendRemediationTests.cs](../tests/Vyr.Tests/FrontendRemediationTests.cs).

The implementation still has no symbolic constant evaluator for unapplied
bodies; rules that genuinely depend on configuration remain checked at each
application. Native export composition was subsequently implemented in C-015
and exercised by the native witness at O0 and O2. See
[NATIVE.md](NATIVE.md#witnesses).
