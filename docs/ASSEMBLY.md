# Inline and standalone assembly

C-015 uses the raw assembly scanner for both execution forms. The scanner
recognizes comments, literals and escapes and balances braces outside
them. Inline substitutions use the scanner's source spans. Other dollar
characters are escaped for LLVM's assembly template reader.

## Inline operands

Operand preparation follows textual order. Inputs capture values.
Outputs capture directly writable destinations without loading them.
Inouts capture a destination and load it once. Outputs and inouts write
back in textual order. Volatile scalar accesses use the normal exact
8-, 16- or 32-bit memory operations.

LLVM assembly is emitted as `asm sideeffect`. The binder assigns explicit
distinct registers from r0–r6 and r8–r12 and from s0–s31 or d0–d15.
It reserves r7 from operand assignment and tracks the two single aliases
of each double register. Outputs use earlyclobber and inouts have tied
inputs. Narrow integers are sign- or zero-extended on input and truncated
on output. Unsatisfiable constraints are diagnosed during binding or native
lowering. The native witness tests overlapping floating register aliases,
clobbers and mixed operand preparation.

The memory clobber communicates an opaque memory effect to the compiler.
Assembly volatility alone supplies no memory clobber or processor fence.
Explicit instructions supply processor barriers when the platform protocol
requires them. Register clobbers are also passed to LLVM. The caller owns
the control flow, ABI and side effects of the provided instructions.

## Standalone bodies

Standalone methods use the target-native scalar signature. The emitter
writes module assembly with section, Thumb symbol, function type and size
directives. The raw body between the generated label and size directive
is emitted without compiler prologue, epilogue, register saves or runtime
checks. The assembler selects and encodes instructions.

A standalone body can be called from Vyr, registered as an eligible
deferred call, or addressed by its executable symbol. Calling an opaque
body is conservatively memory-effecting. The [native witness](../examples/teensy41-native/README.md)
checks the emitted two-instruction body and the Thumb address bit.

## Hardware acceptance — C-015

On 30 December 2026 the user confirmed solid orange pin 13 LEDs at O0
and O2 for the native witness on a physical Teensy 4.1. This supplements
host and artifact checks of the inline register constraints and standalone
body, mixed operand handling, clobbers and executable Thumb addresses.
The witness does not establish correctness of arbitrary assembly bodies
or exhaust the ABI and register/context preservation matrix. See
[NATIVE.md](NATIVE.md#witnesses) and the
[platform witness](../examples/teensy41-native/README.md).
