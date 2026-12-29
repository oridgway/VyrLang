# Composite types, exact layouts and enums

C-007 extends the participating-module compiler with nominal `type`,
`layout` and `enum` values. Imports retain canonical declaration identity.
Public contracts can use exported nominal types. The binder checks
accessibility in exported stored fields, constants and supported callable
signatures.

The target representation service records size, alignment and stored field
offsets. Ordinary types place fields in declaration order with natural target
alignment and round the final size to aggregate alignment. Exact layouts
have alignment one and advance by each field size or explicit padding count.
Layout member paths retain their classification through nested accesses.
Representation and constant dependencies are resolved with cycle checks,
and arithmetic is checked against the target size limit before recording a
representation.

The binder supports field defaults, associated constants, representation
queries and compile-time assertions. Direct initialisation of fresh storage
writes each supplied field as it completes, then applies defaults in
declaration order and zeros explicit layout padding. Replacement captures
the destination and evaluates the complete RHS before copying. Lowering
uses private storage snapshots across overlapping assignments and calls.
Layout copies include explicit padding. Ordinary implicit padding stays
unspecified. Whole-value replacement is subject to recursive readonly
restrictions. Volatile accesses requiring C-009 support produce diagnostics.

Vyr's private call representation passes aggregate arguments by snapshot
address and returns aggregates through caller-provided result storage. The
callee copies value parameters into its own storage. Direct calls, callable
values and static properties use the same representation. LLVM field
accesses use the byte offset and alignment justified by the storage path.
Freestanding byte copies retain layout padding and avoid hosted memory
helpers. This convention is private to compiled Vyr.

An enum uses its declared integer representation and retains its nominal
identity. Casts to enums check membership before narrowing. Checked casts
use the existing invalid-conversion panic path, and `canCast` tests the same
domain without panicking. Switch exhaustiveness uses the declared values.

## Verification

| Authority and vectors | C-007 evidence |
|---|---|
| LANGUAGE.md §5, CV-01 (L-004), CV-15 | Size, alignment, offsets, nesting, explicit and implicit padding, defaults, checked representation size, readonly restrictions |
| CV-16 | Canonical identity through imports, unrelated declarations, and cross-module value containment |
| CV-51 | Composite constants and field extraction, representation queries, static assertions and dependency cycles |
| CV-57, CV-58 | Export visibility, recursive layout-member paths and unaligned field access |
| LANGUAGE.md §5 enum and value rules | Explicit member values, checked casts, switch exhaustiveness and aggregate value-copy semantics |

The Release build completed with zero warnings and errors. All 349 xUnit
cases passed with the opt-in toolchain enabled. The in-process runner was
used because the sandbox blocked the test CLI's named pipe. LLVM 21.1.8
and ARM libgcc 15.2.0 produced the O0 and O2 ARM object, ELF and Intel HEX
images. The tests verified the LLVM IR, an unaligned field load, ARM object
attributes, initialised ELF bytes, HEX termination and ELF symbol resolution.
Host-retargeted tests ran the witness and exercised overlapping copies of
layout values with nonzero explicit padding at both optimisation levels.

Board acceptance remains pending for the [C-007 witness](../examples/teensy41-composites/README.md).
The checks cover the implemented subset. Arrays, slices and strings remain
C-008 work. General storage mappings and volatile operations remain C-009
work. Instance types, error contracts and general native ABI verification
remain assigned to their later phases.
