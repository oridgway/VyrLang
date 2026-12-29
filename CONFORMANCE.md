# Vyr V1.0 — Conformance vectors

**Status:** V1.0 companion — reconciled 29 December 2026 against the frozen *Vyr Language Specification V1.0.md* (Library revision 5, following the Neon and Claude amendments; canonical specification filename in the compiler project: `LANGUAGE.md`). These vectors derive from that specification and do not override it. No compiler, ABI or hardware tests have been executed by this reconciliation.

## How to use this document

The numbered specification sections (written §x.y, including nested subsections) refer to the current consolidated Vyr V1.0 specification, not the earlier ratified document or historical chapter numbering. The historical decision/test identifiers in these tables are stable coverage labels; some are repeated across independent probes. A suffix-only label is scoped to its original family, shown in the group heading. Group selectors CV-01 through CV-59 identify the retained source blocks; CV-60 adds focused final-amendment coverage. Group selectors are not individual test identifiers. Historical identifiers and revision labels are coverage provenance only. The earlier consolidation record describes original source ranges, not the current requirement authority.

Distinguish compilation acceptance/rejection, specified values and effects, recoverable failure, runtime panic, UB classification, documented implementation choices, and platform-dependent verification. A UB case does not demand execution, diagnostics or a particular outcome. Exercise independent negative variants separately. For fixture-level elaboration, derive concrete tests from the referenced normative chapters; never interpret an old decision label as a superseding requirement.

## CV-01 — Core lexical, numeric, data and storage vectors

**Specification:** §2.1–2.4, §4.1–4.9, §5.1–5.6, §6.2.2, §7.1–7.9, §10.1–10.8, §13.4, §14.2.


**Informative.** This companion derives test requirements from the Vyr Language Specification (Chapters 0–14 and Appendices A–C). It introduces no independent language rules. If a vector appears to conflict with the specification, report the discrepancy and apply the specification as authority. Tests are independent; use the final V1 syntax and the fragment conventions in §0.2. Supply eligible surrounding declarations, handlers, storage and platform prerequisites except where the test deliberately varies them. Use runtime inputs not known under §13.4 for runtime failure tests. No particular instruction sequence or UB outcome is required.

| Decision | Test / condition | Required outcome |
|---|---|---|
| L-001 | Nested block comment containing a second block comment | Accepted; comment contents do not form executable tokens |
| L-002.7,11 | `var n = 1;` | Compilation error: unresolved numeric type |
| L-002.11 | `var n: u8 = 1;` | Accepted, value 1 |
| L-002.8 | Assign a typed u32 to u8 without conversion | Compilation error |
| L-002.9,22 | `const N: u8 = 250 + 10;` | 4 |
| L-002.12 | i8 minimum divided by typed −1 | −128; remainder 0 |
| L-002.12 | Integer division/remainder by zero | Compilation error if known; otherwise panic |
| L-002.13,25 | Convert −1.9 f32 to i32 | −1 |
| L-002.13,25 | Convert NaN to i32 | Compilation error if known; otherwise panic |
| L-002.14 | Shift u8 by typed 8 | Compilation error if known; otherwise panic |
| L-002.15 | Convert typed u32 value 256 to u8 using `as` | Compilation error if known; otherwise panic |
| L-002.16 | Convert U+D800 from u32 to char | Compilation error if known; otherwise panic |
| L-002.17a / L-008.26 | Native text containing embedded U+0000 | Valid text; no mandatory terminator; double-quoted contextual literal syntax L-009.5 |
| L-002.20 | Maximum address plus one byte | Wrap to zero |
| L-002.21 | `u32.reinterpret(1.0 as f32)` | 0x3F800000 |
| L-002.23 | `u8.truncate(0x1234 as u16)` | 0x34 |
| L-002.24 | `u8.canCast(256 as u32)` | false; no panic |
| L-002.27 | Typed u8 shifted by typed u32 | Compilation error |
| L-002.28 | Typed float zero divided by zero | NaN; no panic |
| L-002.29 | `1__000` or `0x_FF` | Compilation error |
| L-003.3–4 | Ordinary value/reference variable without an initialiser (not a raw reservation or embedded object/array); const with `uninitialized` | Compilation error for each |
| L-003.8 | Declare a local variable with an accessible enclosing local's name | Compilation error |
| L-003.10 | Static field initialiser requiring a runtime call | Compilation error |
| L-003.11 | Write through readonly value access | Compilation error |
| L-003.12 | Two explicit volatile reads of one register | Both reads retained, in required order |
| L-003.13–15 | Assignment used as expression; compound assignment; increment | Compilation error for each |
| L-004.3–5 | layout with u8 followed by u32 | Size 5; second offset 1; alignment 1 |
| L-004.7 | layout containing an ordinary type directly or through nested arrays | Compilation error |
| L-004.8–9 | Omit required field without default; duplicate field initializer | Compilation error for each |
| L-004.9 | Named initialisers supplied in reverse declaration order | Evaluated in source order |
| L-004.10 / AUD-02.27 | Independently declared types with identical ordered fields/qualifications | Compilation error on direct interchange |
| L-004.10 | type and layout with identical fields | Direct assignment/conversion rejected |
| L-004.11 | Layout literal with explicit padding | Padding bytes initially zero |
| L-004.11 | Copy layout with nonzero padding | Padding preserved |
| L-004.11 | Copy aggregate containing nested volatile field | Compilation error |
| L-004.12 | Compare two composites with equality | Compilation error |
| L-004.13 | Offset of u32 following u8 in layout | Compile-time usize value 1 |
| L-004.15 | Empty type or recursive containment through arrays | Compilation error |
| L-004.16 | Duplicate enum member values or enum arithmetic | Compilation error |
| L-005.3 | `view` or `writable` applied to a literal outside the explicit literal-backed observational `view Slice<char>` exception (L-009.15) | Compilation error |
| L-005.4–5 | Create writable binding to a, duplicate binding, rebind first to b, write through first | Only b modified; second storage access still targets a |
| L-005.6 | Create view of readonly storage then attempt a write | Compilation error |
| L-005.7 | Initialise storage access with null (unbound identifier) | Compilation error |
| L-005.8–9 | Obtain address of volatile field or map raw address | No target read, write or default initialisation |
| L-005.10 | storage access field in composite, including nested array | Compilation error |
| L-005.12 | Static local variable | Compilation error |
| L-005.13 / L-005A.3 | Local construction followed by ordinary scope exit | No allocator invocation; local storage expires after defers |
| L-005.15 | Explicit allocator construction with a failed handler using an instrumented allocator | Selected allocator receives required size/alignment before construction |
| L-005.16 (superseded) / L-005A.15p | Release allocator-managed object through original allocator | Allocation invalid; all aliases stale; no resource cleanup or slot rewriting |
| L-005.17 | Register cleanup A then B; exit block normally | B executes before A |
| L-005.17 | Register call with a value argument, change variable, exit scope | Call receives original captured value |
| L-005.17 | Exit nested scopes by return/break/continue | Registered operations for exited scopes run inner-to-outer, each LIFO |
| L-005.18 | Assignment of object reference | No implicit ownership transfer or memory management |

## CV-02 — Callable conformance vectors

**Specification:** §3.1, §7.6, §8.1, §8.9, §9.1, §10.7, §11.1–11.3.


| Decision | Test / condition | Required outcome |
|---|---|---|
| L-006.21 | Module const `CALCULATED: u32 = SAMPLE_RATE * 8` with preceding typed constant | Accepted; compile-time value |
| L-006.21 | Module runtime var, ordinary function or executable statement | Compilation error each |
| L-006.3–5 | Assign value parameter; rebind access parameter; write through view | Compilation error each |
| L-006.5 | Forward writable parameter without explicit writable expression | Compilation error |
| L-006.5 | Pass two writable arguments aliasing same target | Accepted; no exclusivity assumption |
| L-006.6 / L-011.11–12 | Ordinary class parameter; direct compatible construction argument | Valid; local storage duration follows §10.1–10.2 and §10.2, §10.6 |
| L-006.6 / L-011.11 | Qualified class parameter or qualified object argument | Compilation error |
| L-006.7 | Non-voidable value-returning method with only unreachable value return or normal fallthrough | Compilation error |
| L-006.7 | never method with reachable return or normal fallthrough | Compilation error |
| L-006.7 | Return local value then deferred mutation of local | Caller receives captured pre-cleanup value |
| L-006.8 | Method declared returning an ordinary non-slice view or writable storage binding | Compilation error |
| L-006.8 | Return reference to live allocator-managed object | Same object; no implicit ownership/lifetime change |
| L-006.9 | Two incrementing value arguments from initial counter 10 | First 11, second 12; callee starts after both |
| L-006.9 | First argument view counter, second increments counter from 10 to 11 | Callee observes 11 through view |
| L-006.9 | Typed u16 argument to u32 parameter without conversion | Compilation error |
| L-006.10–13 | Default, named, variadic parameter/call syntax or overload | Compilation error each |
| L-006.14 | Store compatible static reference, reassign and invoke | Invokes selected method; no hidden allocation |
| L-006.14 | Store an instance method as a value, use a mismatched signature or a null (unbound identifier) initializer | Compilation error in each case. L-014.23 and .34 grant no first-class instance method value. |
| L-006.14 | Reference field in type/layout; reference comparison; as address conversion | Compilation error each |
| L-006.14 | Static method reference constant; SIZE/ALIGNMENT query | Accepted; compile-time, target-specific properties |
| L-005.6e | Whole assignment to existing nested readonly composite | Compilation error; fresh initialisation permitted absent volatile copying |

## CV-03 — Definition parameter, native ABI, assembly and entry conformance vectors

**Specification:** §2.3, §2.5, §8.1, §8.10, §10.7, §11.1–11.3, §11.6, §14.3.3, §14.6–14.9.


| Decision | Test / condition | Required outcome |
|---|---|---|
| L-001.1 | `public function[static, inline] inline(): void` with legal body inside an ordinary class | Accepted; contextual name permitted |
| L-001.1 | Reverse parameter ordering; duplicate or unknown parameter | Same semantics for ordering; errors for duplicate/unknown |
| L-001.1 | Traditional `static function` or separate symbol clause | Compilation error |
| L-006.15–16 | Lambda; direct and mutual recursion | Lambda rejected; recursion supported |
| L-006.17b–e | Bodyless external declaration with exact symbol and numeric signature; link matching implementation | Correct target ABI and symbol resolution |
| L-006.17b–e | External with body, native without body, conflicting extern/native, composite native parameter | Compilation error each |
| L-006.17f,g.2 | `addr` of native/extern/asm method, and of stored reference | Executable address for direct methods; storage address for variable |
| L-006.17g.1–2 | Assembly method called with native signature; inspect machine code | No compiler-inserted body instructions; correct call ABI |
| L-006.17g.4 | Executed assembly with unused output at high optimisation | Operation retained |
| L-006.17g.5–8 | Multi-instruction block overwrites output before reading input | Distinct non-overlapping registers; correct value |
| L-006.17g.5–8 | Duplicate operand, unknown clobber, unsupported register type or unsatisfiable allocation | Compilation error each |
| L-006.17g.7 | Memory clobber plus explicit hardware barrier | Compiler respects memory effects; only specified barrier instruction |
| L-006.18 | Eligible direct inline call at low optimisation; noinline call | Mandatory inlining or compilation error; noinline not inlined |
| L-006.18 · AUD-07.101 | Combine inline and noinline, apply inline to a standalone asm method or a recursive method, then try an eligible ordinary method containing inline assembly | Reject the first three. Accept the last. |
| L-006.19 | Defer value then reassign; defer writable binding then rebind | Captured value and original target used |
| L-006.19 / L-005A.15ap | Defer release then reassign object and allocator variables | Original allocation address and provider used |
| L-006.19 | Defer value-returning method; defer never method or assignment | Result discarded; latter forms rejected |
| L-006.19 | Nested scopes, early return and multiple registrations | Inner-to-outer, LIFO, pre-cleanup captured return |
| L-006.20 | Executable with one zero-argument ordinary static entry | Retained `__vyr_entry`; ordinary execution and completion |
| L-006.20 | Missing/duplicate entry; parameters, generic, asm or extern entry | Compilation error for executable |
| L-006.20 | Library without entry | Accepted |
| L-006.20d | Native caller invokes `__vyr_entry` for a void entry | Uniform zero-parameter i32 ABI; returns 0 after normal cleanup |
| L-006.20d | Native caller invokes `__vyr_entry` for an i32 entry returning a nonzero value | Same ABI; exact returned value preserved after normal cleanup |
| L-006.20d | Native caller invokes `__vyr_entry` for a never entry | Same ABI declaration; no normal return |

Native and assembly vectors require target-specific ABI/disassembly validation; do not assume successful parsing proves correct machine code. Entry native return mapping MUST be verified through the target ABI, including normal deferred cleanup before returning to the native caller.

**Programmer-responsibility tests:** Use-after-lifetime, repeated release, wrong allocator and invalid raw-address access are not tests requiring any particular runtime outcome. Test the specified valid operations instead; optional diagnostic tests belong to the compiler's diagnostic suite, not the mandatory language conformance suite.

## CV-04 — Expression and control-flow conformance vectors

**Specification:** §4.2–4.6, §8.1–8.10, §10.7, §13.4, §14.3.3, §14.7.


| Decision | Test / condition | Required outcome |
|---|---|---|
| L-007.1 | Instrumented `A() + B() * C()` with values 1,2,3 | Calls A,B,C in order; result 7 |
| L-007.1 | Left volatile read, mutating call, right volatile read | Capture first read before call; second after call |
| L-007.2 | Typed `1 + 2 * 3`, `(1 + 2) * 3`, `16 / 4 / 2` | 7, 9, 2 respectively |
| L-007.2 | With `const X: i32 = 5;`, independent tests `const A: u8 = -X as u8;` and `const B: u8 = -(X as u8);` | A: compilation error; B: 251 |
| L-007.2 | With `const X: u32 = 100; const Y: u8 = 3;`, `const RESULT: u8 = X as u8 * Y;` | 44 |
| L-007.2 | `flags & MASK != 0` with typed mask | Group bitwise AND before inequality |
| L-007.3 | `var a: u32 = 10 + 20 * 30;` | Accepted; value 610 |
| L-007.3 | `var a = 10 + 20;`; typed u8 expression assigned to u32 | Compilation error each |
| L-007.4 | False AND / true OR with side-effecting right operand | Right operand not executed |
| L-007.4 | Nonboolean logical operand, boolean bitwise operands | Compilation error each |
| L-007.5 | Instrumented destination index and source call | Destination first and once; final store after source |
| L-007.5 | Write-only volatile destination assignment | No implicit target read |
| L-007.6 | Standalone value call; `discard` value call | Error for former; call executes for latter |
| L-007.6 | `discard` volatile read; discarded object construction | Read retained; no implicit release |
| L-007.6 | `discard 10;`, discard void/never, standalone arithmetic | Compilation error each |
| L-007.7 | Several side-effecting conditions, first true | No later conditions or branches executed |
| L-007.7 | Unbraced branch, nonboolean condition, conditional declaration | Compilation error each |
| L-007.8 | Ternary with side effects in both branches | Only selected expression executes; both type-checked |
| L-007.9 | Grouped cases, no matching value/default, matching default | Single selected case; no fallthrough; unmatched partial switch continues |
| L-007.9 | Duplicate case value, multiple defaults, float operand | Compilation error each |
| L-007.10–11 | False while condition; constant-true loop; do-while syntax | Zero iterations; indefinite absent exit; do-while rejected |
| L-007.12 | Initialisation/condition/body/cleanup/update instrumented | Init once; cleanup before each reached update; test before body |
| L-007.12 | Omitted clause, comma-separated operations, update accessing body local | Compilation error each |
| L-007.13–14 | Continue in for; break in for; break inside switch inside while | Cleanup then update; cleanup and skip update; exits while |
| L-007.13–14 | Break outside loop, labelled break, numeric break depth | Compilation error each |
| L-007.15 | Nested defer then continue/break/return | Exited scopes inner-to-outer, LIFO; return captured first |
| L-007.15 | Deferred operation registered before never call | No cleanup merely on invocation |
| L-007.16 | Nonvoid method with true compile-time condition returning value | Accepted independent of optimisation |
| L-007.16 | Never method with constant-true loop and no reachable break | Accepted |
| L-007.16 | Non-voidable value-returning method with only unreachable return or possible fallthrough | Compilation error |
| L-007.16 | Exhaustive enum switch returning compatible value in every case | Accepted without trailing return |
| L-007.16 | Well-typed unreachable code; ill-typed unreachable code | Accepted (optional warning); compilation error respectively |
| L-007.17 | Mixed input/output/inout preparation with instrumented effects | Each evaluated once in textual order before execution |
| L-007.17 | Two outputs target same location, values 10 then 20 | Ordered writes; final value 20 |
| L-007.17 | Output to volatile register; inout to volatile register | No output pre-read; one inout pre-read; ordered writeback |

## CV-05 — Array and slice conformance vectors

**Specification:** §6.1.1–6.1.4, §6.2.3, §7.3–7.9, §11.1, §11.4, §13.4.


| Decision | Vector | Required result |
|---|---|---|
| L-008.2,6 | `Array<u32>`, `Array<u32>[0]`, runtime extent | Compilation error |
| L-008.4 | `Array<u32>[4].SIZE` | 16 on target with four-byte u32 |
| L-008.5 | `var a: Array<u32>[2] = [1];` | Compilation error |
| L-008.5,9 | `var b = a;` where a is native array | Compilation error |
| L-008.7–8 | eight-element array, index 8 or negative constant | Compilation error |
| L-008.8 | runtime u64 index 4294967296 on 32-bit target | Panic, not truncated to zero |
| L-008.9 | overlapping compatible array assignment | Original source values copied |
| L-008.10 | writable element binding then change index | Binding still accesses originally selected element |
| L-008.11 | `Array<f32>[3][4]`, index `[0][4]` | Compilation error |
| L-008.12 | array equality or array cast to different element type | Compilation error |
| L-008.14 | unqualified Slice or inferred slice declaration | Compilation error |
| L-008.15 | `view buffer[8..8]` on eight-element array | Valid empty slice |
| L-008.15 | reversed runtime endpoints | Panic |
| L-008.16 | writable slice created through view | Compilation error |
| L-008.17 | subslice exceeds parent extent but fits original array | Bounds violation |
| L-008.18 | bare slice assignment | Compilation error |
| L-008.18 | rebind parent after copying descriptor | Child unchanged |
| L-008.19 | 16-element f32 slice instance SIZE | 64 bytes |
| L-008.20 | access expired underlying storage | UB |
| L-008.21 | pass `writable buffer` (eligible array) to writable slice parameter; rebind parameter | Caller descriptor unchanged; no element copy |
| L-008.22 | return slice of surviving storage | Valid independent descriptor |
| L-008.23 | slice field in type/layout or slice array element | Compilation error |
| L-008.24 | map length 128 f32 elements | Accessible byte count 512; validate representation |
| L-008.25 | view of constant array | Compilation error |
| L-003.5 / L-005.8 / L-008.25 | `addr` of constant array or its constituent element; view/writable binding to constituent element or nested subarray | Compilation error |
| L-005.6 / L-008.18 | readonly view or readonly writable slice declaration | Compilation error |
| L-008.27, L-006V.2 | `return void;` inside forEach block | Next element, not enclosing method return |
| L-008.27 | rebind source slice during iteration | Original captured extent/address retained |
| L-008.28 | fill nested mutable array with scalar | Every leaf element set, expression evaluated once |
| L-008.28 · AUD-07.102 | Use retired fill syntax, invoke fill on an observational or volatile receiver, then fill an eligible mutable array | Reject retired syntax and both prohibited receivers. Accept the mutable array method. |
| L-008.28 | `.fill()` on volatile array or writable volatile slice | Compilation error |

## CV-06 — String and text conformance vectors

**Specification:** §4.8–4.9, §6.1.3, §6.2.1–6.2.3, §7.6–7.9, §11.1, §13.4, §14.6, §14.9.


| Decision | Test / condition | Required outcome |
|---|---|---|
| L-009.2 | `String[0]`, extentless String, or inferred string declaration | Compilation error |
| L-009.3–4 | `String[32]` on Cortex-M7 | SIZE 132, ALIGNMENT 4, CAPACITY 32 |
| L-009.5 | `var c: char = "A";` / `var s: String[8] = "A";` | Both valid, context determines type |
| L-009.5 | Single-quoted literal `'A'` | Compilation error |
| L-009.5 | `char` context with empty or two-scalar literal; unknown escape; surrogate escape | Compilation error |
| L-009.5 | `"A\0B"` in String[8] context | LENGTH 3 |
| L-009.5 | `var c: char = "\0";` | U+0000 |
| L-009.5 | `var c: char = "\0\0";` | Compilation error |
| L-009.5 | `var s: String[8] = "\0\0";` | LENGTH 2 |
| L-009.6 | Empty string / uninitialized string | Length zero / no initialisation writes |
| L-009.7–8 | Copy length 6 from String[64] to String[8] | Valid independent copy |
| L-009.8 | Runtime source length 9 assigned to String[8] | Panic before destination modification |
| L-009.9 | Index equals LENGTH but below CAPACITY | Compilation error if statically known, otherwise panic |
| L-009.9,12 | Access through character binding or slice invalidated by shrinking | UB |
| L-009.10 | Equal contents of different capacities; larger literal comparison | True; false respectively |
| L-009.10–11 | Native ==, relational comparison or + on strings | Compilation error |
| L-009.11 | Self-append Hello to String[16] | HelloHello |
| L-009.11 | Append exceeding capacity | Panic if runtime; destination unchanged |
| L-009.12,14 | Slice first five characters; copy into String[8] | Independent five-character value |
| L-009.13 | Whole-string binding with different capacity; volatile string | Compilation error |
| L-009.14 | Assign String to Array<char>[N] | Compilation error |
| L-009.15–16 | `view "Ready"` in view Slice<char> context; view of named constant string | Accepted static immutable storage; compilation error respectively |
| L-009.17 | Append during iteration of five occupied characters | Five iterations only |
| L-009.18 | String field in type; string field in layout | Accepted; compilation error respectively |
| L-009.18 | Array or composite assignment differing only in nested string capacities | Compilation error |
| L-009.19 | Append numeric u32 without explicit formatting | Compilation error |
| L-009.20 | Convert integer U+D800 to char | Compilation error if known; otherwise panic |

## CV-07 — Panic and fatal failure conformance vectors

**Specification:** §4.3, §4.5–4.9, §6.1.3, §6.2.1–6.2.3, §7.8, §8.9, §10.7, §11.1–11.2, §11.6, §12.1.3, §14.6–14.7, §14.9.


| Decision | Test / condition | Required outcome |
|---|---|---|
| L-010.1–2 | Runtime bounds failure with pending nested deferred calls/release and applicable aspect exit hooks | Handler entered; no pending automatic cleanup or continuation |
| L-010.1 | First executing deferred operation panics, others remain registered | No remaining deferred operations execute automatically |
| L-010.2 | Designated handler with reachable return or normal fallthrough | Compilation error |
| L-010.3,5 | Final executable missing handler or containing two designated handlers | Rejected in each case |
| L-010.3,5 | One valid handler with arbitrary method name in a different class from entry | Accepted |
| L-010.5 | Independently compiled library without designated handler | Accepted |
| L-010.4 | Same runtime failure under different eligible build configurations | Same panic semantics and reason; fixed handler contract, absent message fields for implicit checks; explicit messages cannot be dropped |
| L-010.6 | Handler explicitly triggers second panic; fixture stops on second invocation | Same designated handler invoked again; no mandatory recursion protection |
| L-010.7 | `Panic.raise("Failure");` | Designated handler entered; reason Explicit; message address and exact UTF-8 byte length exposed; no normal continuation or runtime string/slice construction |
| L-010.7 | `Panic.raise(view "Failure");` or runtime text variable as message | Compilation error each |
| L-010.7, L-007.16 | Value-returning method with reachable compatible return on one branch and Panic.raise on remaining path | Accepted |
| L-010.7, L-007.16 | Value-returning method whose only path invokes Panic.raise | Compilation error: no reachable value return |
| L-010.8 | Separately compiled library runtime check linked with executable handler | Resolves via uniform native panic boundary; handler receives corresponding reason/location and zero message fields |
| L-010.8 | Native call with valid reason and zero location | Handler receives reason and unavailable location, both message fields zero; no normal return |
| L-010.8 | User definition of `__vyr_panic` or mismatched external signature for that symbol | Rejected |
| L-010.9 | Ordinary direct handler call or capture as method reference | Compilation error each |
| L-010.10 | Handler with entry, extern, native, asm, inline, generic method/class or direct aspect | Compilation error in each case |
| L-010.10 | Valid private static handler with noinline in non-generic class | Accepted |
| L-010.1 | Panic inside instrumented critical-section aspect | No implicit exit hook, lock release or interrupt restoration; platform policy not constrained |
| L-009.15 | `Logger.log(view "Ready")` and `Logger.log("Ready")` for view Slice<char> parameter | Accepted; compilation error respectively |
| L-002.31a | Negate typed u8 value 5; negate typed i8 minimum | 251; -128 respectively, at runtime and compile time |
| L-002.31b | `const N: i8 = -128;` and `const M: i8 = -128 as i8;` | Both -128 |
| L-002.31b | `const N: i8 = -129;`, `const N: u8 = -1;`, `-129 as i8`, `-(128 as i8)` | Compilation error each |
| L-002.31c | Unary plus on typed u8 and f32 operands | Same type and value |
| L-002.31d | Negate typed positive zero, negative zero and positive infinity for f32/f64 | Negative zero, positive zero and negative infinity respectively |


## CV-08 — Class and reference conformance vectors (L-011 Phase 1)

**Specification:** §9.1–9.2, §9.8–9.9, §10.8, §11.4.


Examples assume eligible ordinary classes, accessible members and valid living objects. Use final class/constructor/member grammar (Chapter 9 and Appendix A), callable voidability (§11.4), and argument compatibility (§11.1, §11.3). UB vectors classify invalid executions; they do not require a diagnostic, panic or reproducible runtime outcome.

| Decision | Test / condition | Required outcome |
|---|---|---|
| L-011.1b, L-011.3a | Initialise `b: Timer` from `a: Timer`; mutate object via b | a observes mutation; no object copy or additional construction |
| L-011.1c | Initialise same ordinary class type from local and allocator-backed construction | Both compatible with same reference type |
| L-011.1d, L-011.3b | Replace sole reference to allocator-backed object | No automatic resource cleanup or allocator release |
| L-011.1e, L-011.2d | Direct assignment of class reference to address, integer, data composite or method reference, and reverse | Compilation error each |
| L-011.2a,d | Assign between independently declared unrelated classes with identical fields/methods | Compilation error |
| L-011.2b / L-011.22f | `type Alias = Timer;` | Compilation error; former alias support superseded |
| L-011.2c | Two distinct declarations with same name in separate modules; same declaration accessed through two import paths | Distinct identities in first case; same identity in second (L-016.34R) |
| L-011.2e | Static class used as local type with uninitialized, field type, array element, parameter or return | Compilation error each |
| L-011.3b | Copy a to b, then assign b a fresh object | a still designates original object; no release |
| L-011.3c | Self-assign a valid mutable reference | Accepted, same object designated |
| L-011.3d | Assign into uninitialised reference slot | No read of previous contents; valid source establishes reference |
| L-011.3d | Side-effecting destination index and source call; source fails to complete normally | Destination evaluated once first; no final write |
| L-011.3e | Copy same reference into eligible local, instance field, static field and array element | Same aliasing semantics; no ownership/lifetime change |
| L-011.3f | Copy array of valid references, mutate object through copy, then replace one copied slot | Mutation visible via original reference; replacement affects copy slot only; no deep copy |

| Decision | Test / condition | Required outcome |
|---|---|---|
| L-011.4a,c / L-006V-S | unbound `null`, `Task?`, assignment of void to ordinary reference | Compilation error each; explicit voidable class slot valid |
| L-011.4b,c | Flag plus uninitialised slot exposed by voidable method; flag false then true after valid assignment | Void completion without reading slot; later value completion returns assigned reference |
| L-011.4d,e | Ordinary reference storage with no presence field | No additional presence metadata; reserved representation required by L-006V-S; zero on initial targets under .134 |
| L-011.5a,b | Independently construct two identical-state objects; copy first reference; mutate first object | Objects distinct; alias retains identity after mutation; no mandatory identity metadata |
| L-011.5c | Reuse released storage for fresh object; evaluate old reference | Fresh identity; old reference remains stale; evaluation UB |
| L-011.5d | Eligible base/interface conversion under §9.6 and §9.8 | Complete-object identity preserved |
| L-011.5e | Attempt dedicated built-in object identity property | No such intrinsic required in V1 |
| L-011.83 | Direct class-reference equality or inequality (any class types or absence contracts) | Compilation error |
| L-011.6c | Apply each relational operator to valid same-class references | Compilation error each |
| L-011.83i | Extract address of stale or uninitialised reference | UB |
| L-011.7a,e | Declare uninitialised mutable slot; assign valid reference; release object; assign fresh reference | Valid assignments without reading previous slot contents or implicit cleanup |
| L-011.7b,c | Copy/pass/return/addr/access/invoke/release using uninitialised reference | UB each; no mandatory diagnostics or runtime checks |
| L-011.7d | Attempt compiler-provided initialisation test | No native test provided |
| L-011.7f | Initialise two elements in otherwise uninitialised reference array; read initialised element | Valid reference; other elements need not be initialised |
| L-011.7f | Read uninitialised in-bounds element or copy whole partially initialised reference array | UB; bounds checks do not validate references |
| L-011.8a | Inner alias slot expires while pool-backed object remains allocated | Other valid alias remains usable; no implicit release |
| L-011.8b,c | Return local object reference; evaluate after storage expiry | UB; no implicit storage promotion or automatic resource cleanup |
| L-011.8c / L-005A | Local object with deferred ordinary cleanup method | Method executes before local storage expires; no release operation |
| L-011.8d,e | Release through alias; evaluate any former alias; overwrite mutable stale slot with fresh reference | Evaluation UB; overwrite permitted; no automatic alias clearing |
| L-011.8f | Invalidate underlying allocator storage; subsequently access allocated object | UB; allocator lifetime not extended by reference |
| L-011.8g | Capture receiver in defer; release it before execution | Deferred invocation UB; no lifetime extension |
| L-011.8g / L-005A | Register deferred release then deferred method on allocator-backed object | Method executes before release on normal exit |
| L-011.9a,e | Cast unrelated class references or cast between reference and raw address, either direction | Compilation error each |
| L-011.9b,c | Perform eligible explicit reference conversion, under §9.6 and §9.8 | `as` preserves identity, class, state and lifetime; no new object or ownership transfer |
| L-011.9d · AUD-07.004 | Check class and interface conversions | Reject a base-to-derived cast, an interface-to-class cast, a distinct-interface cross-cast and a runtime type test in V1. Accept an otherwise eligible upcast or statically established class-to-interface conversion. |
| L-011.9f | Eligible conversion evaluates uninitialised/stale reference | UB |
| L-011.10a,b | Chain ordinary reference-returning methods and member accesses | Valid if receivers and accesses eligible; no intermediate named slot required |
| L-011.10c | Argument evaluation reassigns original receiver slot; method records designated object | Captured original receiver receives call; receiver evaluated once first |
| L-011.10c | Argument evaluation releases captured receiver before invocation | UB |
| L-011.10d | Compatible class-reference conditional with instrumented branches | Only selected branch evaluated; reference to selected object |
| L-011.10e | Use a local construction result directly as method receiver | Eligible expression; enclosing lexical scope duration (§10.1–10.2) |
| L-011.10e, L-011.12b | Direct local construction as ordinary object argument | Valid expression eligibility; enclosing lexical scope duration (§10.1–10.2) |
| L-011.10f | Chain invocation after handled voidable object result; chain unhandled result | First valid subject to handler and receiver rules; second compilation error |
| L-011.10g,h | Copy and discard reference or discard allocator-backed construction result with instrumented lifecycle | No implicit lifecycle, ownership or release operations; explicit construction effects retained |



## CV-09 — Object access and parameter conformance vectors (L-011 Phase 2)

**Specification:** §7.6–7.7, §7.9, §9.1–9.3, §9.5–9.8, §10.7, §11.1, §11.3–11.4.


Examples assume eligible declarations, living objects and accessible members unless testing invalidity. Use §9.9 representation requirements and §10.7 release rules. UB cases prescribe no diagnostic or particular outcome.

| Decision | Test / condition | Required outcome |
|---|---|---|
| L-011.11a | Pass ordinary Task parameter and mutate an accessible mutable field | Valid; caller observes mutation |
| L-011.11b | Pass Task and replace a separate local copy | Caller slot unchanged |
| L-011.11c | Assign to ordinary object parameter | Compilation error |
| L-011.11d | Release eligible object through parameter with correct allocator | Valid; aliases become stale |
| L-011.11e | Use an eligible interface parameter with immutable binding | Same semantic rules; interface compatibility and dispatch follow L-011.112–116 |
| L-011.11f | Declare writable/view Task parameter or pass writable task to ordinary Task parameter | Compilation error |
| L-011.12a | Pass field, indexed element or ordinary method result | Valid if compatible and living |
| L-011.12b / L-005A | Pass `new Task()` or allocator-backed construction resolved with a `failed` handler | Both eligible. Local construction has enclosing lexical scope duration; allocator-backed storage retains its actual allocation lifetime. Argument passing extends neither. |
| L-011.12c | Pass the same Task twice | Valid; both designate same object |
| L-011.12d | First argument captures A, second redirects source to B | First parameter still designates A; release of A before call makes passing it UB |
| L-011.12e | Store a live parameter reference in an eligible instance field | Valid; programmer ensures lifetime |
| L-011.12f / S.3P | Pass unresolved voidable Task invocation | Ordinary parameter rejects; compatible voidable parameter accepts |
| L-011.13a | Reassign readonly Task slot; mutate accessible mutable field through slot | Compilation error for reassignment; mutation valid |
| L-011.13b | Copy readonly Task slot to mutable local and reassign local | Valid; original slot unchanged |
| L-011.13c | Replace readonly array element; invoke mutable method on referenced object | Compilation error for replacement; invocation valid |
| L-011.13d | Release eligible object through readonly slot | Valid; subsequent reference evaluation UB |
| L-011.13e | Declare parameter readonly Task | Compilation error |
| L-011.13f | Initialise readonly local reference then attempt reassignment | Initialisation valid; reassignment compilation error |
| L-011.14a | Declare view Task as observational object reference | Compilation error |
| L-011.14b | Declare function[readonly] as observational method | Unsupported in V1 |
| L-011.14c | Read view Slice<Task> element and mutate object; replace element | Mutation valid; replacement compilation error |
| L-011.14d | Write readonly member through alias or parameter | Compilation error |
| L-011.14e | V1 ordinary receiver access without observational tracking | No mandatory observational metadata |
| L-011.15a | Read this in ordinary instance method | Designates invocation receiver |
| L-011.15b | Assign this = anotherTimer | Compilation error |
| L-011.15c | Access own field or method without receiver qualification | Compilation error |
| L-011.15d | Return this from compatible ordinary method | Same object identity |
| L-011.15e | Use this in static method | Compilation error |
| L-011.15f | Release eligible this and return; alternatively access this afterwards | Return permitted; later receiver evaluation UB |
| L-011.15g | Invoke timer.configure(timer) | Valid; receiver and parameter alias |
| L-011.15h | Read `other.frequency` inside the declaring Timer implementation, with a valid Timer receiver other than direct `this`. Test public, private and protected instance fields separately. | Public access is eligible; reject private and protected cross-instance access. Eligible direct `this` access remains valid. |
| L-011.16a | Return a live reference | Same object identity |
| L-011.16b | Return readonly field then reassign caller local | Valid; original field unchanged |
| L-011.16c | Return ordinary Task parameter | Valid; same object |
| L-011.16d | Declare return writable Task, view Task or readonly Task | Compilation error each |
| L-011.16e | Return field A then defer reassigning field to B | Captured A returned; if released, subsequent evaluation UB |
| L-011.16f / S.4f | Return compatible unresolved voidable reference call | Accepted in voidable return; ordinary return requires resolution |
| L-011.16g | Inline reference getter and invoke returned receiver | Same observable behaviour as unoptimised invocation |
| L-011.17a | Declare writable Task to replace caller slot | Compilation error |
| L-011.17b | Declare view Task to observe caller slot | Compilation error |
| L-011.17c | Swap two elements through writable Slice<Task> | Valid; no object release |
| L-011.17d | Return writable Task slot | Compilation error |
| L-011.17e | Use direct reference-slot binding in V1 | Unsupported |
| L-011.18a | Compare addr of two aliases of one concrete object | Same object address |
| L-011.18b | Extract addr (getTimer()) | Getter evaluated once; object address returned |
| L-011.18c | Attempt dedicated reference-slot address operation | Unsupported |
| L-011.18d | Extract addr of readonly Task slot or object parameter | Object address; slot protection unchanged |
| L-011.18e | Extract addr of stale or uninitialised object reference | UB |
| L-011.18f | Save addr then release object | Address value remains; no valid-object guarantee |
| L-011.85 | Extract address through base reference; interface reference | Complete-object address in both cases (L-011.85/.113) |
| L-011.18h | Convert raw object address as Task | Compilation error |
| L-011.19a | Apply ordinary object parameter rule rather than old writable requirement | Ordinary parameter valid; legacy form rejected |
| L-011.19b | Use writable or view Task element binding in forEach | Compilation error; ordinary iteration and eligible indexed replacement valid |
| L-011.19c | Use addr then attempt inaccessible typed private member access | Compilation error for typed private access; layout not guaranteed |
| L-011.19d | Reassign this or readonly slot versus evaluate stale reference | Compilation error for assignments; UB for stale evaluation |
| L-011.19e | Implement V1 without observational object references, readonly methods, transitive readonly, writable/observational reference-slot bindings, slot-address extraction or mandatory lifetime/escape diagnostics | Conforming within accepted scope |
| L-011.19f | Pass aliases and observe mutation through both | Valid; optimiser preserves aliasing |


## CV-10 — Phase 3 declaration and encapsulation conformance vectors

**Specification:** §2.3, §2.5, §3.1–3.3, §9.2–9.3, §9.7–9.8, §11.1–11.3, §11.6, §14.6–14.9.


| Decision | Test | Expected result |
|---|---|---|
| L-011.20a | Declare class Timer {} | Valid |
| L-011.20b | Declare class inside method | Compilation error |
| L-011.20c | Place assignment statement directly in class body | Compilation error |
| L-011.20d | Construct two independently live empty ordinary instances | Valid; distinct identities (§9.2, §9.9) |
| L-011.20e | class Timer {}; | Compilation error |
| L-011.20f | Reopen class to add member | Compilation error |
| L-011.20g | Declare ordinary class without constructing it | No implicit object or runtime class-definition execution |
| L-011.21a | Declare ordinary, static, abstract and final classes | Valid declarations |
| L-011.21b | Derive from ordinary eligible class | Valid under L-011.69–70 |
| L-011.21c | Construct static class or use as base | Compilation error (L-011.70) |
| L-011.21d | Declare public function f(): void {} in static class; repeat with function[static] | First valid; second compilation error |
| L-011.21e | Declare abstract reference uninitialized; directly construct abstract class | First valid; second compilation error |
| L-011.21f | Declare empty abstract class | Valid |
| L-011.21g | Use final class as base | Compilation error (L-011.70–75) |
| L-011.21h | Declare class[abstract, final] or class[static, final] | Compilation error |
| L-011.22a | Declare class timer {} | Valid |
| L-011.22b | Declare class and type with same name in same module | Compilation error |
| L-011.22c | Declare class Timer and export class[static] Timer in same module | Compilation error |
| L-011.22d | Two modules declare Timer | Accept with independent identities |
| L-011.22e | Import two Timer declarations under conflicting names | Reject duplicate local name |
| L-011.22f | Declare type Alias = Timer; or type Frequency = u32; | Compilation error |
| L-011.22g | Compile same-named methods in distinct classes | Distinct native identities where required; no mandated mangling |
| L-011.23a | Access non-exported class from another module | Reject |
| L-011.23b | Declare public class Timer | Reject |
| L-011.23c | Declare exported and internal static classes | Valid subject to L-016 visibility rules |
| L-011.23d | Exported method returns internal class | Reject if externally accessible |
| L-011.23e | Access private field through exported class | Compilation error |
| L-011.23f | Re-export imported class | Reject |
| L-011.24a | Declare public, private and protected fields in ordinary class | Valid |
| L-011.24b | Declare unqualified instance field or method | Compilation error |
| L-011.24c | Assign accessible mutable public field | Valid |
| L-011.24d | Declare protected method in static class | Compilation error |
| L-011.24e, .46 | Reassign an initialised public readonly instance field outside the declaring constructor. Repeat through direct `this` in that constructor. | Reject the first. Accept the eligible direct assignment in the declaring constructor. |
| L-011.24f | Access inaccessible member | Compilation error |
| L-011.24g | Declare public private var x: u32 = 0; | Compilation error |
| L-011.25a / L-011.47g | Access other.frequency in Timer method where frequency is private to Timer | Compilation error |
| L-011.25b | Access private Timer field from TimerManager in same module | Compilation error |
| L-011.25c | Access private base field from derived method | Compilation error (L-011.70–75) |
| L-011.25d | Declare friend Scheduler; | Compilation error |
| L-011.25e / L-011.47g | Static Timer method accesses private field through Timer parameter | Compilation error |
| L-011.25f | Return private reference field then try to replace original private field externally | Return valid; private access compilation error |
| L-011.26a | Declare field and method with same name | Compilation error |
| L-011.26b | Declare static and instance fields with same name | Compilation error |
| L-011.26c | Declare two configure methods with different arity | Compilation error |
| L-011.26d | Declare field after method | Valid |
| L-011.26e | Call later declared method | Valid |
| L-011.26f | Assign this.frequency = frequency with same-named parameter | Valid |
| L-011.26g | Declare ordinary class member LENGTH absent applicable reservation | Valid |
| L-011.27a | Declare type inside class | Compilation error |
| L-011.27b | Field refers to class declared later in same scope | Valid |
| L-011.27c | Scheduler field Task and Task field Scheduler | Valid with eligible initialisers |
| L-011.27d | class Task; | Compilation error |
| L-011.27e | Declare Node with uninitialized Node reference field | Valid |
| L-011.27f | Field initialiser refers to later field | Instance field read in declaration initialiser rejected; eligible constants follow declaration order (L-011.45) |
| L-011.27g | Mutual reference cycle versus impossible recursive value containment | First permitted; second compilation error |
| L-011.28a | Use same-named parameter and qualified field, no type aliases | Valid parameter pattern; aliases rejected |
| L-011.28b | function[static, entry] inside class[static] | Compilation error; function[entry] is the corresponding designation |
| L-011.28c | Import a private name via an alias | Reject. Renaming cannot grant visibility. |
| L-011.28d | Attempt private access from another class | Compilation error |
| L-011.28e | Resolve forward class reference without prescribed compiler passes | Valid |
| L-011.28f | Implement V1 without type aliases, friend classes, partial/merged/open classes, explicit forward declarations, runtime class objects, runtime access enforcement, ordinary overloading, nested or local named types | Conforming within scope |
| L-011.28g | Run declaration/accessibility conformance cases | Valid V1 cases compile; invalid cases are rejected |

## CV-11 — Voidability conformance vectors (L-006V)

**Specification:** §8.1, §8.9, §10.7, §11.1–11.4, §11.5.2, §11.6.


Fixtures assume accessible methods, compatible types, valid storage and appropriately qualified arguments. Test runtime effects in both unoptimised and optimised builds. ABI-specific tests belong to the target suite; no particular register allocation is a language conformance requirement.

| Decision | Test / condition | Required outcome |
|---|---|---|
| L-006V.1 | Value-returning instance/static method declared voidable | Accepted |
| L-006V.1 | Voidable void/never, constructor, entry, panic, extern, native or raw asm declaration | Compilation error each |
| L-006V.1 | Ordinary voidable method containing eligible inline assembly | Accepted |
| L-006V.2 | `return void;` in void method; normal void fallthrough | Both accepted |
| L-006V.2 | Bare `return;` in ordinary/voidable/void method or forEach block | Compilation error each |
| L-006V.2 | Voidable u32 method always returning void, always returning u32, or infinite loop with no normal exit | Accepted each |
| L-006V.2 | Voidable method with possible normal fallthrough; ordinary u32 method returning void | Compilation error each |
| L-006V.3 | Voidable call returns value with instrumented handler | Returned value used, handler skipped |
| L-006V.3 | Voidable call returns void with handler yielding compatible value | Handler executes once; replacement used |
| L-006V.3 | Ordinary void call with handler | Handler executes once after normal completion |
| L-006V.3 | Handler on non-voidable value or never call; unhandled consumed voidable call | Compilation error each |
| L-006V.3 / S.4f | Direct return of compatible voidable reference call from voidable method | Accepted, outcome forwarded |
| L-006V.4 | `read() void { yield 4; } * 2` for voidable u32 read returning void | Result 8 |
| L-006V.4 | Handler on compound expression rather than invocation | Compilation error |
| L-006V.4 | First argument handler returns from enclosing method | Later arguments and enclosing invocation not executed |
| L-006V.4 | Assignment destination captured before source handler exits method | Destination evaluated once; no final write |
| L-006V.5 | u8 invocation handler yields 1000; u8 handled result assigned to u32 without cast | Compilation error each |
| L-006V.5 | Multiple compatible yields selected by branches | Only reached yield supplies value; rest of handler not executed |
| L-006V.6 | Value handler can fall through; yield outside any eligible handler or state-producing aspect entry; yield void | Compilation error each |
| L-006V.6 | Handler return void in ordinary u32 enclosing method | Compilation error |
| L-006V.6 | Nested value handlers | Each yield targets nearest handler |
| L-006V.6 | Yield inside nested ordinary void handler with outer value handler | Compilation error; no skipping inner handler |
| L-006V.6 | Handler continue/break in eligible enclosing loop | Existing loop target and cleanup rules apply |
| L-006V.7 | Yield local value then defer mutates it; nested cleanup instrumented | Captured pre-cleanup value; inner-to-outer LIFO |
| L-006V.8 | Direct discard of value or void completion | Preserve invocation effects. No absence handler required. Independently handle or propagate any declared failure. |
| L-006V.8 | Direct discard with void handler that falls through | Handler runs on void only; no replacement required |
| L-006V.8 | Defer an eligible non-failable voidable call; directly attach a handler to the deferred invocation | First accepted, both successful completion outcomes ignored at execution; second rejected |
| L-006V.9 | Assign voidable static method to ordinary callable reference or reverse | Compilation error both directions |
| L-006V.9 | Compatible voidable indirect invocation with handler | Same outcome handling as direct call |
| L-006V.9 | Override/interface implementation mismatches voidability | Compilation error under §9.7–9.8 and §11.4 |
| L-006V.10 / S.1 | `T?`, unbound `null`, `var x: u32 = void;`, assignment of void to ordinary slot | Compilation error; explicit voidable class reference accepted |
| L-006V.10 | Ordinary u32 and array storage used with voidable operations | Ordinary sizes and strides unchanged |
| L-006V.11 | Panic during invocation before void handler, or during handler cleanup | No void handling of panic; no pending automatic cleanup |
| L-006V.12 | Return zero, maximum integer and void from same voidable method on separate paths | Zero and maximum preserved as values; only void runs handler |
| L-006V.12 | Always-value/always-void optimised method with observable effects | Identical observable outcomes across optimisation levels; source validity unchanged |

## CV-12 — Phase 4 and persistent voidability conformance vectors (revision 0.25)

**Specification:** §7.3–7.6, §7.8, §8.1, §9.3, §9.9, §10.1–10.2, §10.7, §11.1–11.4.


These are specification-derived test requirements, not executed tests. Use §9.9 representation requirements and §10.7 release rules. UB cases prescribe no diagnostic or particular outcome.

| Decision | Vector | Expected |
|---|---|---|
| L-011.29 | Two objects, mutate field on one; alias first | Independent storage; alias observes mutation |
| L-011.30 | Class-qualified static access; instance-qualified static access | Accepted; rejected respectively |
| L-011.31 / AUD-02.04–05 | Forward constant dependency; circular dependency; addr constant | Rejected each |
| L-011.32 | Readonly reassignment; individually volatile reference slot; copy object ref with volatile member | Rejected; eligible under .135; valid |
| L-011.33 | Class binding field rebind then write; direct binding in type | Targets new storage; rejected |
| L-011.34 | Ordinary eligible instance method call; static call through object; instance call through class | Actual-class dispatch for eligible contracts, static selection otherwise; rejected; rejected |
| L-011.35 | Paired function[get]/function[set], independent access, no implicit backing | Valid; inaccessible setter rejected |
| L-011.35 | Duplicate getter; mismatched paired value types; mixed staticness | Rejected each |
| L-011.36 | Instrumented receiver and RHS assignment | Receiver once before RHS; setter once; getter not called |
| L-011.36c/d | Property +=, ++ or -- | Rejected |
| L-011.36 | Nested value property assignment; writable slice element assignment; returned object mutation | Rejected; valid; valid subject to access |
| L-011.37 | Voidable getter with handler and discard | Handle absent once; discard preserves effects |
| S.1–2 | Class voidable slot = void; primitive voidable slot; ordinary slot = void | Valid; rejected; rejected |
| S.2 | Overwrite uninitialised slot with void | Valid; absent |
| S.3 | Resolve present/absent with fallback; direct unresolved receiver | Capture once; fallback only absent; receiver rejected |
| S.3P | Pass ordinary reference, void, voidable getter to voidable object-reference parameter | Valid; immutable copied state |
| S.4 | Copy absent slot; forward voidable reference return; ordinary destination | Preserves absence; forwards outcome; ordinary destination rejects unresolved |
| S.5 / L-011.83 | Compare two voidable reference sources, mixed ordinary/voidable sources, or ordinary reference with void | Compilation error each; eligible source compared with literal void is permitted |
| S.5 | Presence test on primitive voidable result; compare two unresolved primitive results | Valid; rejected |
| S.5 | Use slot as boolean or directly consume after presence test | Rejected; no refinement |
| S.6 | Array<voidable Task>[32], fill(void), copy, slice and forEach | All 32 states preserved, no skipping |
| S.6 | Array<Task>[32] assigned from Array<voidable Task>[32] | Rejected |
| S.6 · AUD-07.099 | Reassign a readonly voidable reference, declare an individually volatile voidable reference slot, bind direct writable access to the slot | Reject, accept, reject respectively. No implicit atomicity or volatile collection support. |
| S.7 | Release resolved target, compare stale alias with void; overwrite alias with void | Comparison UB; overwrite valid |
| S.7 | Clear present slot while another valid alias exists | Object remains alive |
| S.8 | Compare storage size/alignment of ordinary and voidable reference slots | Equal on same target/class |
| S.8 | Callable mismatch by parameter voidability; native voidable parameter | Rejected |
| S.8 | Inspect ordinary/voidable object-reference parameter ABI | No additional presence argument |
| S.9 | Use general optional primitive storage | Rejected |


## CV-13 — Phase 4 completion conformance vectors (revision 0.25)

**Specification:** §7.3–7.6, §7.8, §9.3–9.4, §10.1–10.2, §11.4, §13.1–13.3.


These vectors are specification-derived, not executed tests.

| Decision | Vector | Expected |
|---|---|---|
| L-011.38a–c | Assign ordinary reference, void, voidable slot, function result and getter result to voidable object-reference setter | All accepted; captured state forwarded |
| L-011.38b/e | Voidable primitive setter parameter; setter function[set, voidable] | Rejected each |
| L-011.38d | All four getter/setter class-reference absence combinations; mismatched underlying types | Four valid; mismatch rejected |
| L-011.38f | Instrument receiver, RHS, getter and setter; setter receives absence | Receiver once before RHS; RHS once; setter once; getter not called |
| L-011.38g | Assign void or unresolved absent result to ordinary setter; repeat with resolved reference | First two rejected; resolved reference accepted |
| L-011.39a/f | Runtime static initializer or mutable field used as constant operand; forward constant dependency | Rejected each (AUD-02.04); earlier eligible constant dependency accepted |
| L-011.39b/j | Automatic static constructor or static release registration | Unsupported; no implicit execution |
| L-011.39c/h | Read compile-time value and void-initialised slot at entry | Initial value established; presence test reports absent without application initialisation |
| L-011.39d | Explicit runtime assignment to mutable static field; call initializer twice | Both assignments permitted; no implicit guard |
| L-011.39e | Compile-time readonly static initializer; readonly static uninitialized; runtime assignment to readonly static | First valid; latter two rejected |
| L-011.39g | Explicitly uninitialized static buffer; read before valid assignment | Startup MUST NOT initialise or clear it. Default section is documented and excluded from startup initialisation; explicit section retains the same guarantee. Read before valid initialisation is UB. |
| L-011.39i | Assign explicitly constructed object to static reference slot | No implicit lifetime extension or promotion |
| L-011.40 | Address constant; direct accessor invocation; implicit composite write-back; compound property assignment; property ++/-- | Rejected each |
| L-011.40 | Getter-only object/slice access; mutate eligible referenced object or writable element | Accepted subject to qualifications and lifetime |
| L-011.40 | Ordinary instance field independence; shared static storage; static access via instance | Independent; shared; instance access rejected |


## CV-14 — AUD-01 grammar conformance vectors (revision 0.26)

**Specification:** §2.1–2.5, §3.1, §6.1.3, §6.2.1–6.2.3, §9.3, §11.1–11.4, §11.6, §14.6–14.7, §14.9.


These are specification-derived, not executed tests. Declarations assume eligible surrounding contexts and bodies.

| Audit ID | Vector | Required outcome |
|---|---|---|
| AUD-01.01, .19 | Handler on eligible call, getter, slot, parameter or indexed voidable element; repeat with grouped individual source | Accepted; same evaluation and handler semantics |
| AUD-01.02 | Eligible `= void`, `setTask(void)`, `fill(void)`, `task == void`; `discard void`, `yield void`, conditional branch `void` | First forms accepted in eligible contexts; last forms rejected |
| AUD-01.03 | `var[voidable] task: Task = new Task();` vs `var[voidable] task = new Task();` | First accepted subject to construction rules; second rejected |
| AUD-01.04, .21 | `function(voidable Task): void`, `function[voidable](voidable Task): Task`; callable type with `[static]` or `[get]` | First two eligible types; latter rejected |
| AUD-01.05 | `public readonly volatile var status: u32 = 0;` vs `public volatile readonly var status: u32 = 0;`; accessibility after qualifiers or duplicate qualifier | First two equivalent; latter forms rejected |
| AUD-01.06 | Static class `public function[panic] handle(info: PanicInfo): never` vs redundant `[static, panic]` | First eligible; redundant flag rejected |
| AUD-01.07–08 | `function[]`, `function[inline,]`, `function[inline: true]`, `function[extern]` | Empty list equivalent to omission; latter three rejected |
| AUD-01.09, .18 | ASCII identifier `_task2`, contextual identifier `inline`, Unicode identifier, user-defined type `Array` | First two eligible; latter two rejected |
| AUD-01.10 | Adjacent type-argument closing delimiters where grammar permits; `mask >> 4`; `buffer[1..4]` in explicit slice context | Type delimiters, shift, range distinguished |
| AUD-01.11 | Native symbol literal and panic diagnostic literal | No native string value or slice required |
| AUD-01.12, .20 | Semicolon after class/type/layout/enum or method body; standalone `;`; omitted field terminator | Rejected each |
| AUD-01.13 | Module-level enum; enum nested in class or method | First accepted; nested forms rejected |
| AUD-01.14 | Static property getter/setter with `native: "name"` | Rejected |
| AUD-01.15 | `view "Ready"` in `view Slice<char>` context; writable literal binding | First accepted; second rejected |

## CV-15 — AUD-02 type and storage conformance vectors (revision 0.27)

**Specification:** §4.1–4.9, §5.1–5.6, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §11.1, §11.3, §13.3–13.4.


Informative vectors; assume valid surrounding declarations under the final V1 grammar.

| Decision | Vector | Expected result |
|---|---|---|
| AUD-02.01 | Cross-capacity string assignment vs whole-string binding | Assignment eligible; binding rejected |
| AUD-02.02 / .27 | Bind writable B to independently declared, identically shaped A | Rejected; same-type writable A binding eligible |
| AUD-02.03 | addr class constant | Rejected |
| AUD-02.04 | Class constant references later constant; method references later constant | First rejected; second accepted |
| AUD-02.05 | addr scalar constant; view readonly variable | First rejected; second eligible |
| AUD-02.06 | readonly local initialized with uninitialized | Rejected |
| AUD-02.07a–b, AUD-07.062 | Replace an aggregate containing a readonly field with an identical value outside constructor authority. Declare an aggregate containing readonly fields as `uninitialized` in local, static and ordinary instance storage. | Reject the replacement and the local and static declarations. Accept the eligible instance field declaration. Semantic reads of uninitialised contents remain UB. |
| AUD-02.08 | Fresh volatile aggregate literal; copy existing volatile aggregate | First accepted; second rejected |
| AUD-02.09 | volatile enum field; individually volatile class slot | Both eligible under .135 |
| AUD-02.10 | Rebind uninitialized mutable static access field | Accepted; no prior read |
| AUD-02.11a–b | var copy = scalarBinding; var alias = writable array | Value and whole-array binding respectively |
| AUD-02.12 | Writable mixed aggregate; writable readonly field | First accepted; second rejected |
| AUD-02.13 / .27 | Slice of identical element type; slice of distinct identically shaped type; slice changing Task to voidable Task | First eligible; latter two rejected |
| AUD-02.14 | Rebind slice parameter; rebind ordinary access parameter | First accepted; second rejected |
| AUD-02.15 | region = writable Audio.getBuffer(); bare returned descriptor assignment | First eligible; second rejected |
| AUD-02.16a–b | 128 f32 slice on Cortex-M7: instance SIZE; qualified type SIZE | 512; 8 |
| AUD-02.17a–b | Map valid String[32]; map Array<Task>[8] | First eligible; second not V1 |
| AUD-02.18a–d | Empty misaligned mapping; 32-bit slice at final byte length 1; negative length | First valid; latter fail |
| AUD-02.19a–d | Enum.canCast(typed nonmember); explicit nonmember conversion | False; compilation error if known else panic |
| AUD-02.20a–d | char.canCast(0xD800 as u32); ASCII char as u8 | False; scalar value |
| AUD-02.21 | BASE + 16; BASE + (-16 as isize) | Both eligible |
| AUD-02.22 | Read absent element via view slice into ordinary Task without handler | Rejected |
| AUD-02.23a–b | writable callableSlot; addr mutable callableSlot | First rejected; second eligible |
| AUD-02.24 | 32-bit layout padding usize.MAX plus u32 field | Rejected; no wrapped size |
| AUD-02.25 | Copy overlapping Pair layout one word forward from [10,20,30] | [10,10,20] |
| AUD-02.26 | const composite with volatile field | Rejected |

## CV-16 — AUD-02.27 nominal identity conformance vectors (revision 0.28)

**Specification:** §4.1, §5.1–5.6, §6.1.1–6.1.2, §7.5, §7.8, §11.1, §11.3.


Assume independently declared `type A` and `type B` with identical fields, and independently declared `layout X` and `layout Y` with identical representations. All other eligibility and validity requirements apply.

| Vector | Expected result |
|---|---|
| Copy A into A; copy A into B | First accepted; second rejected |
| Copy X into Y; explicit `x as Y` conversion of an X value | Both rejected |
| Pass A to B parameter; return A from B-returning method | Both rejected |
| Explicit field-by-field construction of B from A | Accepted |
| Bind/rebind `writable B` or `view B` from A storage | Rejected |
| Assign `Array<A>[4]` to `Array<B>[4]`; create `view Slice<B>` from A array | Both rejected |
| Assign `Array<A>[4]` to `Array<A>[2 + 2]` | Accepted |
| Assign callable with A parameter or result to corresponding B signature | Rejected |
| Map live X storage explicitly through its address as incompatible Y (even if representations match); separately map compatible X or establish Y in eligible raw storage | First rejected if statically established, otherwise UB at formation. Compatible mapping and eligible raw storage mapping accepted. Explicit replacement follows §10.3, not live aliasing (§7.9). |
| Cross-capacity string assignment with sufficient capacity; cross-capacity whole-string binding | First accepted; second rejected |

## CV-17 — AUD-03 expression and control-flow conformance vectors (revision 0.29)

**Specification:** §4.2–4.7, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.5–7.9, §8.1–8.10, §10.7, §11.1–11.2, §11.4, §13.4, §14.3.3, §14.7.


| Decision | Test / condition | Required outcome |
|---|---|---|
| AUD-03.01 | `addr buffer[index] + 4` | Extract indexed element address before addition |
| AUD-03.02 | `writable buffer[index]`; `writable (a + b)` | Eligible element binding; reject ordinary temporary binding |
| AUD-03.03a | `writable Slice<f32> at BASE + OFFSET length COUNT * 2` | Address addition and count multiplication belong to mapping operands |
| AUD-03.03b | Instrument address and count expressions; count transfers control | Address then count; no descriptor established on transfer |
| AUD-03.04 | Indirect callee slot replaced by argument evaluation | Invoke originally captured callable |
| AUD-03.05 | Instrument property receiver, RHS and setter | Receiver then RHS then setter; no getter |
| AUD-03.06 | Fresh volatile aggregate with two instrumented initialisers | First expression/write then second expression/write |
| AUD-03.07 | `pair = { first: 30, second: pair.first };` with old first 10 | Result first 30, second 10; interrupted RHS leaves pending store unperformed |
| AUD-03.08 | Fill argument rebinds receiver; empty slice fill with effectful argument | Original region filled; empty slice still evaluates argument once |
| AUD-03.09 | Append argument changes receiver to New and returns text suffix | Append suffix to New, not old contents |
| AUD-03.10 | Append a volatile character slice | Compilation error |
| AUD-03.11 | Ternary between String[8] and String[32] assigned to String[64] | Compilation error |
| AUD-03.12a | `(condition ? a : b) = 42;` | Compilation error |
| AUD-03.12b | Ternary between two writable slice descriptors | Compilation error |
| AUD-03.13 | `u8.canCast(256 as u32)`; `u8.canCast(256)` | False; compilation error for unresolved source type |
| AUD-03.14a | `(1.0 as f32) % 0.5` | Compilation error |
| AUD-03.14b | Boolean bitwise operation; enum arithmetic; callable equality | Compilation error each |
| AUD-03.15 | `var result: u32 = true ? 42 : (10 / 0);` | Compilation error |
| AUD-03.16 | Discard indexed value with runtime invalid index | Panic despite unused value |
| AUD-03.17 | `discard tasks[Device.getIndex()];` | Index evaluated once; bounds check retained; absence ignored |
| AUD-03.18a | Discard handled invocation directly versus discard its sum with 1 | Direct handler may fall through; sum operand handler must yield |
| AUD-03.18b | `discard pendingTask void { Logger.reportMissing(); };` | Valid; absent handler runs without replacement |
| AUD-03.19 | Yield from forEach to enclosing void handler | Compilation error |
| AUD-03.20 | Never method ends with forEach whose block always panics | Compilation error for possible normal fallthrough |
| AUD-03.21 | Break in while-condition handler; continue in for-update handler | Compilation error each |
| AUD-03.22 | Cases 10 and 0x0A; bare integer case for enum | Compilation error each |
| AUD-03.23 | Enum with all members covered and no default | Exhaustive for return analysis |
| AUD-03.24 | Defer argument handler returns from enclosing method | Incomplete defer not registered; earlier registrations execute normally |
| AUD-03.25 | `defer samples.fill(0.0);` | Compilation error |
| AUD-03.26 (amended) / L-005A.15an | Instrument operand and provider of release | Operand then provider once; deallocate method invoked |
| AUD-03.27 | Assembly output to setter property | Compilation error |
| AUD-03.28 | Effectful array-returning method followed by .LENGTH | Method executes once; fixed length returned |
| AUD-03.29a | `Device.getBuffer().fill(0);` returning ordinary array | Compilation error |
| AUD-03.29b | Value-only iteration of returned ordinary array; qualified element binding on same temporary | Accepted; compilation error respectively |
| AUD-03.30 | Assign to ordinary copied element inside forEach | Local copy changes; source unchanged |
| AUD-03.31 | Outer yield operand contains inner handler returning from method | Outer yield does not complete; actual exited scopes cleaned up |

## CV-18 — AUD-04 voidability, lifetime and failure conformance vectors (revision 0.30)

**Specification:** §5.4–5.5, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §8.9, §9.1, §10.7–10.8, §11.1, §11.4, §11.5.1–11.5.2, §11.6, §13.4.


UB vectors classify executions only; no particular runtime outcome or diagnostic is required. Use the final lifecycle and representation requirements (§9.9, §10.1–10.8, §11.2, §11.6, §14.6–14.7, §14.9).

| Decision | Scenario and expected result |
|---|---|
| AUD-04.01 | Test each eligible context for class and non-reference results; reject unresolved ordinary consumption. |
| AUD-04.02 | Direct return of voidable Task accepted; direct return of voidable usize rejected; explicit handler returning void accepted. |
| AUD-04.03 | Ternary with two voidable slots or direct void branch: compilation error. |
| AUD-04.04 | Presence test followed by unresolved member access: compilation error. |
| AUD-04.05 | Presence test of reference returned stale after cleanup: UB. |
| AUD-04.06 | Value handler lacking yield on a slot initialised present: compilation error. |
| AUD-04.07 | Capture an assignment destination once before the RHS. Nested replacement executes inner then outer defers before the single store. Panic prevents the store. |
| AUD-04.08 | Later operand releases earlier captured reference before call or other reference consumption: UB. |
| AUD-04.09 | RHS releases object containing captured field or setter receiver: UB if pending operation executes. |
| AUD-04.10 | Later initializer releases first stored object: stale first slot; corresponding whole-array assignment consuming stale capture: UB. |
| AUD-04.11 | Reused address may compare equal; addr on released object reference: UB. |
| AUD-04.12 | Release through readonly slot; subsequent reference read UB; reassignment rejected. |
| AUD-04.13 | Bind uninitialised u32 then write; bind uninitialised array then fill: valid; write through uninitialised binding: UB. |
| AUD-04.14 | Replace uninitialised descriptor or expired binding: accepted. |
| AUD-04.15 | Read LENGTH or addr of uninitialised descriptor: UB; type SIZE valid. |
| AUD-04.16 | Expired target: LENGTH/SIZE/addr retain captured values; element access UB. |
| AUD-04.17 | Empty mapped slice at unaligned address: valid; fill effect once; indexing fails. |
| AUD-04.18 | Release object then write through captured inline field binding: UB; independent surviving buffer remains usable. |
| AUD-04.19 | Return slice of value parameter versus slice of surviving caller buffer: expired access UB versus valid. |
| AUD-04.20 | Ordinary binding return rejected; qualified slice return accepted. |
| AUD-04.21 | Shrink below captured character then regrow: old character access UB. |
| AUD-04.22 | Replace Hello with World at equal length, then write captured first character: Corld. |
| AUD-04.23 | RHS clears string after destination bounds check: pending character write UB. |
| AUD-04.24 | Shrink during iteration: next access through invalidated range UB; append visits original extent. |
| AUD-04.25 (superseded) / L-005A.15p · AUD-07.103 | Release an eligible allocation once, repeat the release in a separate UB case and separately omit release. First release valid, repeated release UB, omission may leak. No destructor operation. |
| AUD-04.26 | Replace allocator slot then release with different instance: UB; captured original valid instance works. |
| AUD-04.27 | Reassign allocator field after defer: original allocator used; immediate release then deferred release: UB. |
| AUD-04.28 | Deferred value sees original value; deferred binding sees subsequent target mutation. |
| AUD-04.29 | Defer absent argument then populate slot: captured absence passed. |
| AUD-04.30 | Deferred argument handler returns from method: pending registration absent, earlier defers execute. |
| AUD-04.31 | Deferred void method loops indefinitely: later cleanup not reached. |
| AUD-04.32 | Read uninitialised u32: UB; query fixed array LENGTH and fill: valid. |
| AUD-04.33 | Read initialised field of partially initialised type: valid; whole copy with uninitialised field: UB. |
| AUD-04.34 | Field-initialised layout with untouched padding: valid representation copy. |
| AUD-04.35 | Invalid mapped enum read: UB; evaluated invalid checked enum conversion: panic if not statically known. |
| AUD-04.36 | Form ordinary mapping to invalid target, never access: UB. |
| AUD-04.37 | Verify mandatory checked failures versus UB preconditions; legitimate absence does not panic. |
| AUD-04.38 | Panic inside voidable call: no caller void handler; panic in defer: no later cleanup. |

## CV-19 — AUD-05 class/member/static initialisation conformance vectors (revision 0.31)

**Specification:** §2.3, §2.5, §3.2, §7.3–7.6, §7.8, §8.1, §9.2–9.4, §10.1–10.2, §11.1–11.4, §11.6, §13.1–13.4, §14.6–14.9.


| Decision | Expected behaviour |
|---|---|
| AUD-05.01 | Static class as reference type or direct abstract construction: reject; final class reference: eligible. |
| AUD-05.02 | Static class member with explicit static: reject; ordinary class static method with flag: valid. |
| AUD-05.03 | Class-qualified static field/method/constant/property: valid; instance or unqualified access: reject. |
| AUD-05.04 | Constant and method of identical name: reject. |
| AUD-05.05 | Ordinary named method matching class name: valid; no constructor interpretation. |
| AUD-05.06 | Class member named LENGTH: valid absent another applicable restriction. |
| AUD-05.07 | Forward method/accessor reference: valid; forward constant operand: reject. |
| AUD-05.08 | Private field accessed through another instance within declaring class: reject (L-011.47g); protected direct this: valid; cross-instance access: reject; unrelated class: reject. |
| AUD-05.09 | Public getter/private setter or reverse: valid; inaccessible selected accessor: reject. |
| AUD-05.10 | Public getter returns eligible slice of private array: caller may use slice, not name private array. |
| AUD-05.11 | addr of value property or binding to value property: reject; resolved reference object address: eligible. |
| AUD-05.12 | Getter reading itself invokes getter again; mandatory inline recursion rejected. |
| AUD-05.13 | Field inferred from numeric initialiser: reject; eligible inferred local: valid. |
| AUD-05.14 | Readonly static field used as constant operand: reject. |
| AUD-05.15 | Readonly/volatile descriptor slot: reject; eligible volatile element access: valid. |
| AUD-05.16 | RHS rebinds original field: write-through uses captured original target, subject to validity. |
| AUD-05.17 | Resolved temporary object reference field access: valid; binding to returned value field: reject. |
| AUD-05.18 | Setter-only binding property assigned explicit compatible writable binding: valid; bare value: reject. |
| AUD-05.19 | Setter assigned bare slice getter: reject; explicit qualified forwarding: valid. |
| AUD-05.20 | Getter and setter different string capacities or slice qualifications: reject. |
| AUD-05.21 | Different-capacity string argument to compatible setter: ordinary checked parameter semantics. |
| AUD-05.22 | Callable-valued getter invoked once before arguments; unresolved voidable callable: reject. |
| AUD-05.23 | Forward constant operand in static initialiser: reject. |
| AUD-05.24 | Ordinary typed static value/reference field without initialiser: reject. Eligible raw Storage reservations remain the separate declaration exception. |
| AUD-05.25 | Eligible constant-address mapping: valid; statically misaligned mapped slice: reject; runtime address operand: reject. |
| AUD-05.26 | Static slice of earlier or later eligible static array: valid; forwarding mutable static slice descriptor: reject. |
| AUD-05.27 | Constant addr of static field: valid; unresolved address used as array extent: reject. |
| AUD-05.28 | Same-symbol difference/equality: fully evaluable; independent symbol difference/ordering or unresolved bitwise operation: reject in constant context. |
| AUD-05.29 | Eligible static callable array or native vector address array: valid; addr of ordinary non-native non-assembly method: reject. |
| AUD-05.30 | Explicit all-void reference array: valid; scalar void as array initialiser: reject. |
| AUD-05.31 | Readonly ordinary static reference with uninitialized or void: reject; mutable uninitialized ordinary slot: valid. |
| AUD-05.32 | Layout literal with symbolic data addresses and numeric values: valid; prohibited reference field in layout: reject. |
| AUD-05.33 | Array or composite literal with uninitialized constituent: reject; whole uninitialized then individual write: valid. |
| AUD-05.34 | Verify initial values before entry and absence of automatic application calls or clearing of explicitly uninitialised static storage. |
| AUD-05.35 | Entry normal return executes lexical defers but no automatic static release; reset/panic no mandated shutdown. |
| AUD-05.36 | Private native export: valid; user definition of reserved native boundary or mismatched external signature: reject. |
| AUD-05.37 | Use an otherwise eligible nonrecursive implemented static method. Accept inline alone and noinline alone even when uncalled. Reject the pair together even when unused. Reject inline on a standalone asm method and on a recursive method under .043. An ordinary eligible implementation containing a valid inline assembly block remains eligible. Keep the mandatory direct-call test distinct from declaration validity. Where an inline block is duplicated through inlining, preserve observable execution count along executed paths. Reordered eligible flags are equivalent. A native entry with eligible signature is valid. |
| AUD-05.38 | Absent RHS getter passed to voidable setter: called once; handler returns before assignment: setter not called. |
| AUD-05.39 | Unused invalid declaration: reject; uninitialised field read: UB; checked out-of-bounds access: panic. |
| AUD-05.40 | Documentation coverage: verify all 40 original audit items against the consolidated rules; no new runtime machinery. |


## CV-20 — AUD-06 supplemental conformance vectors (revision 0.32)

**Specification:** §0.2, §2.3, §2.5, §4.1–4.9, §5.2, §5.4–5.5, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §8.1, §8.3, §9.3, §10.1–10.2, §10.7–10.8, §11.1–11.4, §11.6, §13.3–13.4, §14.6–14.9.


Outcome taxonomy (AUD-06.26): ACCEPT = compiles; REJECT = compilation error; VALUE = specified result; EFFECT = specified observable behaviour; PANIC = runtime panic; FAIL = recoverable failure under the applicable contract; UB = no required outcome or diagnostic; UNSPECIFIED = no required outcome or documentation; IMPLEMENTATION-DEFINED = verify documented choice; CONDITIONAL = requires a stated implementation, target or fixture prerequisite. Existing vectors retain their stated outcomes and may contain multiple classifications. Static/runtime pairs use required constant contexts and runtime inputs respectively; apply L-017.37–43 to the individual operations.

| Decision | Vector | Outcome |
|---|---|---|
| AUD-06.06 | Return/yield captured reference then cleanup releases object | EFFECT: internal transfer allowed; UB on subsequent consumption |
| AUD-06.09 | Compare eligible voidable string invocation with void | ACCEPT; VALUE: presence result |
| AUD-06.10 | Map valid uninitialised string storage and assign valid literal; separately read invalid prior representation | ACCEPT/EFFECT; UB for invalid read |
| AUD-06.11–12 | Copy expired descriptor, query length/address, subslice valid range; access expired element | VALUE/EFFECT for descriptor operations; UB for element access |
| AUD-06.12 | Expired descriptor with invalid runtime range | PANIC under normal range rules |
| AUD-06.13 | Shrink string then derive nonempty subslice of invalidated range; access element; fresh slice from string | UB for inherited invalidation; ACCEPT/VALUE for fresh access |
| AUD-06.15 | Index uninitialised descriptor | UB, not required panic |
| AUD-06.16 | Temporary array property/index/value iteration; writable binding or mutation | ACCEPT/EFFECT for first; REJECT for latter |
| AUD-06.17 | Forward named type declaration; indirect recursive value containment; forward constant operand | ACCEPT; REJECT; REJECT |
| AUD-06.19 | Static symbolic mapped slice with relocation-dependent representation check | CONDITIONAL on permitted relocation and target/link integration; final static representation must satisfy §6.1.3, §7.4, §13.1 and §14.8 without implicit application initialisation. |
| AUD-06.20 | Copy absent reference state; separately consume stale present state | VALUE: absence; UB |
| AUD-06.27 / AUD-01.08–09 | Duplicate, unknown, incompatible definition parameters; contextual identifier as ordinary member | REJECT first three; ACCEPT last |
| AUD-06.27 / AUD-01.16–17 | Verify the final grammar and the disposition of historical OPEN items | Documentation check; no executable test required |
| AUD-06.28 | Equal evaluated extents with different integer types; distinct nominal types inside nested arrays | ACCEPT first; REJECT interchange second |
| AUD-06.28 | Callable signatures differing only in parameter or result voidability | REJECT interchange |
| AUD-06.28 | Explicit writable-to-view reduction; implicit reduction; lost volatility; recursively volatile constant | ACCEPT first; REJECT remaining |
| AUD-06.28 | Unrepresentable representation size; enum conversion requiring truncation; negative integer to char | REJECT size; REJECT/PANIC conversion according to evaluation context |
| AUD-06.29 | Instrument destination, RHS, store; interrupt RHS | EFFECT: destination then RHS then store on normal completion; no pending store on interruption |
| AUD-06.29 | Instrument aggregate initialisers, indirect call, setter, mapped slice, defer registration, asm writeback | EFFECT: accepted capture/order; interrupted preparation prevents pending operation; compare optimised and unoptimised builds |
| AUD-06.30 | Overwrite stale slot, query expired descriptor, initialise mapped storage, copy layout padding, rebind invalid slot | ACCEPT/EFFECT; corresponding invalid semantic reads UB |
| AUD-06.31 | Getter/setter underlying reference type identical with all four ordinary/voidable combinations | ACCEPT subject to existing accessor eligibility |
| AUD-06.31 | Setter-only ordinary binding parameter; ordinary binding getter; mixed static/instance pair | ACCEPT first; REJECT others |
| AUD-06.31 | Invoke callable-valued getter result; direct accessor invocation/extraction | EFFECT: getter once before arguments; REJECT direct accessor operations |
| AUD-06.32 | Symbol+offset, same-symbol difference, unrelated symbol difference as extent | ACCEPT relocation; VALUE when placement-independent; REJECT extent |
| AUD-06.32 | Later static array slice, runtime descriptor read, getter in static initializer | ACCEPT first; REJECT others |
| AUD-06.32 | Before entry: absence state, explicit uninitialised storage, reserved native boundaries | EFFECT: absence established; no clearing writes; entry/panic retained; no assertion about uninitialised bits |
| AUD-06.34 | Array stride/size and char width | VALUE: element SIZE, N times element SIZE, four bytes; target-independent |
| AUD-06.34 | Target profile address/usize and slice sizes | VALUE: initial target 4/4/8 bytes; CONDITIONAL: x64 8/8/16 bytes only if a future x64 profile establishes those representations |

### CV-21 — Checked failure matrix (AUD-06.33)

**Specification:** §4.3, §4.5–4.9, §6.1.2–6.1.3, §6.2.3, §10.2, §10.5–10.6, §11.6, §13.4.


| Condition | Required static invalid case | Runtime invalid case |
|---|---|---|
| Integer division/remainder by zero | REJECT | PANIC |
| Shift count | REJECT | PANIC |
| Numeric/enum/char checked conversion | REJECT | PANIC |
| Array/slice/string index or range | REJECT | PANIC |
| Mapped slice representation (length, address arithmetic, alignment) | REJECT | PANIC |
| Incompatible typed mapping | REJECT when statically established | UB at formation |
| Invalid language-managed acquisition requirement | REJECT | UB |
| Invalid direct allocator request | UB classification; diagnostic optional | UB |
| Stack exhaustion | Not a mandatory static diagnostic | UB |
| String capacity | REJECT | PANIC |
| Valid allocator request fails | Not applicable | FAIL with AllocationError; no initialiser evaluation |
| Floating division by zero | VALUE: IEEE 754 | VALUE: IEEE 754 |

Repeat eligible runtime cases with discard and selected/skipped branches; statically invalid operations remain rejected even in skipped code. No mandatory panic or outcome for UB.

### CV-22 — Coverage index (AUD-06.35)

**Specification:** §0.2, §2.1–2.5, §4.1–4.9, §5.1–5.6, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §8.1–8.9, §9.1–9.9, §10.1–10.8, §11.1–11.4, §11.5.1–11.5.2, §11.6, §13.1–13.5, §14.6–14.10.


| Decision group | Primary normative location | Conformance group / supplement | Prerequisites |
|---|---|---|---|
| AUD-01.01–21 | §2.1–2.5, §3.1, §6.2.2, §9.3, §11.1, §11.3–11.4, Appendix A | AUD-01 grammar; AUD-06.27 | Apply the integrated declaration grammar. |
| AUD-02.01–27 | §4.1–4.9, §5.1–5.6, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §11.1, §11.3 | AUD-02 and AUD-02.27; AUD-06.28 | Target representations (§14.6, §14.9). |
| AUD-03.01–31 | §4.2–4.7, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.8, §8.1–8.10, §10.7, §11.1–11.2, §11.4, §13.4, §14.3.3, §14.7 | AUD-03; AUD-06.29 | Mandatory static knowledge (§13.4); assembly integration (§8.10, §11.2, §11.6, §14.3.3, §14.6–14.7, §14.9). |
| AUD-04.01–38 | §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §9.1, §10.1–10.8, §11.1, §11.4, §11.5.1–11.5.2, §11.6, §13.4 | AUD-04; AUD-06.30 and failure matrix | Final lifecycle and evaluation rules. |
| AUD-05.01–40 | §3.1–3.5, §8.1, §9.2–9.4, §10.1–10.2, §11.1–11.4, §11.6, §13.1–13.4, §14.6–14.9 | AUD-05; AUD-06.31–32 | Final declaration, target and constant rules. |
| AUD-06.01–44 | §0.2 and applicable Chapters 2–14 | Supplemental vectors and historical register | Documentation-only items require review. Apply current prerequisites. |

This index maps groups to coverage, not a claim of executed or exhaustive individual test coverage. Further fixture-level mapping belongs to the compiler test plan; missing individual cases must be recorded there rather than silently treated as tested.


## CV-23 — Revision 0.33 supplemental conformance vectors (L-011.41–49)

**Specification:** §8.1, §9.3–9.4, §9.6, §10.1–10.2, §10.6, §11.1–11.4.


| Decision | Case | Expected result |
|---|---|---|
| L-011.41–43 | Explicit accessible constructor with matching positional arguments; fallthrough or return void | Valid |
| L-011.41–43 | Constructor return type, value return, direct call, duplicate constructor, default/named arguments or definition parameter | Compilation error |
| L-011.42 | Ordinary class without constructor; parameterless construction | Implicit public constructor; declaration initialisers applied |
| L-011.42 | Static class construction, abstract direct construction, protected constructor in final class | Compilation error |
| L-011.44–45 | Omit field initialiser; runtime/new/this declaration initialiser | Compilation error |
| L-011.44–45 | Explicit uninitialized field; semantic read before valid write | Declaration valid; read UB |
| L-011.45 | Observable volatile declaration initialisers | Textual order before body, width preserved |
| L-011.46 | Direct this readonly field assigned twice in declaring constructor | Valid |
| L-011.46 | Explicit uninitialized readonly field with implicit constructor | Valid declaration; uninitialised semantic read UB |
| L-011.46–47 | Readonly assignment via alias, helper, or writable binding | Compilation error |
| L-011.47g | Direct this private field/method/property in declaring implementation | Valid |
| L-011.47g | Other same-class object or alias of this accessing private instance member | Compilation error |
| L-011.47g | Static method accesses private instance member | Compilation error |
| L-011.47g | Static or instance method accesses private static member by class qualification; private constructor from factory | Valid subject to ordinary eligibility |
| L-011.75 | Same-class protected cross-instance access or static method access to protected instance member | Compilation error |
| L-011.47g | Unrelated class accesses protected/private member | Compilation error |
| L-011.75 | Direct this access to inherited protected member | Valid; alias or other reference rejected |
| L-011.47k / L-005A.16.38 | Direct release this or defer release this in constructor | Compilation error |
| L-011.48 | Publish this then synchronously invoke method reading already initialised field | Valid; observes current state |
| L-011.48 / L-005A.16.38 | Indirect invalidation of receiver followed by normal constructor completion | UB |
| L-011.48 | Panic after publication | No implicit rollback or cleanup |
| L-011.49 | Named and unnamed local objects in same lexical block | Both expire on block exit |
| L-011.49 | Store inner-scope local reference in outer slot then consume after exit | UB; overwriting slot without reading remains valid |
| L-011.49 | Reassign reference to new object while old object alive | Distinct identities; no implicit release |
| L-011.49 | Local construction in loop body; repeated iterations | Independent lifetimes; physical reuse permitted |
| L-011.49 | Local construction in loop condition/update | Compilation error |
| L-011.49 | Local construction in for initialiser | Loop-scope lifetime |
| L-011.49 | Return local reference; consume after method return | UB |
| L-011.49 | Constructor stores locally constructed child in field; consume after constructor return | UB |
| L-011.49 | Eligible deferred operation with new local operand | Construction at registration; deferred operation before expiry |
| L-011.49 / L-005A | Normal scope exit of local object | Lifetime ends; no automatic resource cleanup |
| L-011.50–51 / L-005A | Former new Class() on static; new Class() on Memory.static | Former rejected; latter accepted in eligible executable context |

## CV-24 — L-005A conformance vectors (revision 0.34)

**Specification:** §7.7, §7.9, §9.4, §10.1–10.8, §11.5.1–11.5.2, §14.8.


These vectors describe normative outcomes, not executed compiler tests. All snippets assume eligible declarations and handlers. UB cases impose no required runtime result; optional diagnostics remain separate. Apply current polymorphic release rules. Direct external construction and exception mechanisms remain excluded.

| Decision | Case | Required outcome |
|---|---|---|
| .3–4, .15e–g | Local reference to persistent object; exit reference scope | Binding expires; object persists |
| .3, .16.37 | Local new in repeated loop condition/update | REJECT; local loop-body construction independent per iteration |
| .4, .15ax–ay | Execute same persistent construction site twice sequentially | Same reservation; constructor executes twice; prior reference stale |
| .16.36 | Recursive overlapping persistent construction | UB; no mandatory guard |
| .5, .6, .16.24 | Map existing uninitialised raw region then write | No implicit read/write on mapping; write establishes contents |
| .6, .15i–k | Raw fixed capacity; runtime allocator capacity; try copy/index/return reservation | ACCEPT eligible reservations; REJECT raw value operations |
| .7, .16.29 | Static zero capacity; dynamic zero; unsupported positive capacity | REJECT; UB; AllocationError respectively |
| .7, .15aq–as | Stronger alignment on eligible storage; weaker/non-power-of-two alignment | Correct requested alignment; REJECT invalid static requests |
| .14ab–ag, .16.31–32 | Section on persistent object/raw reservation; local or allocator reservation | ACCEPT supported placement; REJECT invalid placement; unsupported section fails compile/link |
| .9–10 | Static/instance allocator with exact public signatures; missing/incorrect required method; ordinary class as allocator | ACCEPT first; REJECT others |
| .11, .16.40–41 | Valid allocator failure; valid success at numeric zero | Distinct failure and success, no sentinel/panic |
| .15z–ac | Explicit acquisition failure handler, unhandled acquisition into voidable slot, passive handler yield | ACCEPT first. REJECT second and third. |
| .15aa, .16.45 | Handler yields compatible fallback reference from different provider | ACCEPT; release must use actual origin, no hidden provenance |
| .15ad | Discard successful allocator-backed construction with explicit failure handler | Observable construction retained; no automatic release |
| .15w–y | Instrument capacity, provider, allocate, arguments, constructor | Capacity/provider once; allocate before args; constructor last |
| .15w–x | Allocation fails before side-effecting initializer | Initialiser/args not evaluated |
| .15ae, .16.54 | Initialiser transfers control away after acquisition | Original release invoked exactly once if valid; violated LIFO eligibility UB |
| .16.57 | Handler defer, abandoned acquisition, outer defer | Nested defer, incomplete release, outer defer order |
| .15af, .16.59 | Panic while acquisition incomplete with defers pending | No cleanup, no release or unwind |
| .15ag–ai | Change variable used for raw capacity after acquire | SIZE retains the original capacity. Release passes only the base. |
| .16.30 | Named typed allocation with declaration alignment 64 | Acquisition requests 64-byte alignment. Release passes the address alone. |
| .15as | Object construction or release with explicit alignment, even if natural | REJECT both |
| .15aj–am | Release concrete alias; raw address; passive subfield/access binding | ACCEPT eligible alias; REJECT other language-managed operands |
| .16.47 | Release directly known local/persistent storage; wrong unknown origin | REJECT first; UB latter |
| .15ao, .16.50 | Release via alias then reallocate at same address | Prior references stale; overwrite without old read permitted |
| .16.16,.49 | Release allocator/backing with outstanding dependencies under valid parent contract | Dependent allocations invalid; later use UB; no automatic release bookkeeping |
| .15ap,.16.56,.58 | Register deferred release; reassign slot/provider; optionally release early | Captured address and provider used; early release does not cancel, eventual repeat UB |
| .15av,.16.25–27 | Replace u32 with f32 in valid raw region; read old binding before new write; partial invalid overlap | New binding uninitialised; old contents invalid immediately; invalid access/overlap UB |
| .15p,.16.06–07 | Former destroy statement/destructor declaration; ordinary identifiers of these names | Former syntax REJECT; names ordinary identifiers |
| .16.38 | Direct release this in constructor; indirect invalidation before completion | REJECT direct; UB indirect |
| .16.34 | Polymorphic release | Resolved L-011.119–126; see Phase 10 vectors |
| .15aw | Explicit new into raw existing storage | DEFERRED L-011.136; reject in V1 |


## CV-25 — L-011.50–54 construction conformance vectors (revision 0.35)

**Specification:** §9.4, §10.1–10.2, §10.6–10.8, §11.5.2.


| Decision | Case | Expected result |
|---|---|---|
| .50a–b, .54b | Default local and explicit `Memory.local` construction; explicit eligible allocator constructor argument | Valid; uniform constructor semantics |
| .51a–c | `new Timer() on Memory.static` during application execution; copy reference into eligible local/static slot | Valid; independent storage durations |
| .52a–c | Allocator-backed construction with explicit failure handler | Valid; failed acquisition skips arguments and initialisation |
| .50a, .52d | Copy compatible references originating from distinct providers | Valid; no ownership transfer |
| .50e, .54c | Direct construction of abstract or static class | Rejected |
| .53b | `location as Timer` for an address operand | Rejected |
| .51a | Implicit pre-entry application object construction | Prohibited |
| .51d | Runtime initialisation of readonly static reference slot | Rejected |
| .50c | Evaluate reference to object local to a completed constructor | UB |
| .51e, .53e | Evaluate old reference following sequential persistent replacement | UB |
| .54c | Recursive/concurrent overlapping construction at one persistent reservation | UB |


## CV-26 — L-011.55–68 embedded composition conformance vectors (revision 0.36)

**Specification:** §9.5–9.6, §9.9, §10.7–10.8.


These vectors use §0.2 fragment conventions; allocator, panic handler and other supporting declarations are assumed eligible unless otherwise specified. Apply the final representation and release requirements (§9.9, §10.7). No compiler execution is implied.

### CV-27 — Positive compilation and identity examples

**Specification:** §9.3–9.6, §9.9, §10.1–10.2, §10.6–10.7.


```typescript
export class Timer {
    public readonly var frequency: u32 = uninitialized;
    private var running: boolean = false;

    public constructor(frequency: u32) {
        this.frequency = frequency;
    }

    public function start(): void {
        this.running = true;
        return void;
    }
}

export class TimerBank {
    private var[embedded, alignment: 32] primary: Timer;
    public var[embedded] timers: Array<Timer>[8];

    public constructor(frequency: u32) {
        var rate: u32 = frequency;
        construct this.timers(rate);
        construct this.primary(rate);
        this.primary.start();
    }

    public function getPrimary(): Timer {
        return this.primary;
    }

    public function getTimer(index: usize): Timer {
        return this.timers[index];
    }

    public function startAll(): void {
        this.timers.forEach((index, timer) {
            timer.start();
        });
        return void;
    }
}

// Independent method-body fragment:
var bank = new TimerBank(48000) on Memory.static;
readonly var first: Timer = bank.getPrimary();
var alias: Timer = bank.getPrimary();
var same: boolean = addr first == addr alias; // true
var distinct: boolean = addr bank.timers[0] != addr bank.timers[1]; // true
var count: usize = bank.timers.LENGTH; // 8
first.start();
alias = bank.getTimer(0); // rebind ordinary reference only
```

| Decision | Positive case | Expected result |
|---|---|---|
| .55–56 | Ordinary reference field alongside embedded field; explicit parameterless child construction | Accepted; independent mechanisms |
| .57 | Stronger aligned embedded field within enclosing object | Accepted; required alignment propagates |
| .58 | Pass/return/extract valid child reference; `addr` on that reference | Accepted; ordinary class reference and object address |
| .59 | Preparatory computation and interleaved method call; child construction in order differing from declarations | Accepted; explicit statement order |
| .59 | Early normal return after all embedded construction; panic path before construction | Accepted |
| .60–61 | Readonly reference to embedded object; invoke its public mutable method | Accepted; slot protection only |
| .61 | Public/protected/private fields used in eligible contexts; private child exposed by public getter | Accepted; ordinary accessibility |
| .62 | Reassign extracted reference; invoke reset method | Accepted; embedded identity unchanged |
| .63 | Local, persistent or allocator-backed parent; valid release of allocator-backed parent | Accepted; original complete reservation |
| .64 | Parent embeds child whose constructor receives and stores ordinary parent reference; ordinary recursive reference fields | Accepted; finite representation |
| .65 | Fixed array constructed as one field; indexed access, LENGTH, ordinary forEach | Accepted; no reference-array materialisation |
| .65k | Query `this.timers.LENGTH` before construction | Accepted; valid enclosing receiver and no element read |
| .65p | Class embeds array of concrete classes which themselves embed arrays | Accepted; finite nested composition |

### CV-28 — Mandatory compilation rejection vectors

**Specification:** §9.2–9.6, §9.9, §10.1–10.7.


Each row describes an independent invalid case, assuming other declaration obligations are satisfied where applicable.

| Decision | Invalid case | Required result |
|---|---|---|
| .55–56 | Embedded local, static field, parameter, return or type/layout field | Reject |
| .56 | `var[embedded] timer: Timer = uninitialized;` or any other initialiser | Reject |
| .56 | `var x = construct this.timer();` | Reject; statement only |
| .57 | Embedded `section`, unsupported alignment or alignment weakening natural requirement | Reject |
| .58g | `view this.timer` or `writable this.timer` | Reject |
| .59a,c | Construction in ordinary method, through alias/other receiver, or nested block/loop/conditional/handler | Reject |
| .59b,d,j | Missing or duplicate construct; no explicit enclosing constructor | Reject |
| .59e | Structurally reachable normal return before final construction, including argument handler | Reject |
| .59i | Direct `this.timer.start()` or own-field reference argument before construction completes | Reject |
| .61 | Whole embedded field `readonly` or `volatile`; inaccessible child member or constructor | Reject |
| .61i | Enclosing constructor assigns child's readonly field | Reject |
| .62 | `this.timer = this.timer;`, independent reconstruction, `embedded` with `replace` or `voidable` | Reject |
| .63 | `construct this.timer() on Memory.static;` or independent field provider | Reject |
| .63 | `release this.timer on Allocator;` or `defer release this.timer on Allocator;` | Reject |
| .63g–h | Embedded class in allocator; embedded allocator in class | Reject; deferred |
| .64 | Direct/indirect recursive embedded containment or representation overflow | Reject |
| .65c | Zero/runtime extent; primitive/data/static/abstract/allocator element | Reject |
| .65d–g | `construct this.timers[0]();`, `[each index]` form, duplicate whole-array construct or premature direct element access | Reject |
| .65i | Statically established invalid array index under existing L-008 rules | Reject |
| .65j,l | Whole array as RHS/argument/return, array or element assignment | Reject |
| .65m,o | Array slice/range/view/writable, `.fill()`, whole-array equality/inequality or conversion | Reject |
| .65p | Direct multidimensional embedded array declaration | Reject |
| .65q | Direct release/deferred release of embedded array element | Reject |

### CV-29 — Defined runtime and observable semantics

**Specification:** §9.5–9.6, §9.9, §10.7–10.8.


| Decision | Test scenario | Expected outcome |
|---|---|---|
| .57,.63 | Instrument provider for a parent with nested embedded objects/arrays | One enclosing acquisition and one valid release, original base passed to the same provider; no child allocations/releases solely for embedding |
| .57,.65h | Check child address against required alignment and adjacent array element address differences | Alignment satisfied; positive uniform stride of complete element representation, no assumed exact class ABI |
| .58 / .83 | Compare extracted addresses of aliases to same child; compare addresses of distinct nonoverlapping array elements | Equal; unequal; no general identity guarantee |
| .59 | Log ordinary initialisation and constructor execution, with nested child calls | Ordinary declaration initialisers before body; explicit statement order; child completion before next statement |
| .59,.65e | Side-effecting constructor argument expressions | Left-to-right, exactly once per statement, even for whole array |
| .65d–h | Constructor records its invocation order and element addresses | Exactly N normally completed invocations in ascending index order; same captured arguments |
| .65i | Runtime index outside extent | Panic under ordinary bounds rules |
| .65n | Iterate and record indices/references; reassign eligible local element binding | Ascending order, normal iteration control; no embedded slot reassignment |
| .60h | Defer child cleanup on valid local parent or before valid enclosing deferred release | Existing capture and LIFO order; cleanup before applicable storage expiry |
| .59l,.65g | Panic during argument evaluation or child constructor | No subsequent construction, no rollback, automatic cleanup or unwinding |
| .62f | Sequential reuse of persistent parent reservation, observe new valid children only | New construction of all children; previous references not revived |

### CV-30 — UB classification vectors (not execution tests)

**Specification:** §9.5, §10.7–10.8.


| Decision | Invalid execution | Classification |
|---|---|---|
| .58e,.60 | Consume returned child reference after local parent expiry | UB |
| .58h,.59i | Called method/alias indirectly evaluates child before establishment | UB |
| .60 | Evaluate stale child or descendant reference after enclosing release/replacement, including absence comparison | UB |
| .60g | Consume slice element into expired constituent storage | UB; descriptor-only exceptions unchanged |
| .60h | Execute deferred invocation after enclosing object invalidation | UB |
| .63c–f | Indirect immediate/deferred release of embedded object, or manual release with incorrect allocation provenance | UB under existing release preconditions |
| .65e | Later constructor consumes captured reference made stale by earlier element construction | UB |
| .65g | Indirectly evaluate not-yet-established array element | UB |

No required diagnostic or runtime outcome for UB. Optional diagnostics do not alter classification.

## CV-31 — Phase 7 conformance vectors (L-011.88)

**Specification:** §9.1–9.2, §9.6–9.8, §10.7, §11.4.


| Decision | Case | Required result |
|---|---|---|
| .69–71 | Multilevel inheritance; ordinary reference cycle | Accepted |
| .70–71 | Static/final/allocator base; self/indirect cycle; embedded array plus inheritance cycle | Reject each |
| .73–74 | Hide private ancestor field; derived qualification of base static member | Reject each |
| .75 | Direct this protected in declaring/derived implementation; alias of this; sibling receiver; static method accessing protected instance | Accept first; reject others |
| .75 | Protected static through declaring base qualification; private static from descendant | Accept; reject |
| .76–77 | Store super as value; super.field; private base constructor; independent construction through protected base constructor in descendant | Reject each |
| .77 | Prepare arguments before top-level super; nested, missing, duplicate super; return before super; this in preceding statements or arguments | Accept first; reject others |
| .78 | Instrument multilevel constructor prefixes, field initialisers and bodies | Prefixes descend; root fields/body then each derived level fields/remainder; once each |
| .78 | Panic before or within super | No subsequent derived initialisation or unwind |
| .79–80 | Derived writes inherited readonly; reconstruct inherited child; embed concrete derived object | Reject first two; accept third |
| .81–82 | Implicit/transitive/explicit upcast; downcast; sibling conversion; runtime type test | Accept upcasts; reject others |
| .83–85 | Direct reference equality; eligible presence test; addr before/after upcast | Reject first; accept second; equal numerical addresses |
| .83 | Compare saved raw addresses after reuse; addr on stale reference | Numerical comparison; UB |
| .84 | Conditional ancestor/descendant; siblings without context; siblings with explicit common base context | Base result; reject; explicit base result |
| .84 | Whole array or slice covariance; callable variance; individual element upcast | Reject first three; accept individual element |
| .84 | Voidable derived to base transfer | Preserve absence or present upcast; no implicit resolution |
| .86 | Independent root classes | Accepted; no implicit common root or members |
| .78/.88 | Indirect read of uninitialised derived state | UB; no mandatory tracking |


## CV-32 — Phase 8 conformance vectors (L-011.102h–l)

**Specification:** §8.1, §9.3–9.4, §9.6–9.7, §9.9, §10.7, §11.1–11.2, §11.4.


Positive execution and mandatory rejection coverage; identifiers denote minimum coverage, not individual files. Accessor vectors integrated under .98R (additional PROP vectors below). Defined semantics must agree across supported optimisation configurations; UB vectors impose no runtime outcome, including debug. Performance benchmarks separate.

| ID | Positive coverage |
|---|---|
| VIRT-01 | Ordinary public/protected implemented method in extensible class dispatches polymorphically without a flag |
| VIRT-02 | Explicit compatible override |
| VIRT-03 | Override across multiple inheritance levels |
| VIRT-04 | Inherited implementation without overriding |
| VIRT-05 | Dispatch through upcast reference |
| VIRT-06 | Virtual invocation through this |
| VIRT-07 | Abstract contract implementation |
| VIRT-08 | Incremental abstract fulfilment |
| VIRT-09 | Inherited abstract implementation |
| VIRT-10 | Final override invocation |
| VIRT-11 | Explicit super invocation |
| VIRT-12 | Nested virtual call in super-selected implementation |
| VIRT-13 | Deferred virtual invocation |
| VIRT-14 | Deferred super invocation |
| VIRT-15 | Receiver capture before arguments |
| VIRT-16 | Virtual voidable return |
| VIRT-17 | Actual-class dispatch during base construction |
| VIRT-18 | Abstract call during construction |
| VIRT-19 | Escaped-reference construction dispatch |
| VIRT-20 | Extensible base with no overridable members still has a header; final descendant retains one complete-object header |
| VIRT-21 | Virtual and abstract accessors |

| ID | Mandatory rejection |
|---|---|
| VIRT-N01 | Attempt to override private method |
| VIRT-N02 | Attempt to override static method |
| VIRT-N03 | Redundant method finality in final class (including override) |
| VIRT-N04 | Bodyless ordinary instance method without explicit abstract (otherwise not eligible external declaration) |
| VIRT-N05 | Abstract method with body |
| VIRT-N06 | Abstract method in ordinary class |
| VIRT-N07 | Abstract class instantiation |
| VIRT-N08 | Concrete class with unresolved contracts |
| VIRT-N09 | Override non-virtual method |
| VIRT-N10 | Override nonexistent contract |
| VIRT-N11 | Override final method |
| VIRT-N12 | Accessibility mismatch |
| VIRT-N13 | Parameter type mismatch |
| VIRT-N14 | Return type mismatch |
| VIRT-N15 | Access qualification mismatch |
| VIRT-N16 | Voidability mismatch |
| VIRT-N17 | Covariant or contravariant signature |
| VIRT-N18 | Re-abstraction |
| VIRT-N19 | Removed `virtual` flag in any declaration; invalid/redundant finality flags |
| VIRT-N20 | Super call to unresolved abstract method |
| VIRT-N21 | Super private invocation |
| VIRT-N22 | Arbitrary ancestor selection |
| VIRT-N23 | Super as value |
| VIRT-N24 | Protected invocation through unrelated reference |
| VIRT-N25 | Direct derived receiver use before base construction |
| VIRT-N26 | Readonly initialisation through virtual method |
| VIRT-N27 | Invalid abstract/override/final accessor or removed `virtual` flag |

### CV-33 — Virtual and abstract property conformance (L-011.98Ru)

**Specification:** §9.3, §9.6–9.7, §11.4.


| Test | Required behaviour |
|---|---|
| PROP-V01 | Virtual getter selection |
| PROP-V02 | Virtual setter selection |
| PROP-V03 | Mixed default-overridable and statically selected accessors (e.g. final or private counterpart) |
| PROP-V04 | Independent accessor overrides |
| PROP-V05 | Mixed implemented and abstract accessors |
| PROP-V06 | Inherited abstract accessor fulfilment |
| PROP-V07 | Independent accessor finality |
| PROP-V08 | Super getter selection |
| PROP-V09 | Super setter selection |
| PROP-V10 | Receiver capture before setter RHS |
| PROP-V11 | Virtual voidable getter |
| PROP-V12 | Virtual absence-aware setter |
| PROP-V13 | Construction-time accessor dispatch |
| PROP-V14 | Virtual accessor devirtualisation preserves semantics |
| PROP-N01 | Addition of missing inherited accessor |
| PROP-N02 | Override of private/static or otherwise non-overridable accessor |
| PROP-N03 | Override of final accessor |
| PROP-N04 | Accessor signature/accessibility mismatch |
| PROP-N05 | Unfulfilled abstract accessor in concrete class |
| PROP-N06 | Super access to unresolved abstract accessor |
| PROP-N07 | Invalid accessor definition parameter combinations |
| PROP-N08 | Direct deferred property access (including super) |
| PROP-N09 | Super field access |

### CV-34 — Phase 8R conformance additions (P8R.01–23)

**Specification:** §9.2, §9.4–9.7, §9.9, §11.2, §11.6, §14.6–14.7, §14.9.


These supplement the revised VIRT/PROP vectors above; representation checks may inspect compiler output or target ABI fixtures. Concrete byte offsets and descriptor contents are not specified here.

| ID | Required behaviour |
|---|---|
| P8R-V01 | Public and protected instance methods introduced without flags in an extensible class are overridable; upcast invocation selects actual implementation. |
| P8R-V02 | Explicit abstract class with no abstract methods remains non-instantiable; abstract methods require explicit flag and no body. |
| P8R-V03 | New final public/protected method statically selected (no new virtual contract); nested eligible calls still dispatch by actual class. |
| P8R-V04 | Final override retains original dispatch contract; invocation through base reference selects it. |
| P8R-V05 | Extensible concrete class with only private/static/final methods still has one descriptor binding; empty extensible class likewise. |
| P8R-V06 | Final descendant shares one complete-object header, not one per base; newly introduced methods are direct. |
| P8R-V07 | Standalone final class without interfaces has no class header. |
| P8R-V08 | Concrete and base class references are one target word, designate same complete object and do not carry descriptor pointers. |
| P8R-V09 | Multiple instances of a concrete class reference shared immutable metadata; no extra descriptor binding on reference copy. |
| P8R-V10 | Complete acquisition/placement/embedded stride and capacity account for header and alignment; exact size determined by target representation. |
| P8R-V11 | Descriptor established before initialisation and remains concrete throughout base/derived construction, including embedded objects. |
| P8R-V12 | Default overridable getter/setter; independently final accessor has no new virtual contract, final override preserves the inherited contract. |
| P8R-N01 | Missing override on inherited method or accessor contract: reject. |
| P8R-N02 | Override a new final method/accessor: reject. |
| P8R-N03 | Explicit final on a method/accessor of a final class, or on private/static/abstract declaration: reject. |
| P8R-N04 | Removed virtual definition parameter on ordinary method, abstract method, override, getter or setter: reject. |
| P8R-N05 | Native/external/assembly restrictions unchanged; reject otherwise prohibited declarations, including adding final to bypass static-only rules. Where an otherwise eligible incompatible instance declaration exists, reject absent required final. |
| P8R-N06 | Attempt to access or modify hidden class descriptor as an ordinary member: reject (no exposed member). |

Interface-specific conformance follows below. Polymorphic release is resolved in Phase 10; detailed ABI resolved L-011.127–141. These are specification vectors, not executed compiler tests.

### CV-35 — Phase 9 — Interface conformance vectors (L-011.103–118, P9.01–06)

**Specification:** §8.1, §9.1–9.2, §9.7–9.9, §10.7, §11.1–11.4.


These vectors use §0.2 fragment conventions; suitable class methods, constructors, panic handler and storage are assumed unless a case specifies otherwise. Representation fixtures use §9.9 and the initial target ABI (§11.2, §11.6, §14.6–14.7, §14.9); apply §10.7 to any release.

| ID | Case and required behaviour |
|---|---|
| IF-V01 | Declare independent nonempty nominal interfaces and unrelated ordinary/final implementing classes; invoke each class's implementation through the same interface type. |
| IF-V02 | Implement multiple independent interfaces; identical method contracts share one public implementation; both invocations select it. |
| IF-V03 | Derived class inherits participation without repeating `implements`; ordinary override selected through class, base and interface references. |
| IF-V04 | Newly declared interface fulfilled by inherited public instance method; additional interfaces coexist with inherited ones. |
| IF-V05 | Abstract implementer declares every missing contract explicitly abstract; concrete derived class supplies required overrides. |
| IF-V06 | Getter-only/setter-only/paired interface contracts; each eligible operation invokes matching accessor once; extra class accessor not exposed through interface. |
| IF-V07 | Final method/new final-class method implements interface; interface dispatch valid without introducing a new ordinary virtual contract; final override preserves inherited virtual contract. |
| IF-V08 | Implicit assignment, explicit `as`, argument, return, array literal/element conversion from statically compatible class; all preserve address and actual object. |
| IF-V09 | Conditional between unrelated implementing classes with explicit interface context; evaluate only selected branch; same-interface branches infer same type. |
| IF-V10 | Ordinary/voidable interface slots and parameters, fields, returns, properties, arrays and slices; absence direct transfer from compatible voidable class reference; no conversion for absent state. |
| IF-V11 | Presence test then explicit resolution; no flow refinement; absence handler executes only for legitimate absence; fill/forEach and array copies preserve reference states. |
| IF-V12 | Readonly interface slot protects reassignment but permits eligible object mutation; passing copies reference, not slot. |
| IF-V13 | `addr` of ordinary/resolved interface reference equals corresponding complete class-object address; raw numerical comparisons remain permitted. |
| IF-V14 | Capture receiver once before arguments or setter RHS; subsequent slot changes do not redirect call; no implicit getter. |
| IF-V15 | Construction-time interface dispatch selects actual concrete implementation with established descriptor, including embedded objects, when state/lifetime preconditions satisfied. |
| IF-V16 | Devirtualised interface call preserves invocation order, selected implementation, side effects, voidability and cleanup. |
| IF-R01 | Ordinary and voidable interface references use one machine word, same size/alignment, reserved absence representation; no extra table pointer; zero absence encoding on initial targets (.134). |
| IF-R02 | Standalone final implementer has one descriptor binding; extensible/derived implementer has exactly one regardless of interface count. Standalone final nonimplementer remains headerless. |
| IF-R03 | Multiple objects of same concrete class share immutable descriptor; full storage accounting includes header; no per-interface instance allocation. |
| IF-R04 | Interface dispatch executes in O(1) independent of inheritance depth and interface/class/method count, with no runtime search or registration. Tables and index assignment, if used, follow the documented implementation. No fixed dense-table requirement. |
| IF-N01 | Empty interface, interface inheritance, nested declaration, duplicate or merged interface, declaration parameters, bodyless forward declaration or trailing declaration semicolon: reject. |
| IF-N02 | Interface method body, field, constant, constructor, static method, explicit public/private/protected, abstract/override/final/native flags or other ineligible definition parameters: reject. |
| IF-N03 | Structural matching alone; class-to-unimplemented-interface conversion; conversion from base static type lacking target participation despite descendant participation: reject. |
| IF-N04 | Repeated interface in implements list, redundant inherited interface declaration or implementing non-interface name: reject. |
| IF-N05 | Static class, allocator, data type, layout or enum declares interface implementation; direct interface construction or embedding: reject. |
| IF-N06 | Missing declaration even in abstract implementer; concrete class leaves abstract contract unresolved: reject. |
| IF-N07 | Private/protected/static implementation, mismatched name/signature/voidability/qualifier, conflicting same-name interface contracts or explicit interface-specific implementation syntax: reject. |
| IF-N08 | Ordinary field instead of accessor; mismatched accessor type, absence contract, duplicate or invalid pair; inaccessible/missing accessor through interface: reject. |
| IF-N09 | Missing override on inherited class contract; overriding final method to alter interface implementation: reject. |
| IF-N10 | Interface-to-class downcast, cross-cast, runtime type discovery, raw address/reference cast, reference equality/order: reject. |
| IF-N11 | Infer common interface from unrelated conditional branches without context; unresolved absence in conditional; invariant array/slice or callable signature conversion: reject. |
| IF-N12 | Direct interface slot view/writable binding, reference-containing raw mapping, volatile interface array/slice, interface reference in type/layout/const, unresolved voidable receiver or addr: reject. |
| IF-U01 | Semantic read/copy, invocation, presence test, address extraction or conversion of stale/uninitialised interface reference: UB, no mandatory validation. |
| IF-U02 | Captured interface receiver invalidated during argument/RHS evaluation; pending invocation: UB. |
| IF-U03 | Interface call during construction reads not-yet-established state; corrupt descriptor metadata: UB. |
| IF-P01 | Panic in interface invocation is nonreturning; no void handler or automatic cleanup initiated by panic. |

Performance engineering (non-normative): measure direct/class/interface invocation, DTCM versus other metadata placement, descriptor and table image/runtime storage, different interface participation densities and optimisation levels. No speculative cycle-count requirements. Phase 10 vectors follow; Phase 11 vectors follow below; no compiler execution is implied.



### CV-36 — Phase 10 — Polymorphic release conformance vectors (L-011.119–126, P10.01–05)

**Specification:** §9.1, §9.5, §9.8–9.9, §10.5, §10.7–10.8.


These are specification vectors, not executed tests. Assume eligible declarations, live providers and an instrumented allocator recording original acquisition/release arguments unless a case specifies otherwise. Complete size and natural alignment use §9.9 and the initial target representation (§14.6, §14.9); no guessed physical offsets or exact timing are implied. For UB vectors validate classification, not runtime outcomes.

| ID | Case | Required result |
|---|---|---|
| PR-C01 | Independently allocator-backed derived object released through ordinary base reference | ACCEPT. Pass the original base to the original provider. |
| PR-C02 | Release through abstract-class-typed reference designating valid concrete descendant | ACCEPT |
| PR-C03 | Release through implemented interface, including inherited participation | ACCEPT |
| PR-C04 | Release through interface implemented by standalone final class | ACCEPT. The header is required for dispatch and is never read for release. |
| PR-C05 | Eligible ordinary readonly reference slot, parameter, reference field or reference array element | ACCEPT; target is object, not slot |
| PR-C06 | Resolve voidable base/interface reference before release | ACCEPT if resulting allocation eligible |
| PR-C07 | Unresolved voidable base/interface operand | REJECT |
| PR-C08 | Directly established local/persistent object release, including statically established origin after conversion | REJECT under existing origin rules |
| PR-C09 | Direct embedded object field/element release or defer release | REJECT |
| PR-C10 | Explicit alignment on immediate or deferred release | REJECT for every value |
| PR-C11 | Direct metadata access/modification via invented descriptor member or reflection query | REJECT; no new source feature |
| PR-C12 | Use `release this on provider;` or `defer release this on provider;` in the object’s own constructor | REJECT |

| ID | Defined runtime / representation case | Required result |
|---|---|---|
| PR-R01 | Derived complete size differs from base size; release base alias | Pass the complete object address alone to the original provider. |
| PR-R02 | Same concrete class allocated twice and accessed via distinct interface types | Each release passes its own complete allocation address. No descriptor lookup for release. |
| PR-R03 | Header-bearing class without interface participation | Header remains; no interface dispatch contract required, no size/alignment/release fields, no required particular table layout. |
| PR-R04 | Headerless standalone final class without interfaces | No header. Acquisition uses static requirements and release uses the address. |
| PR-R05 | Class with inherited/embedded storage and representation padding | Acquisition includes all padding. Release passes the base alone. |
| PR-R06 | Provider returns stronger alignment than requested. Release through interface | Provider receives exactly the returned base address. |
| PR-R07 | Effectful reference-producing operand and provider expression | Operand evaluated once; capture the original allocation base; evaluate provider once; invoke deallocate once with that address alone, without querying the descriptor or capturing size/alignment |
| PR-R08 | Operand interrupted by normal control transfer | Preserve earlier effects. The interrupted operand supplies no completed release target. Do not evaluate the provider or invoke deallocate for this statement. Continue the original transfer with applicable lexical cleanup. |
| PR-R09 | Provider evaluation interrupted after valid operand capture | No release from interrupted statement; no new implicit cleanup |
| PR-R10 | Register defer release via base/interface; reassign reference and provider slots | Use the captured allocation base and provider alone. |
| PR-R11 | Register defer release then defer ordinary interface cleanup method | Cleanup method before release on normal exit; both ordinary captures preserved |
| PR-R12 | Panic with registered polymorphic release pending | No automatic deferred release |
| PR-R13 | Interrupt deferred capture before registration completes | No registration; previous registrations/effects retained |
| PR-R14 | Release enclosing allocator-backed object with embedded objects and independent reference fields | No child release calls; enclosing and dependent inline lifetimes end, independent allocations remain valid |
| PR-R15 | Release object with mixed ordinary and voidable aliases | All aliases stale; no conversion to absence or slot clearing |
| PR-R16 | Release with known concrete type versus unknown concrete type | Same address-only calling convention and lifetime effects. |
| PR-R17 | Increase inheritance depth, participating interfaces or method count | Address selection remains O(1) without descriptor access. Allocator algorithm unrestricted. |
| PR-R18 | Cortex-M7 descriptor storage accounting | No size or alignment words. Each required object binding remains four bytes. |

| ID | UB classification case (not execution tests) | Required classification |
|---|---|---|
| PR-U01 | Indirect release of local, persistent or embedded object through base/interface alias where origin not statically established | UB |
| PR-U02 | Wrong allocator identity or expired provider/backing storage | UB |
| PR-U03 | Direct deallocation of an interior address of a live allocation | UB even if correctly aligned |
| PR-U04 | Evaluate stale class/interface alias or repeat release | UB; not absence |
| PR-U05 | Release target after deferred registration but before deferred release executes | UB on later release; no cancellation |
| PR-U06 | Deferred captured provider dies before invocation | UB |
| PR-U07 | Uninitialised reference evaluated for release | UB |
| PR-U08 | Indirect invalidation before constructor completes, or corrupted required descriptor metadata | UB |

Non-normative performance review. Measure descriptor placement, dispatch storage, release captures and allocator bookkeeping separately. No fixed cycle count or allocator complexity threshold is implied.


### CV-37 — Phase 11 — Physical representation and native ABI conformance vectors (L-011.127–141, P11.01–41)

**Specification:** §4.8–4.9, §8.1, §9.5–9.9, §10.2–10.7, §11.1–11.2, §11.4, §11.6, §14.6–14.7, §14.9.


These are proposed conformance tests derived from accepted clauses, not compiler execution results. Target-specific numeric examples assume the stated primitive/pointer sizes and alignments; §14.6, §14.9 defines the initial profile. UB cases classify precondition violations, not required runtime outcomes.

| ID | Case | Required result |
|---|---|---|
| ABI-L01 | Headerless final class with boolean, f32, f32, boolean fields (1/4-byte natural alignments) | Offsets 0,4,8,12; size 16, alignment 4; no field reordering in V1 |
| ABI-L02 | Header-bearing base with one boolean; derived adds one boolean; Cortex-M7 | Header at 0, base field at 4, derived at 8; base size 8, derived size 12; no tail padding reuse |
| ABI-L03 | Concrete descendants at multiple depths | Single descriptor binding at offset zero; inherited field offsets unchanged; reference upcasts unchanged |
| ABI-L04 | Standalone final implementing an interface versus standalone final not implementing any | First has one header, second none; static class has no instance |
| ABI-L05 | Headerless empty final class, two independently live instances | Positive size (minimum one byte), distinct storage and identities |
| ABI-L06 | Empty concrete extensible class and empty descendant on Cortex-M7 | Header-bearing minimum four bytes; no duplicate inherited header |
| ABI-L07 | Class with 20-byte four-aligned object on Cortex-M7 | SIZE=4, ALIGNMENT=4, OBJECT_SIZE=20, OBJECT_ALIGNMENT=4; all compile-time usize |
| ABI-L08 | Array<Timer>[16] for L07 | SIZE=64; element stride four, not 20 |
| ABI-L09 | Abstract class and interface reference queries | SIZE/ALIGNMENT available; OBJECT_SIZE/OBJECT_ALIGNMENT rejected |
| ABI-L10 | Static class or static allocator representation query | Reject all four queries |
| ABI-L11 | Instance runtime OBJECT_SIZE or descriptor access | Reject; no runtime reflection |
| ABI-L12 | Embedded array of eight objects of complete size 16/alignment 4 | LENGTH=8, SIZE=128, ALIGNMENT=4; no separate reference slots |
| ABI-L13 | Embedded array queries before construction through valid accessible receiver | Compile-time properties; no element read |
| ABI-L14 | Embedded polymorphic object | Own header at its start, no parent pointer, full inline size counted |
| ABI-L15 | Independent construction of a class with a naturally aligned embedded reservation | Use natural object alignment. No change to the stored reference or object query results. |
| ABI-L16 | Stronger embedded placement alignment | Enclosing complete alignment and padding account for requirement |
| ABI-D01 | Inspect required concrete descriptors on Cortex-M7 | One pointer-sized header at offset 0, shared immutable dispatch-only descriptors in identifiable sections, no size/alignment/release fields. Conditional implementation probe only: if using the informative bidirectional anchor, class slot offsets −4, −8, −12 and interface index offsets +0, +4. Other documented O(1) layouts accepted. |
| ABI-D02 | Unrelated class descriptors with unequal class virtual method counts; shared interface contract | Correct interface selection on both, O(1). If a dense anchor layout is selected, check that interface offsets are consistent relative to anchors; otherwise verify the documented layout. |
| ABI-D03 | Header-bearing class without interfaces | Retain required header and correct virtual dispatch. No required dense interface region or fixed descriptor offsets; omit size, alignment and release fields. |
| ABI-D03a | Header required with no virtual methods or interfaces | Preserve the binding and object layout. No dispatch entry needed; descriptor layout is implementation-defined without size/alignment/release fields. |
| ABI-D03b | Standalone final class implementing an interface | One header and correct O(1) interface dispatch; no class virtual contract required. Descriptor offsets and interface selection mechanism are implementation-defined. |
| ABI-D04 | Abstract class without materialised instance | No required independent runtime descriptor; compiler retains layout and contracts |
| ABI-D05 | Override and final override; add new eligible virtual method | Preserve inherited virtual contract, select actual override and final override via base reference, and dispatch new virtual contract correctly. No prescribed physical slot append or offset rule. |
| ABI-D06 | Private/static/new final method or getter/setter | Direct selection for non-virtual declarations; eligible virtual accessors obey independent contracts. Physical table entries are not prescribed. |
| ABI-D07 | Same interface used from separate linked components | Compatible representations, dispatch metadata, indices/slots where used, and callable contracts; no runtime registration. Reject incompatible linked components; no required application-wide index scheme. |
| ABI-D08 | Class does not implement an interface | Invalid conversion/invocation rejected by ordinary interface eligibility. Valid calls never select an unimplemented contract. No prescribed empty pointer or dense entry. |
| ABI-D09 | Direct class/interface/release lowering | With unknown concrete receiver at call site verify O(1) class/interface selection, correct implementation and required effects; permit proven direct selection or eligible inlining. Verify complete-address release without consulting dispatch metadata for release. Exact physical layout and instruction counts are not normative. |
| ABI-D10 | Identical interface dispatch metadata | Sharing among otherwise compatible descriptors permitted, not required. Each concrete descriptor remains shared and immutable; preserve semantics. |
| ABI-D11 | Incompatible linked target representations, object/descriptor/slot or callable ABI | Reject incompatible combination; no silent mixing. No cross-version or incompatible build configuration compatibility guarantee. |
| ABI-R01 | Class/interface/instance allocator reference on Cortex-M7; optional future x64 comparison | One native pointer with native alignment: four bytes on the initial profile. The eight-byte x64 example is conditional on a future profile establishing it; no x64 V1 backend required. |
| ABI-R02 | Present voidable versus ordinary reference | Same stored representation and size/alignment; absence all-zero on the initial target |
| ABI-R03 | Successful raw allocation returning address zero versus failure | Distinct completion states; zero raw address is valid where otherwise eligible |
| ABI-R04 | Statically established class/allocator object at address zero | Reject on zero-absence targets |
| ABI-R05 | Dynamically establish object at address zero | UB; no required check or implicit allocation failure |
| ABI-R06 | Uninitialised slot happens to contain zero; stale reference after release | Neither is absence; semantic evaluation UB |
| ABI-R07 | Volatile class/interface/instance allocator reference slot, including voidable | Eligible; preserve each observable load/store and existing absence handling |
| ABI-R08 | Capture volatile receiver once then call twice versus two evaluated receiver reads | One versus two volatile slot reads; no propagated object volatility |
| ABI-R09 | Readonly volatile reference slot | Eligible; readonly rules still prevent unauthorised assignment |
| ABI-R10 | Volatile reference array/slice, raw reference-slot binding, volatile callable slot | Reject under existing restrictions |
| ABI-R11 | new into raw existing storage; raw address as class/interface/allocator | Reject V1; placement construction deferred |
| ABI-A01 | Compatible direct/class/interface method invocation | Complete receiver address; compatible internal callable ABI; static method has no receiver |
| ABI-A02 | Large value parameter lowered via hidden pointer | Preserve independent-value semantics and immutable parameter rules; no mandatory heap |
| ABI-A03 | Voidable reference return and voidable u32/address return | Reference may encode absence directly; nonreference completion preserves all payloads |
| ABI-A04 | Instance allocator with three 4-byte naturally aligned fields | Size 12, alignment 4, headerless; reference size 4 on Cortex-M7 |
| ABI-A05 | Instance allocator reference/object representation queries | Same distinction and compile-time types as concrete class |
| ABI-A06 | Dedicated allocator inheritance/interface implementation | Reject V1; same-type instance selection uses statically selected calls |
| ABI-A07 | Eligible scalar native call and address-based composite interop | Conform to selected target ABI; no automatic marshalling |
| ABI-A08 | Boolean/char/reference/aggregate/slice/binding/voidable native signature | Reject under L-006.17 |
| ABI-A09 | Raw assembly method | No generated prologue/epilogue/implicit return/cleanup; native ABI; no inlining |
| ABI-A10 | Descriptors placed by linker in DTCM or read-only memory | Identifiable sections; platform initialises metadata before use; logically immutable |
| ABI-A11 | Platform startup and target configuration | Initialised required storage/metadata before entry; documented target properties; no automatic construction/registration |
| ABI-A12 | Ordinary OOP program with no opt-in runtime features | No mandatory GC, RC, runtime tables, reflection or universal heap; native helpers permitted |

Non-normative implementation review: verify object sizes, offsets, padding, relocation and documented dispatch table addressing with LLVM IR and generated native code; inspect linker maps and startup data copies, validate native ABI and measure dispatch/release on Cortex-M7. No fixed cycle count, compiler execution or hardware validation is implied.

### CV-38 — Phase 12 — Integration conformance vectors (L-011.142–158, .153R)

**Specification:** §8.1, §9.3–9.9, §10.1–10.8, §11.1–11.4, §11.5.1–11.5.2, §11.6, §14.6–14.10.


These are informative, unexecuted specification vectors. All examples assume eligible declarations and valid objects/storage except where rejection or UB is explicitly identified. Apply the normative clauses if a vector is ambiguous. Existing vectors retain their requirements as amended by Phase 12.

#### CV-39 — Positive and defined runtime

**Specification:** §8.1, §9.3–9.9, §10.1–10.8, §11.1–11.4, §11.5.1–11.5.2.


| ID | Scenario | Required result |
|---|---|---|
| INT-V01 | Concrete final root without explicit constructor | Implicit public parameterless constructor, ordinary initialisation |
| INT-V02 | Embedded concrete derived object implementing multiple interfaces | Complete inline representation and independent identity; thin conversions and dispatch |
| INT-V03 | Inherited final method fulfils newly implemented interface | Select matching implementation; no new ordinary class virtual contract required |
| INT-V04 | Independent interfaces require complementary compatible accessors | One ordinary property fulfils both contracts |
| INT-V05 | Abstract getter/setter implemented at distinct inheritance levels | Concrete class fulfils both contracts |
| INT-V06 | Base constructor invokes actual-class implementation through eligible interface conversion | Actual-class implementation selected before derived initialisation |
| INT-V07 | Virtual call writes mutable derived field before its declaration initialiser | Later initialiser executes normally |
| INT-V08 | Base constructor defers eligible virtual call | Executes on normal base constructor exit before derived initialisation |
| INT-V09 | Capture volatile interface reference once; invoke two methods | One volatile slot read |
| INT-V10 | Voidable class-to-interface transfer into eligible array element | Present conversion preserves object identity; absence preserved |
| INT-V11 | Interface getter returns reference read from readonly slot | Object mutation permitted; slot protection retained |
| INT-V12 | Release base reference to object with over-aligned embedded storage | Acquire with complete natural alignment. Pass only the allocation address at release. |
| INT-V13 | Defer interface release then reassign provider and reference slots | Use the captured address and provider. |
| INT-V14 | Strongly aligned embedded array of natural size-4 elements | Base alignment strengthened; stride four; enclosing layout adjusted |
| INT-V15 | Allocator-backed construction of instance allocator | Existing destination-first acquisition and failure semantics |
| INT-V16 | Grouped provider handler and outer acquisition handler | Inner resolves provider absence. Outer handles acquisition failure only |
| INT-V17 | Static callable reference with interface parameter/result | Exact signature; ordinary interface dispatch preserved |
| INT-V18 | Valid raw address-zero allocation | Successful address zero distinct from failure |
| INT-V19 | Instance allocator ordinary/voidable slots, parameters, arrays and slices | Thin reference/state copies; ordinary element and presence rules |
| INT-V20 | Individually volatile allocator slot and captured provider | Preserve volatile access count; no propagated volatility |
| INT-V21 | Resolve voidable allocator before provider selection | Valid captured provider; absence separately handled |
| INT-V22 | Release independently allocated allocator instance | Pass the complete allocator object address to its original provider. |
| INT-V23 | Persistent `new[section:".devices"]` at a supported site | Retain section placement and natural alignment. |
| INT-V24 | Direct `deallocate` and language-managed release | Same lifetime consequences. Each invocation receives one explicit address. |
| INT-V25 | Incomplete acquisition abandoned normally | Invoke `deallocate` once on the captured provider with the acquired address after relevant inner defers. |
| INT-V26 | Final class or instance allocator with aligned raw reservation and ordinary field | Reservation capacity/alignment, padding and complete natural size accounted for |
| INT-V27 | Recursive reference array in Node | Finite representation independent of Node complete size |

#### CV-40 — Mandatory rejection

**Specification:** §8.1, §9.3–9.9, §10.1–10.8, §11.1–11.4, §11.5.2.


| ID | Scenario |
|---|---|
| INT-N01 | Embedded class object inside allocator |
| INT-N02 | Embedded allocator instance inside class or allocator |
| INT-N03 | Cyclic object-size dependency through array extent |
| INT-N04 | Indirect cyclic representation dependency through constants |
| INT-N05 | Any reserved representation member name in class/interface/allocator, even unsupported query category |
| INT-N06 | Derived class relies on implicit constructor |
| INT-N07 | Missing required outermost embedded-array construction statement |
| INT-N08 | Override differs only in nested reference element voidability |
| INT-N09 | Interface getter matched by ordinary field |
| INT-N10 | Interface or allocator receiver/reference in native signature |
| INT-N11 | Direct release of converted embedded object reference |
| INT-N12 | Use `new[alignment:32]` or `release[alignment:32]`, including deferred release |
| INT-N12a | Declare only the former three-argument `deallocate` in an allocator |
| INT-N12b | Call the one-argument allocator contract with extra size and alignment arguments |
| INT-N13 | Failable acquisition handler yields incompatible reference |
| INT-N14 | Direct derived receiver access through pre-super argument handler |
| INT-N15 | Declare allocator contract method named `release` rather than `deallocate`; reserved keyword misuse |
| INT-N16 | Direct source access/mutation of hidden descriptor |
| INT-N17 | Unrelated allocator nominal types assigned or converted; allocator implements interface |
| INT-N18 | Direct release of parenthesised local construction or transparent eligible conversion thereof |
| INT-N19 | Missing provider absence resolution where provider is voidable |
| INT-N20 | Volatile allocator-reference array/slice; raw mapping of allocator reference slots or arrays |

#### CV-41 — UB classification (not execution tests)

**Specification:** §9.4–9.9, §10.2, §10.5–10.8, §11.4, §11.5.1–11.5.2, §11.6.


| ID | Scenario |
|---|---|
| INT-U01 | Interface call during base construction reads uninitialised derived field |
| INT-U02 | Deferred base-constructor virtual call accesses unestablished embedded child indirectly |
| INT-U03 | Embedded object released through escaped interface alias |
| INT-U04 | Headerless parent and child share numerical address; child alias incorrectly used for independent release |
| INT-U05 | Consume allocation reference after its required allocator/backing dependency expires |
| INT-U06 | Release through an interface alias after its allocation was invalidated by a pool reset |
| INT-U07 | Captured interface setter receiver invalidated during RHS evaluation |
| INT-U08 | Presence test of stale volatile voidable reference |
| INT-U09 | Captured embedded-array constructor argument invalidated between element constructions |
| INT-U10 | Consume old embedded interface reference after persistent enclosing replacement |
| INT-U11 | Indirect local/persistent origin released through reference slot |
| INT-U12 | Direct `deallocate` call violates original allocation contract |

#### CV-42 — Validation responsibilities (L-011.156)

**Specification:** §0.2, §11.2, §11.6, §14.6–14.10.


| Category | Required scope / review |
|---|---|
| Language conformance | Positive/rejection/defined runtime and UB classifications; observable evaluation, dispatch, lifetime, representation properties and completion |
| Compiler implementation verification | Typed lowering, documented dispatch metadata layout and selection, optimisation, absence encoding and captures; inspect generated IR/native code |
| Target/native ABI verification | Object layout, alignment, native calling convention, relocations, sections and startup initialisation under selected L-018 configuration |
| Hardware/performance validation | Measure Cortex-M7 latency, memory placement, code size, stack use and representative Raenix/Musique workloads; no speculative cycle thresholds |

No compiler or hardware validation has been executed. UB cases do not impose a diagnostic, panic or runtime outcome. See §11.2, §11.6, §14.6–14.10 for the initial target and verification.

## CV-43 — L-012 — Compile-time aspect conformance vectors (revision 0.44)

**Specification:** §8.1, §11.1–11.4, §11.5.1–11.5.2, §11.6, §12.1.1–12.1.3, §13.1–13.3.


These are informative test designs, not executed tests. Use ordinary accessible fixture methods that append event IDs to a preallocated trace buffer, deterministic state values and test panic instrumentation where appropriate. Each scenario is independent. Validate observable results and rejection independently of optimisation; exact machine code, cycle counts, ABI-specific register choice and physical state allocation are not prescribed.

### CV-44 — Positive and normal runtime vectors

**Specification:** §8.1, §8.3, §10.7, §11.1–11.4, §11.5.1–11.5.2, §12.1.1–12.1.3, §13.1–13.3.


| ID | Basis | Scenario and expected result |
|---|---|---|
| ASP-V01 | .2, .9–10, .19b | Parameterless declaration with/without `()`, entry-only hook; both valid and run entry once before body. |
| ASP-V02 | .9–10 | Exit-only hook; body then exit. |
| ASP-V03 | .9c, .10 | Both stateless hooks, declare exit before entry; runtime entry, body, exit. |
| ASP-V04 | .11–13, .15–16 | Yield `u32` 17; target changes fixture; exit observes 17; no target-local access. |
| ASP-V05 | .11–12, .45a | Yield nominal composite with two distinct values and nested eligible layout/array; exit receives ordinary independent value with required layout padding preserved. |
| ASP-V06 | .13a, .17 | Entry yields a value then runs a defer changing original data source; exit receives pre-cleanup captured value. |
| ASP-V07 | .13d, .39b | In separate entry hooks use nested value-producing void and failed handlers before state yield. The inner yield supplies its handler and the outer yield completes the hook. |
| ASP-V08 | .15, .22 | Reuse a local name in before, after and target; no collisions; immutable configuration and captured state remain distinct. |
| ASP-V09 | .16, .44 | Nested/recursive calls yield distinct prior interrupt states; inner restores captured inner state, outer restores captured outer state. |
| ASP-V10 | .17, .28, .37 | Entry A yields, A entry defer, entry B, body, method defers, B exit and B exit defer, A exit and A exit defer; deliver result only afterward. |
| ASP-V11 | .18–22 | Same aspect applied to two implementations with different constants; record correct independent values; signature unchanged. |
| ASP-V12 | .20–21 | Eligible enum, composite, fixed array and string arguments; preserve ordinary constant data semantics. |
| ASP-V13 | .21d, .5c | Application uses eligible class-private constant; aspect resolves own library names in declaration context; receives only value. |
| ASP-V14 | .23–24 | Configuration 2 and 4 determines `Array<u32>[N]` state contract; each application receives its own concrete array. |
| ASP-V15 | .25 | Boolean false configuration skips logging branch; validate source normally; no required physical dead-code elimination. |
| ASP-V16 | .26 | Bare name, empty parentheses, singleton list and empty list; eligible forms accepted; empty list performs no hooks. |
| ASP-V17 | .28d | Permute independent definition parameters; preserve aspect-list ordering and observable trace. |
| ASP-V18 | .29b, .37 | Voidable return of a value and legitimate absence; exit hooks run for both before caller handler. |
| ASP-V19 | .29d | Apply aspect only to getter, then read/write property; getter executes hooks, setter does not. |
| ASP-V20 | .30 | Dispatch base/inherited method, uninstrumented override and explicit super call; aspects execute only for selected implementations. |
| ASP-V21 | .30d | Interface dispatch to explicitly instrumented implementation; same behaviour as ordinary invocation, unchanged reference representation. |
| ASP-V22 | .33b, .34 | Native export entered from Vyr and native caller; identical hook trace; callable reference invocation also executes composed implementation. |
| ASP-V23 | .33d | Eligible `void` and `i32` entry methods; hooks run within source entry; native adapter maps void to zero after cleanup. |
| ASP-V24 | .35 | Argument expression records event before implementation entry; exit runs before caller-side handler or consumption. |
| ASP-V25 | .37b | Return captures scalar, method defer and exit modify source; delivered result is original captured scalar. |
| ASP-V26 | .37 | Early return and normal void fallthrough each run applicable exit hooks once. |
| ASP-V27 | .40a | Hook references constant textually after hook; initializer uses earlier eligible constant; accepted. |
| ASP-V28 | .43 | Direct allocator invocation, language acquisition with successful address zero or AllocationError, release, deferred release and normal incomplete-acquisition cleanup; selected allocator hooks execute for each actual invocation; original contract unchanged. |
| ASP-V29 | .43c | Register deferred call to instrumented method; registration captures operands without running its hooks; invocation on scope exit runs entry/body/exit. |
| ASP-V30 | .44 | Hook calls another method with same aspect via a terminating conditional; no suppression across invocations. |
| ASP-V31 | .7c, .34b, .47 | Compare event sequence and captured values across supported optimisation levels, including eligible inline/noinline and devirtualised invocation. |
| ASP-V32 | .14c, .41 | Hook uses ordinary local storage and explicit eligible allocator-backed acquisition/release; ordinary calls to a persistent counter API are legal. |
| ASP-V33 | .4, .24 | Forward reference to module-level aspect; independently valid unused aspect declaration accepted; distinct identically defined aspects may both apply. |

### CV-45 — Mandatory rejection vectors

**Specification:** §8.1, §10.1–10.8, §11.1–11.4, §11.5.2, §12.1.1–12.1.3, §13.1–13.3.


| ID | Basis | Scenario (compilation error) |
|---|---|---|
| ASP-N01 | .2–4 | Nested/local aspect, terminating semicolon, duplicate declaration name or aspect-scoped runtime field/helper method. |
| ASP-N02 | .6 | Instantiate an aspect; use as a type/value/provider, address it, inherit, implement an interface or directly invoke/capture hook. |
| ASP-N03 | .9 | Empty/constant-only aspect; duplicate before or after. |
| ASP-N04 | .10, .36 | Shorthand hook block, missing explicit exit `: void`, entry parameters, exit nonvoid return, bodyless hook, generic/definition/accessibility modifiers. |
| ASP-N05 | .11 | Stateful entry with missing/stateless exit; state parameter without stateful entry; multiple state parameters. |
| ASP-N06 | .11c | Different state signatures, including nominally distinct data types with identical shape or mismatched array extent/string capacity. |
| ASP-N07 | .12 | Yield class/interface/allocator or callable reference, qualified slice or storage binding; recursively reference-containing array; `never` state. |
| ASP-N08 | .13 | Stateful entry with normal fallthrough, no reachable state yield, wrong yield type or implicit typed numeric conversion. |
| ASP-N09 | .13d, .14, .39 | State yield in stateless entry/exit; return targeting hook; yield escaping restricted forEach; transfer targeting original method. |
| ASP-N10 | .5, .15 | Access target receiver, parameters, locals, result or target-specific private privilege; target accesses hook-local or yielded binding. |
| ASP-N11 | .15b–c | Reassign receiving parameter or shadow aspect parameter/constant. |
| ASP-N12 | .19–21 | Runtime configuration expression, invalid literal, wrong type/count, inferred/default/variadic parameter or named argument. |
| ASP-N13 | .20 | Relocatable address, callable reference, class reference, slice or volatile-containing constant supplied as configuration. |
| ASP-N14 | .22 | Assign, address or bind configuration parameter; access internal aspect constant externally. |
| ASP-N15 | .23–24, .40c | Config-dependent zero extent or mismatched concrete state type, even in unused or unreachable method. |
| ASP-N16 | .24a | Unused aspect with independently invalid hook or constant. |
| ASP-N17 | .25–26 | Conditional aspect-specific syntax, plural parameter, nested list, trailing comma, repeated parameter or runtime array of aspects. |
| ASP-N18 | .27 | Repeated resolved aspect declaration in one list, including different argument values or bare/parenthesised forms. |
| ASP-N19 | .29c | Any aspect on a `never` method, including entry-only or never-returning entry. |
| ASP-N20 | .30e, .31 | Aspect on abstract method, interface contract or constructor. |
| ASP-N21 | .33 | Aspect on extern declaration, raw assembly method or panic handler. |
| ASP-N22 | .39a | Invalid target return coverage remains invalid despite non-returning aspect; invalid hook remains invalid despite target noncompletion. |
| ASP-N23 | .40a–b | Constant initializer depends on later constant; configuration parameter type depends on another parameter. |
| ASP-N24 | .41 | Direct persistent reservation in a hook via `Memory.static` or equivalent. |
| ASP-N25 | .42 | Empty aspect list on an otherwise ineligible declaration. |
| ASP-N26 | .44b | Recursive composed method with `inline`, including recursion introduced by hook call. |

### CV-46 — Panic, non-returning execution and responsibility vectors

**Specification:** §11.6, §12.1.3, §14.1, §14.4, §14.10.


| ID | Basis | Scenario and expected result |
|---|---|---|
| ASP-F01 | .35 | Argument preparation panics; no hooks for pending invocation. |
| ASP-F02 | .38a | Second entry panics; first entry effects remain; body and all pending exits/defers not automatically executed. |
| ASP-F03 | .38b | Method panics with pending cleanup; no automatic exit hooks or defers. |
| ASP-F04 | .38b | Method never completes despite ordinary declared result; no exit hooks merely because execution does not return. |
| ASP-F05 | .38c | Inner exit panics or never completes; outer exit does not run, captured result not delivered. |
| ASP-F06 | .17, .38 | Entry, method or exit defer panics; no pending cleanup initiated by panic. |
| ASP-F07 | .33e, .38 | Panic handler explicitly calls an aspect-bearing method; new invocation follows normal rules, no original pending cleanup resumed. |
| ASP-U01 | .45b | Raw address yielded from hook-local storage is subsequently used to access expired storage; ordinary UB classification, no mandatory diagnostic or runtime outcome. |
| ASP-U02 | .37b–c | Exit hook invalidates reference captured by target result; subsequent source-level stale consumption is UB, not absence or implicit lifetime extension. |

Platform/library validation is separate: verify interrupt mask preservation, nesting and concurrent correctness, memory effects, stack and latency on the selected target. An aspect alone is not an interrupt-safety, atomicity, ordering barrier or timing guarantee. Evaluation follows Chapter 13; target details are in §8.10, §11.2, §11.6, §14.3.3, §14.4–14.10. No compiler or target execution tests have been performed.

## CV-47 — L-013 — Concrete declaration boundary (revision 0.46)

**Specification:** §1.2, §2.3, §2.5, §4.1, §6.1.1–6.1.3, §9.8, §11.1, §11.3.


These specification vectors assume otherwise eligible declarations and contexts. They cover V1 acceptance and rejection only; user-defined generics are excluded from V1, not permanently excluded from future Vyr revisions (§1.2, Appendix C).

| ID | Case | Required result |
|---|---|---|
| GEX-01 | Declare `class Queue<T>`, `type Pair<A, B>` or `interface Readable<T>` | REJECT each type parameter list |
| GEX-02 | Declare `class Queue[Capacity]`, `layout Packet[N]` or `allocator Pool[Count: usize]` | REJECT each user-defined extent or value parameter list |
| GEX-03 | Declare a method with `function read<T>()` or an aspect with type parameters | REJECT even when unused |
| GEX-04 | Use `Queue<u32>[32]` or `Queue[32]` as a type where `Queue` is a declared ordinary class | REJECT both applications |
| GEX-05 | Declare `const Capacity: usize = 32;` then `var data: Array<u32>[Capacity] = uninitialized;` | ACCEPT. Native extent and representation rules apply |
| GEX-06 | Pass an eligible array as `view Slice<u32>` with explicit `view`, or index the initialised array with `data[0]` | ACCEPT under §6.1.1–6.1.3 and §6.1.3, §6.2.3, §7.8, §11.1 |
| GEX-07 | Declare `String[64]` with a valid initialiser or reserve `Storage[1024]` without one | ACCEPT under §6.2 and §10.3 |
| GEX-08 | Use an eligible integer aspect configuration parameter as a local native array extent | ACCEPT when the established extent and representation are valid under §6.1.1 and §12.1.2 |
| GEX-09 | Assign a class reference to an interface solely because all method signatures match, with no explicit or inherited implementation | REJECT under §9.8 |

## CV-48 — L-014 — Signals and subscriptions (revision 0.47)

**Specification:** §8.1, §9.2–9.3, §11.1–11.2, §11.5.1–11.5.2, §12.2.1–12.2.3.


Each case is independent. A, B and C denote compatible handlers on live receivers unless a case explicitly varies lifetime. Observe order with a log. Use fresh lists of sufficient capacity unless otherwise specified. UB cases classify invalid programs and require no particular execution result.

| Case | Setup or action | Expected result |
|---|---|---|
| SIG-01 | Declare two instances with one signal each and a static signal. Add to only the first instance. | Counts 1 and 0. The static list is independent and shared. All counts start at zero. |
| SIG-02 | Use a positive constant usize expression. Separately omit capacity, repeat it, give zero or use a runtime variable. | Accept the first. Reject each other declaration. |
| SIG-03 | Write a return annotation, default argument, signal body or interface signal. Attempt to copy a signal. | Reject each. |
| SIG-04 | Subscribe with renamed parameters. Vary arity, nominal type, qualification, voidability or result. | Names alone may differ. Reject each signature mismatch. |
| SIG-05 | Emit with an eligible derived object for a base parameter. Bind a handler requiring the derived type. | Accept emission. Reject the narrower subscriber. |
| SIG-06 | Bind a static method, a live indexed receiver, a directly constructed receiver or a resolved interface receiver. Pass a stored static callable to add. Store an instance method as a variable or use an unresolved voidable receiver. | Accept the four eligible bindings. Reject all three invalid uses. |
| SIG-07 | Bind A through a variable, redirect the variable to B and emit. Query through an interface alias of A and remove through a base alias selecting the same implementation. | Only A runs. Query returns true and removal succeeds. A distinct receiver or distinct implementation does not match. |
| SIG-08 | Fill four slots with A, B, A, C. Add B again, remove A once and emit. | Fifth add reports CapacityExceeded(4). Removal succeeds. Order A, B, C. Count 3 and capacity 4. |
| SIG-09 | Register A, B, A, C. Remove all A twice, then remove A once. Clear twice as publisher. | Results 2, 0, then SubscriptionNotFound(). Survivors B, C before clear. Final count zero. |
| SIG-10 | Emit an effectful argument with zero, one and two subscribers. Mutate the source value in the first handler. | One evaluation per emission. Each handler receives the original value copy. |
| SIG-11 | First subscriber changes a shared object and writable storage. Second observes them. Try writing through a view. | Changes are visible. Reject the view write. |
| SIG-12 · AUD-07.082 | Register A then B. A emits recursively once on the outer call, then records a marker immediately after the nested emit. | A outer, A inner, B inner, marker, B outer. Mutation at the marker still panics. |
| SIG-13 | Independently try add on a full active list, remove or removeAll for a missing entry, and publisher clear during dispatch. | Each panics after operand evaluation. Inspection and mutation of a distinct inactive signal remain valid. |
| SIG-14 | Evaluate an effectful receiver for an unsuccessful add or removal and for capacity access. Use runtime capacity access in a required constant context. | Each runtime receiver runs once. Reject the constant use. |
| SIG-15 | Reach an implementation tracking limit in a controlled fixture with enough stack. | Panic before the next nested delivery. No silent wrap. |
| SIG-16 | Access an inherited public signal via derived and base aliases. Try emitting or clearing directly from the derived class or another instance. | Shared list. Reject the unauthorised operations, hiding, override and overload. |
| SIG-17 | Subscribe during construction. Emit in explicit teardown before release, then end publisher lifetime. | Permitted with live state. No implicit delivery, receiver release or required clear on expiry. |
| SIG-18 · AUD-07.081 | After receiver expiry separately test count, clear, identity search with an earlier match and delivery to the expired receiver. Also end publisher lifetime during dispatch or race conflicting accesses. | Count and inactive clear do not inspect identities. Search, stale delivery, publisher expiry during dispatch and the race are UB. |
| SIG-19 | Bind an aspect-composed override. Query identity and then emit. | Neither registration nor query invokes hooks. Delivery executes the selected composed method in the emitter context. |
| SIG-20 | Ignore a contains result as a standalone statement, explicitly discard it, directly defer a signal operation or require compile-time registration. | Only the explicit discard is valid. |

## CV-49 — L-015 — Recoverable failures (revision 0.48)

**Specification:** §8.1, §10.2, §10.5–10.7, §11.1–11.4, §11.5.1–11.5.2, §11.6, §12.1.3, §12.2.2, §13.1.


These are specification vectors for future compiler tests. Use independent fixtures with otherwise valid declarations. Observe cleanup and evaluation order through an event log. Preserve observable results at every optimisation level. UB cases establish no required output.

| Case | Decisions | Exercise | Expected result |
|---|---|---|---|
| ERR-01 | .1–10 | Invoke a voidable, failable lookup with a match, a completed search without a match, then a failed search. | Deliver only the value, only the void handler, then only the failure handler. |
| ERR-02 | .9–12 | Declare two error types in a failure list, duplicate the parameter, omit its type or propagate implicitly. | Reject each. |
| ERR-03 | .11–16 | Handle with an immutable named binding, then with no binding. Reverse the sibling handlers or assign to the binding. | Accept both binding forms. Reject reversal and assignment. |
| ERR-04 | .16–18 | Discard a failable result without handling, then with an empty failed block. Require a result from that empty block. | Reject, accept, reject respectively. |
| ERR-05 | .17–19 | Yield a compatible fallback for each sibling outcome. Try yielding a value from an ordinary void call handler. | Continue with the selected fallback only. Reject the void-call yield. |
| ERR-06 | .19–20 | Propagate a caller-domain error inside the absence handler. Attach a sibling failure handler to the original call. | Sibling handler never intercepts the propagated error. |
| ERR-07 | .20–23 | Return an error as ordinary data, fail with the same constructed error, then fail with the bare identifier or a different error type. | Success, failure, reject, reject. |
| ERR-08 | .24–27 | Declare A, B = 100, C, D = 200, E. | Codes 0, 100, 101, 200, 201. Zero is an ordinary identifier. |
| ERR-09 | .26–27 | Repeat a number explicitly, collide via automatic numbering or increment the maximum u32 code. | Reject each at compile time. |
| ERR-10 | .28–29 | Convert a sparse gap to an ID as a known constant and as a runtime input without a prior validity test. Test canCast on that gap. | Compilation error, runtime panic, false. |
| ERR-11 | .29–30 | Compare E.A() with E(id, 0) for id equal to E.A. Vary the data alone. Invoke id as a function. | Equal, unequal, reject invocation. |
| ERR-12 | .31–35 | Store absence in a voidable error slot and then store a constant error with zero ID and zero data. | Absence and the present error remain distinguishable. No implicit default. |
| ERR-13 | .33–34 | Declare no identifiers, use ID, id or data, then declare only Default. | Reject the empty and reserved cases. Accept Default with ordinary code zero. |
| ERR-14 | .36–38 | Put an error in an array and ordinary composite. Put its ID then the complete error in a layout. Compare IDs across types or with a relational operator. | Accept ordinary storage and layout ID. Reject full layout error and both comparisons. |
| ERR-15 | .39–43 | Capture an error, run nested defers, execute two applicable exit hooks, then handle in the caller. | Original payload survives. Inner then outer cleanup, reverse hook order, then handler. Panic bypasses pending cleanup. |
| ERR-16 | .40–44 | Directly defer a failable call, propagate from a hook or register a failable subscriber. Repeat through eligible non-failable wrappers with local handling. | Reject all three direct cases. Accept wrappers. |
| ERR-17 | .45–46 | Add to a full capacity-four signal and remove a missing subscriber. Repeat during active dispatch. | CapacityExceeded with data 4 and SubscriptionNotFound with data 0. No mutation. Both active cases panic. |
| ERR-18 | .45–46 | Use add as a boolean, discard remove without handling or clear a list as its owner. | Reject both old API uses. Clear succeeds. |
| ERR-19 | .47–49 | Fail allocation for insufficient memory, unsupported valid alignment and excessive size. | Report requested bytes, alignment and bytes respectively. Do not evaluate pending initialisers. |
| ERR-20 | .47–50 | Resolve absent provider separately, then fail a valid request with RegionUnavailable. Contrast a successful raw allocation at address zero. | Distinct absence, failure and successful address outcomes. Valid release is non-failable. |
| ERR-21 | .51–58 | Add failability to a constructor, accessor, never method, native boundary, entry point or panic handler. | Reject each. |
| ERR-22 | .53–55 | Match an override, interface implementation and callable reference exactly, then remove failability or change error type. | Accept exact matches, including implementations with no executed failure. Reject mismatches. |
| ERR-23 | .59–60 | Fail while evaluating the first argument. Propagate, then repeat using a fallback. | Propagation skips subsequent arguments and call. Yield resumes with later arguments exactly once. |
| ERR-24 | .61–62 | Yield a compatible reference on failed new. Repeat with a raw reservation and a passive array declaration. | Accept only the reference. No inferred provider substitution. |
| ERR-25 | .63 | Propagate from a constructor argument after allocation. Compare failure before allocation succeeds. | Inner cleanup, one deallocation of captured base, then outer cleanup. No deallocation for a failed request. |
| ERR-26 | .64–67 | Attach a redundant or duplicate failure handler, use a binding after its block or nest separately handled calls. | Reject the first three. Accept independent nested handlers. |
| ERR-27 | .68–71 | Nest an error declaration, declare user fields or pass an incompatible payload type. | Reject each. Ordinary exported module-level declaration accepted. |
| ERR-28 | .72–75 | Query size and alignment, construct an eligible error constant, then require a failable invocation during constant evaluation. | Accept the queries and constant. Reject required compile-time invocation. No assumed ABI layout. |
| ERR-29 | .76–77 | Compare ordinary void completion, successful absence and failure with an active defer and exit hook. | Each performs cleanup before delivery. Only the declared outcome selects its handler. |

## CV-50 — L-016 — Modules and imports (revision 0.49)

**Specification:** §2.2–2.3, §3.1–3.5, §6.2.2, §7.3–7.4, §13.3.


Each row is independent. Configure `App` and `Kernel` to point to `src` and `src/Kernel` respectively. Assume `src/Kernel/Task.vyr` exports Task and TaskState and contains a private Helper. Use a separate consumer module unless specified. These are specification vectors for future compiler tests.

| Case | Decisions | Fixture or change | Expected result |
|---|---|---|---|
| MOD-01 | .1–8 | Select an empty file, then a file with several declarations whose names differ from its filename. | Both valid. No module object or startup call. |
| MOD-02 | .4–5 | Give a class and enum one local name. Repeat with classes in separate modules. | Reject collision. Separate declarations have distinct identities. |
| MOD-03 | .6, .44 | Declare a module constant, a runtime variable, a standalone function or a top-level call. | Only the eligible constant is accepted. |
| MOD-04 | .8–13 | Refer to a neighbouring declaration without importing it, import Helper as H or select a private field through imported Task. | Reject each. |
| MOD-05 | .11–12, .16 | Export an error at declaration, default-export a class, export an alias list or re-export an imported name. | Accept only the direct named error export. |
| MOD-06 | .14–15 | Expose a private type via an exported class's protected parameter, public signal, failure contract, direct base or implemented interface. | Reject each, including types hidden inside public signatures. |
| MOD-07 | .14, .48 | Use a private helper solely in an exported method body or in the computation of an exported u32 constant. | Accept. Inlining or folding grants no visibility. |
| MOD-08 | .17–23 | Import Task using distinct aliases in two statements and use either name for the same type. Repeat with a duplicate local name. | Accept the aliases. Reject the duplicate even for the same declaration. |
| MOD-09 | .19–24 | Try namespace, default, empty, late, dynamic and side-effect-only imports. Try a multiline named list ending in a comma. | Reject the first six. Accept the named list. |
| MOD-10 | .24–25 | Omit the semicolon, supply a computed path or request a missing but unused name. Separately import an unused accessible name. | Reject the first three. Accept the unused binding. |
| MOD-11 | .26–30 | Import from `"App/Kernel/Task.vyr"`, then try `"./Task.vyr"`, `"App/Kernel/Task"` and `"App/Kernel"`. | Only the complete rooted filename resolves. |
| MOD-12 | .28–31 | Build without a Core root using only intrinsics. Then explicitly import from unconfigured Core. Repeat a known path with altered case on a case-insensitive host. | Intrinsics remain usable. Reject both invalid imports. |
| MOD-13 | .32–35 | Try backslash separators, empty components, a trailing slash, absolute paths, variable expansion, globbing, URL imports or root escape via a filesystem link. | Reject each. No alternate search. |
| MOD-14 | .34R–35 | Configure overlapping App and Kernel roots. Separately register App twice or make a selected source unreadable. | Overlap is valid. Duplicate key and inaccessible file are errors. |
| MOD-15 | .36–38 | Two modules import each other and use mutually referring classes or mutually recursive methods. | Accept if all underlying semantics resolve. |
| MOD-16 | .38 | Across two modules form a base-class cycle, by-value storage cycle or cyclic size dependency. | Reject each independently of file traversal order. |
| MOD-17 | .39–40 | Task.vyr imports itself through the Kernel root with a fresh alias. A third module tries to use Task through a module importing Task. | Reject both direct self-import and undeclared transitive use. |
| MOD-18 | .41–42 | Permute import and root order. Leave a malformed unreferenced file in a root, then reach it via an unused import. | Binding stays invariant. Ignore the unreachable file. Reject once reached. |
| MOD-19 | .43–44 | Use from as an ordinary identifier and try import or export in its place. | Accept contextual from. Reject either reserved identifier. |
| MOD-20 | .45 | Use an imported constant in a static initialiser. Try a later local constant operand and a mutual cross-module constant dependency. | Accept the imported operand. Reject both invalid dependencies. |
| MOD-21 | .46 | Modify a public mutable static field via an alias. Assign to the alias itself or to a readonly field. | Accept only the field mutation. |
| MOD-22 | .47–48 | Imported aspect uses its private helper. Applying code supplies a local constant with the same spelling as a name in the defining module. | Resolve body at definition and argument at application. Reject any attempt to gain private access to the target through the hook. |
| MOD-23 | .49 | Access one source through both roots. Write a static field through one alias and read through the other. Query a static subscription made via the other path. | One field and one list. Static allocator, nominal types, metadata and error ID identities are preserved. |
| MOD-24 | .49–50 | Reach a module containing the selected entry or panic handler through two valid paths. Separately supply a second distinct handler where uniqueness is required. | Count the original declaration once. Reject actual duplication. |

## CV-51 — L-017 — Compile-time evaluation and static assertions (revision 0.50)

**Specification:** §4.2–4.9, §7.3–7.4, §8.1, §8.3, §8.9, §10.7, §13.1–13.5.


Each row describes independent cases. Supply otherwise valid declarations in a reached module. Repeat at disabled and enabled optimisation with the same target and floating-point guarantees. Use strict defaults unless stated. REJECT requires a compilation error. PANIC requires acceptance followed by panic on the evaluated path. These are specification vectors, not executed tests.

| ID | L-017 | Case | Required outcome |
|---|---|---|---|
| CT-01 | .1–3, .16 | Use the result of a user-defined static method returning literal 4 as an array extent, even when marked inline. | REJECT in every build. |
| CT-02 | .2–8 | Initialise a constant, an ordinary local and a readonly runtime local to 16. Use each independently as an extent. Multiply a runtime input by the constant. | ACCEPT only the constant extent. ACCEPT the runtime product. |
| CT-03 | .4, .9–11 | In `u8` compute 255 plus 1. In `u32` combine bits 0, 4 and 8 with bitwise OR and compare with 273. | VALUE 0 and true. |
| CT-04 | .12 | For `const N: u32 = 300;` evaluate `u8.canCast(N)`, `u8.truncate(N)` and `N as u8` independently. | VALUE false, VALUE 44, REJECT respectively. |
| CT-05 | .12–13, .27 | With `f32` operands `a = 1 + 2⁻¹³`, `b = 1 − 2⁻¹³` and `c = −1` compare explicit FMA with separately rounded multiplication then addition. Reinterpret positive `f32` one as `u32`. | VALUE −2⁻²⁶ for FMA, zero for separate operations and 0x3F800000 for reinterpretation. Exponents here denote mathematical values. |
| CT-06 | .14–16 | In a required constant use `true ? 1 : Runtime.read()` with compatible integer arms or `false && Runtime.ready()`. In ordinary runtime code use the same expressions. | REJECT both constant uses. ACCEPT runtime expressions and skip both calls. |
| CT-07 | .17–18 | Construct a constant nominal type using a nested default of 128, then override it with 64 in a second value. Attempt assignment to an unrelated same-shape type. | VALUE 128 and 64 on selection. REJECT unrelated assignment. |
| CT-08 | .18–20, .30 | A constant record contains a symbolic address and a numeric count of 16. A constant array stores two such records. Use the second count as an extent, then its unresolved address converted to `usize`. | ACCEPT count. REJECT unresolved extent. Records retain relocations. |
| CT-09 | .19–20 | Supply three valid elements for extent three. Read index 1 by constant and runtime indices. Try a short literal, `uninitialized` or a runtime index in a required constant. | ACCEPT both ordinary reads. REJECT the three invalid forms. |
| CT-10 | .21 | For `const NAME: String[16] = "Raenix";` inspect length, capacity, equality with the same text and index 6. | VALUE 6, 16 and true. REJECT index 6. |
| CT-11 | .22, .57 | Construct a constant error with a valid ID and payload. Compare with an equal value. Convert an undeclared sparse ID or enum code from a constant integer. | ACCEPT construction. VALUE true. REJECT both invalid conversions. |
| CT-12 | .23 | Take an address or storage binding to a constant array element. Initialise suitable readonly storage from the array and take its address. | REJECT direct access. ACCEPT eligible storage copy and address. |
| CT-13 | .24–25 | Compile for a 32-bit target with four-byte `usize` on a 64-bit host. Query `usize.SIZE` and compare reference and complete object sizes for a concrete class containing a 64-byte embedded reservation. | VALUE 4. Object size covers the reservation. Reference size follows the target reference ABI. |
| CT-14 | .25, .38 | Query fixed length of a named uninitialised array. Require constant signal capacity through an effectful runtime receiver. | ACCEPT fixed query without reading elements. REJECT constant use of the runtime receiver. In runtime code preserve one receiver evaluation. |
| CT-15 | .26 | On a 32-bit `usize` target declare `Array<u32>[1_073_741_824]`. Separately wrap maximum `usize` plus one in source arithmetic. | REJECT the 2³²-byte representation. VALUE zero for the source sum. |
| CT-16 | .27, .43 | In resolved floating-point types divide positive one by positive zero and zero by zero. Compare the latter result with itself. | VALUE positive infinity, NaN and false. No integer-division diagnostic. |
| CT-17 | .28–30 | Let `B` be an eligible symbolic address. Evaluate `(B + 128) - B` on the initial target. Require a constant distance between unrelated symbols. | VALUE 128 as `isize`. REJECT the unrelated distance. |
| CT-18 | .28–30, .35 | Use a static callable reference in an eligible static table and as an aspect argument. Invoke it in a constant. | ACCEPT the table. REJECT the argument and invocation. |
| CT-19 | .31–32, .36 | Use a resolved imported constant before a local constant declaration. Reverse two dependent local constant declarations. Permute root discovery order. | ACCEPT imported operand. REJECT local forward dependency consistently. |
| CT-20 | .33–35 | A type's array extent depends on a constant whose skipped ternary arm queries that type's size. Separately form a legal reference-only cycle and an eligible later static symbol designator. | REJECT the size cycle even if unused. ACCEPT the independent reference cycle and the eligible symbolic lookup. |
| CT-21 | .32–36 | Two distinct reached modules import each other and their constants require each other's values. Remove the value cycle while retaining the imports. | REJECT the value cycle. ACCEPT the remaining legal imports. |
| CT-22 | .37–39 | Divide a runtime integer by constant zero or shift a runtime `u32` by 32. Repeat with zero obtained by subtracting equal named constants. | REJECT both operations and the division with computed zero. |
| CT-23 | .39–40 | Place a known invalid checked conversion in an unreachable block, an out-of-bounds index in a skipped arm and integer division by zero in a skipped boolean operand. | REJECT all three independently. |
| CT-24 | .37, .41–43 | An effectful read returning a normal integer is divided by a runtime local initialised to zero. Repeat with a readonly runtime local. | ACCEPT both. EFFECT one read before PANIC in each case. Optional warnings may differ. |
| CT-25 | .39, .43 | Use an invalid constant mapped-slice byte count and then a validly formed mapping whose actual storage is inaccessible. | REJECT the known representation violation. Physical inaccessibility gains no new mandatory diagnostic or panic guarantee. |
| CT-26 | .44–48 | Supply a true condition with and without a message. Try omitted mode, empty mode, `test` mode, missing semicolon, a second mode or expression use. | ACCEPT the two complete forms. REJECT each malformed form. |
| CT-27 | .47–50 | Try an integer condition, a readonly runtime boolean, a named constant string message, then `assert[static](false, "bad offset");`. | REJECT each. The false assertion diagnostic identifies the location and includes “bad offset”. |
| CT-28 | .49–51, .53 | Put a valid assertion in a module after imports, class, allocator, type, layout and executable block. Try it directly in an interface, enum, error or aspect body, before an import or with `export`. | ACCEPT the six permitted contexts. REJECT each excluded placement or modifier. |
| CT-29 | .51–52 | Put a false assertion in an unreachable block of an unused method reached via an unused import. Disable profiling with an ordinary constant condition. | REJECT in every build. No conditional omission of validation. |
| CT-30 | .53–55 | Assert a completed layout's field offset inside it. Add a true assertion and compare sizes and offsets. Use a later constant in a declaration-scope assertion. | ACCEPT correct offset. Representation unchanged. REJECT forward constant operand. |
| CT-31 | .54 | Refer to a previously declared private class constant in that class by qualified name, then by bare name. In an ordinary method use an otherwise accessible later class constant by qualified name. | ACCEPT qualified uses. REJECT bare class constant. |
| CT-32 | .56 | In a hook assert that a configuration count is positive. Leave it unapplied, apply with 1 and apply with 0 to an unused method. Separately assert literal false in an unapplied hook. | ACCEPT independent validation and count 1. REJECT count 0 and the independently false assertion. |
| CT-33 | .16, .57 | Require evaluation of a getter, failable call, voidable call or panic invocation. Initialise eligible static voidable reference and error slots with absence. | REJECT the four evaluations. ACCEPT eligible static absence. |
| CT-34 | .51, .58 | End a nonvoid method requiring a return with only a true assertion. In a valid method add a true assertion with a message. | REJECT missing return. Valid assertion requires no application-time operation or message storage. |
| CT-35 | .3, .36, .42, .59 | Repeat the suite under different optimisation and module processing orders with fixed target guarantees. | Same language acceptance, required results and observable effects. Optional warnings and diagnostic formatting may differ. |

## CV-52 — L-018 — Hardware and concurrency (revision 0.51)

**Specification:** §8.10, §11.2, §11.6, §12.1.3, §14.1–14.2, §14.3.3, §14.4–14.10.


These are prospective tests. Each row gives a verification method and expected observation. Repeat applicable tests at minimal and release optimisation and with link-time optimisation where supported. Inspect intermediate representation (IR), machine code and the final linked image as appropriate. A UB classification prescribes no execution result. Use controlled fixtures and applicable device documentation for board tests.

| ID | Method | Fixture | Expected observation |
|---|---|---|---|
| HW-VOL-01 | IR and machine code | Read a FIFO twice and discard one result. Include a third read on a path never taken. | Two ordered reads on the executed path. No speculative third read. |
| HW-VOL-02 | Machine code | Write a mask to a write-one-to-clear register. Compare a volatile self-assignment. | First case one write and no read. Second case one read followed by one write. |
| HW-VOL-03 | Compile and inspect | Use aligned u8, u16, u32, f32 and eligible reference slots. | Each access retains its declared width. No automatic barriers. |
| HW-VOL-04 · AUD-07.089 | Compile | Test declaration and operations separately. | Accept a mutable volatile u64 local with explicit uninitialized and no access. In separate fixtures reject a runtime zero initialiser, an explicit write, a read from otherwise established storage and an f64 volatile write. |
| HW-VOL-05 · AUD-07.086 | Compile and link | Test four-byte volatile access in compiler-placed storage at offset 1 in stride 5 and offset 4 in stride 8 with base guarantees of one and four bytes; separately use a valid aligned runtime-mapped layout with natural alignment 1. | Reject statically misaligned or insufficient compiler placement guarantee. Accept valid mapping; lower its scalar access with required width and alignment. Preserve exact sizes and ordinary packed access. Fail linking if requested placement cannot be achieved. |
| HW-VOL-06 | Compile and runtime | Forward qualified array storage into eligible iteration, then try dropping volatility, bulk filling and copying volatile constituents. | Preserve each visited access. Reject all three prohibited operations. |
| HW-VOL-07 | Runtime and classification | Map a dynamic misaligned nonempty slice, then an empty one. Separately violate an unchecked mapping precondition. | InvalidSliceMapping for the first. Empty mapping permitted. Unchecked violation is UB. |
| HW-MEM-01 | Classification | Interrupt writes a byte of ordinary RAM overlapping an unordered task read through a compatible volatile alias. Compare independent disjoint fields. | Conflicting unordered ordinary RAM access is a data race (UB); disjoint accesses alone do not conflict. Documented MMIO exception tested separately (CV-60). |
| HW-MEM-02 | IR and runtime | Publish ordinary payload under a valid exclusion and visibility protocol. Reacquire and read in another context. | Observe published payload absent intervening writes. No implicit lock. |
| HW-MEM-03 | IR and machine code | Place empty memory-clobber assembly between accesses to exposed memory. | Respect possible reads and changes. No processor barrier required by that block. |
| HW-MEM-04 | IR | Compile an intentional infinite idle loop and a volatile status polling loop. | No assumed exit. Each evaluated poll reads the register. |
| HW-MEM-05 | Classification | End a storage lifetime while another context reads overlapping bytes without ordering. | Conflict and UB. No mandatory detector. |
| HW-IRQ-01 | Board | Enter nested critical sections from an already masked state and leave in reverse order. | No weakening. Restore each incoming state, including the outer original. |
| HW-IRQ-02 | Runtime | Instrument argument evaluation, aspect entry, body, defer and exit for return, failure and panic. | Arguments precede protection. Normal and recoverable exits preserve cleanup order. Panic starts no pending exit hooks. |
| HW-IRQ-03 | Board and image | Invoke retained handler through a vector, switch tasks with live stack values and floating computations, resume. | Platform preserves required state. No automatic lexical exit on suspension. |
| HW-IRQ-04 | Classification | Allow a higher-priority conflicting writer through a threshold relied on for exclusion. | Mask alone fails the protocol. Unordered conflicting non-atomic access is UB. |
| HW-DMA-01 | Optimised IR and board | Expose a local buffer address using an otherwise unused assembly input and memory clobber. Complete a valid incoming transfer. | Preserve exposure and observe new ordinary samples after handoff. |
| HW-DMA-02 | Board | Repeat outgoing and incoming transfers with correctly managed cacheable and non-cacheable regions. | Device sees published data and CPU sees completed writes. No language-inserted maintenance. |
| HW-DMA-03 | Board | Alternate isolated halves of a sample buffer with changing patterns and sentinels in neighbours. | CPU consumes only the acquired half. No stale data or neighbour corruption under the valid protocol. |
| HW-DMA-04 | Classification | Reuse live transfer storage after requesting cancellation without establishing quiescence. | Request alone grants no ownership. Conflicting premature reuse violates the protocol. |
| HW-ABI-01 · AUD-07.097 | Compile and image | Use eligible representation queries and ordinary field offsets. Inspect documented descriptor layout and relocations, dispatch behaviour, and slice descriptor size separately from element byte extent. | Match §9.9, §14.6 and §14.8: target addresses four bytes and slice descriptor eight on Teensy even on a 64-bit host. Descriptor placement/indices/offsets, if used, match documented O(1) implementation. |
| HW-ABI-02 | Native harness | Mix narrow signed and unsigned arguments, a doubleword, register exhaustion, floating parameters and results. | Extension, register pairs, stack, return values and preservation match selected AAPCS32 variant. |
| HW-ABI-03 | Link and board | Relocate an eligible Thumb method address into a vector. Separately take the address of a stored reference. | Callable address encoded once. Storage address denotes the slot. |
| HW-ABI-04 | Compile | Expose a slice, class or PanicInfo directly in an external method signature. | Reject each even where its size is known. |
| HW-ABI-05 | Link and inspect | Require arithmetic and overlapping memory helpers in a freestanding image. | Correct helper conventions and overlap behaviour. No accidental hosted, heap or OS dependency. |
| HW-FP-01 | Runtime and constant evaluation | Compare subnormals, signed zero, NaN comparisons, explicit FMA and a rounding-sensitive grouped expression. | Strict L-002.28 behaviour across host and target within stated NaN latitude. |
| HW-FP-02 | IR and runtime | Enable each relaxation separately. | Only selected permissions change. No automatic blanket fast math. |
| HW-ASM-01 | Compile | Use `${source}` with a balanced register list and brace text in an assembler comment. Try an unknown substitution. | Preserve register list and comment. Reject unknown operand. |
| HW-ASM-02 | Compile and inspect | Supply equal named inputs, early-written output, inout and overlapping s/d clobbers. | Distinct operands cannot alias. Inout stays tied. Reject impossible allocation. |
| HW-ASM-03 | Runtime | Capture overlapping destinations using side-effecting expressions across clauses. | Evaluate once in textual order. Write back in textual order without destination reevaluation. |
| HW-ASM-04 | Compile | Try inline u64, SP or PC clobbers and duplicate operand names. | Reject each. Standalone native signature eligibility remains separate. |
| HW-ASM-05 | Machine code | Call an assembly method without ordinary outputs. | Preserve the call when executed. No compiler-added executable prologue, epilogue or checks in its body. |
| HW-LNK-01 | Compile and link | Resolve external start and end constants and an absolute size symbol. Use unresolved location as a required array count. | Address relocation without a content load. Reject unresolved immediate count. |
| HW-LNK-02 | Compile | Try an external local constant, an initialiser, a missing explicit address type or a whitespace-containing symbol. | Reject each. |
| HW-LNK-03 | Object and image | Combine method placement with inline and with standalone assembly. Export fixed passive data. | Independent bodies and data emitted with requested placement or name. Inlined copies follow callers. |
| HW-LNK-04 | Compile and link | Request section on abstract or external method, duplicate native definitions, unresolved retained dependency or impossible alignment. | Reject at applicable stage. No silent fallback. |
| HW-LNK-05 | Optimised link | Remove ordinary source references to boot records and handlers. Apply platform retention rules and section garbage collection. | Inspect compiler emission separately from final retention. Mandatory boundaries and protected roots survive. |
| HW-BOOT-01 | Image and board | Inspect reset dependencies before memory copying; exercise initialised, zero-initialised, explicitly uninitialised default and custom sections. | Boot records usable when consumed. Copies and clears cover required regions only and never explicitly uninitialised static reservations. Document default section; no guaranteed retained value across reset. |
| HW-BOOT-02 | Native harness | Build separate void, i32 and never entry programs. | Uniform boundary returns zero, passes result through or never returns respectively. |
| HW-BOOT-03 | Image | Trace early calls through literal pools, helpers, descriptors and panic path. | Every executed dependency available at first use. No hidden startup dispatcher. |
| HW-PAN-01 | Compile and native harness | Check readonly PanicInfo fields and target layout; send codes 0 through 10 and 0xffffffff to the two-argument native boundary in separate runs. | Size 16, alignment 4; reason at 0, location at 4, message at 8, messageLength at 12. Codes follow §14.9; unrecognised maps to Unknown. Native boundary sets both message fields to zero. |
| HW-PAN-02 | Runtime | Trigger runtime checked failures in §11.6 and §13.4 and an explicit panic in separate runs. | Required reason, nonreturning control flow and code address or zero if unavailable. Non-explicit message and messageLength are zero; explicit diagnostic remains accessible. No unwinding or pending cleanup. |
| HW-PAN-03 | Metadata inspection and handler observation | Raise a diagnostic containing a non-ASCII scalar and embedded U+0000. | Read-only retained UTF-8 bytes, alignment at least 1, exact byte length in PanicInfo; no truncation at embedded zero, no NUL terminator required and no runtime String construction. |
| HW-PAN-04 | Link | Omit or duplicate designated handlers in a final executable. Compare a separately compiled library. | Reject invalid executables. Library may reference the retained boundary without defining it. |

## CV-53 — AUD-07 — Integrated conformance checks (revision 0.52)

**Specification:** §2.1–2.5, §3.1–3.5, §4.1–4.9, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.8, §8.1–8.10, §9.3–9.9, §10.1–10.8, §11.1–11.4, §11.5.1–11.5.2, §11.6, §12.1.1–12.1.3, §12.2.1–12.2.3, §13.1–13.5, §14.1–14.2, §14.3.1–14.3.3, §14.4–14.10.


These cases specify expected behaviour. Each negative variant is independent. Assume eligible surrounding declarations, live storage and valid platform conditions except where the case varies them.

| Case | Exercise | Expected result |
|---|---|---|
| AUD-07.008–009 | Iterate stored callbacks by value and call one accepting a qualified slice. Repeat with a native signature and with signal registration of the stored value. | Accept the exact internal call. Reject the native slice signature and stored subscription. |
| AUD-07.011–017 | Place an assertion between module declarations after imports. Try exporting it, importing a type under a protected type name or declaring a binding named `failed`. | Accept only the first case. Validate even unused declarations. |
| AUD-07.018–022 | Use an empty optional method parameter list, a signal list without capacity and an empty enum. | Accept the method list. Reject the signal and enum. |
| AUD-07.023–027 | Cover all declared members of a sparse error ID in a switch. Pass a typed `usize` as the `u32` identifier conversion operand. | Coverage is complete. Reject the operand even on a 32-bit target. |
| AUD-07.035 | Check absence independently on a getter and setter with identical underlying type. Change only one underlying extent. | Accept eligible independent absence contracts. Reject the mismatched extent. |
| AUD-07.038–041 | Handle absence then failure on one grouped source. Repeat with split suffixes or yield a replacement valid only for the destination. | Accept the combined compatible case. Reject both variants. |
| AUD-07.042–043 | Defer an eligible standalone assembly call. Place mutually recursive statically selected calls in methods requiring inline. | Accept the defer. Reject the inline cycle before optimisation. |
| AUD-07.050 | Derive a range with a representable count but unrepresentable exclusive end. | Reject a mandatory known violation. A failed dynamic representation check raises `InvalidSliceMapping`. |
| AUD-07.052 | Decode `"\u{41}"` and `"\u{000041}"`. Try empty braces, seven digits, a surrogate and `\u{110000}`. | Both valid literals yield the same scalar. Reject each malformed or invalid scalar. |
| AUD-07.055 | Index a runtime `String[8]` at constant 8. Use endpoint 8 separately. | Reject the index. Capacity alone does not reject the endpoint. Check occupied length. |
| AUD-07.056–057 | Fill an empty eligible destination with a character slice requiring checked string conversion. | Evaluate and validate once even with zero writes. A runtime capacity failure still panics. |
| AUD-07.061 | Reach a derived list through virtual dispatch during a base defer. Separately query only its fixed capacity. | Reading unestablished list state is UB. Capacity evaluates the receiver without reading list state. |
| AUD-07.064–065 | Fail a writable replacement mapping check. Separately interrupt an argument after successful static reacquisition. | The failed check establishes no replacement. The interrupted construction does not restore the retired object. |
| AUD-07.068 | Capture deferred release and inspect client lifetime at the deallocator entry hook. | Capture does not release. Client lifetime has ended at hook entry. |
| AUD-07.075 | Call an inherited virtual contract on a final class and separately call an eligible explicit super implementation. | The first remains dynamic for mandatory inlining. The second is statically selected. |
| AUD-07.076 | Select between two directly prohibited release origins. | Reject the conditional release. A mixed alternative alone proves no lifetime guarantee. |
| AUD-07.085 | Compare empty emission with nonempty delivery under conflict analysis. | Both inspect occupancy. Only nonempty delivery updates activity. |
| AUD-07.087–088 | Publish an uninitialised buffer with visible effects at both boundaries. A device writes only a prefix before cancellation and confirmed quiescence. | After valid handoff, consume established valid contents only. Cancellation does not initialise the tail. |
| AUD-07.090 | Compare required evaluation, helper arithmetic and pure representation moves with flushing enabled. | Arithmetic follows the same configured policy. Moves preserve bits. |
| AUD-07.091–092 | Call an opaque assembly routine through an optimised wrapper. Separately use an inline template containing a native call. | Preserve accessible memory effects and account for the call ABI, veneer and return path. |
| AUD-07.094–095 | Declare one symbol with conflicting signatures in unused code. Separately leave a compatible declaration unused without a definition. | Reject the conflict. Only a required dependency needs link resolution. |
| AUD-07.096 | Export a separately named entry implementation and inspect the uniform startup entry. | Preserve the named signature and the `i32` startup result. Execute composition once per invocation. |
| AUD-07.098 | Use `section: ".dma"` and `section: "\u{2E}dma"`. Try a named constant, grouped literal, escaped whitespace and embedded zero. | Accept the two equivalent names. Reject each alternative on declarations and persistent construction. |
| AUD-07.102 | Declare `var null: u32 = 0;` then `var fill: u32 = null;` in a clean scope. | Accept both. In a separate scope reject unbound `null` as a purported absence literal. |

### CV-54 — Cross-feature cases

**Specification:** §8.1, §8.3, §8.9–8.10, §9.4–9.9, §10.2, §10.6–10.8, §11.1–11.2, §11.4, §11.5.1–11.5.2, §11.6, §12.1.1–12.1.3, §12.2.1–12.2.3, §14.1–14.2, §14.3.1–14.3.3, §14.4–14.9.


The evidence column identifies related decisions and individual vectors. A leading dot denotes an AUD-07 finding.

#### CV-55 — Calls, construction, references and control flow

**Specification:** §8.1, §8.3, §8.9, §9.4–9.9, §10.2, §10.6–10.8, §11.1–11.2, §11.4, §11.5.1–11.5.2, §11.6, §12.1.1–12.1.3.


| Case | Required outcome | Evidence |
|---|---|---|
| X01 | Match the nominal error contract before dispatch. A selected override runs its own entries A then B. Capture success, absence or failure before cleanup. Inner then outer defers precede exits B then A. Only then may the caller handle the outcome. A changed error type fails validation even if no path actually fails. | .001, .012, .037–.041, .070, .078. IF-V03, ASP-V21, ERR-15/22/29. |
| X02 | Resolve the getter once per occurrence. A live alias retains object identity. An absent result selects the applicable absence path. Cleanup invalidating a captured reference makes later semantic consumption UB, including a presence test. An explicit cast requires prior resolution. | .028, .035, .046, .071–.073. L-011.37–38, AUD-04.05, ASP-U02. |
| X03 | A constructor handles its own separate failed request locally. An established child is not rolled back. Reject propagation from the constructor. A caller-side argument transfer after successful allocation instead abandons the pending construction and releases the incomplete allocation once. | .037–.041, .059, .065, .067–.068. ERR-21/23/25, INT-V25, ASP-V28. |
| X05 | First reject prohibited reference fields in passive composites. A readonly interface slot protects the slot while permitting eligible referent mutation. A declaring constructor may initialise eligible inline readonly constituents directly. Crossing an object reference, binding, slice or accessor grants no extra authority. Replacing a mutable error as a whole leaves its projections read-only. | .007, .029, .048–.049, .060, .062–.063. AUD-02.07, L-011.13/.46, IF-V12. |
| X08 | A deferred release captures base and provider once. Reassigning their slots changes neither capture. A later registered cleanup runs first. A dead provider makes invocation UB. Client lifetime ends immediately before deallocation entry hooks. Raw request facts can remain available without reviving contents. | .002, .042, .067–.069, .073, .076. PR-R07–11/13, PR-U06. |
| X14 | Validate each import, then reuse the canonical declaration. Two aliases of one exported error agree. A same-shaped distinct error fails matching. Public exposure cannot leak a private type. Repeated aliases cannot bypass the duplicate-aspect rule. | .015–.017, .023, .026, .070, .094. MOD-06/23, ERR-22, L-012.27. |
| X15 | Actual-class dispatch is possible in the base constructor and its defers. Reading an unestablished child or derived signal list indirectly is UB. The derived signal initialises once after base completion. A capacity query still evaluates its receiver. An inherited list is not reset. | .060–.062, .070–.075, .085. VIRT-17, INT-V06–08 and INT-U01/02. |
| X16 | Static absence, ordinary error data and failure stay distinct. A complete error can be ordinary stored data but cannot enter configuration or retained aspect state through a wrapper. Its ID remains eligible. No independent voidable error elements. | .005, .023, .027–.030, .035, .041, .048, .079, .100. ERR-07/12/29, CT-33. |
| X17 | Evaluate a live string receiver once and explicit operands left to right. Use occupied length after operands. An old slice retains its metadata. Shrinkage permanently invalidates affected character accesses even after regrowth. A fresh slice can see the regrown characters. Iteration does not expand its original extent. | .044, .050–.057. AUD-04.21–24 and AUD-06.11–13. |
| X18 | A skipped known-invalid operation is still rejected. With only an ordinary runtime local there is no mandatory value propagation. A skipped operand contributes no reachable transfer. Only a fully evaluable whole condition prunes its statement branches by truth. Exhaustive cases exclude default from reachability while retaining validation. Permit import cycles with resolvable dependencies and reject direct self-import or size cycles. | .011, .022, .024, .031–.033, .039–.040, .055, .090, .095. CT-19–25, MOD-15/16. |

#### CV-56 — Signals, platform boundaries and storage

**Specification:** §8.10, §10.1–10.8, §11.2, §11.5.1–11.5.2, §11.6, §12.1.3, §12.2.1–12.2.3, §14.1–14.2, §14.3.1–14.3.3, §14.4–14.9.


| Case | Required outcome | Evidence |
|---|---|---|
| X04 | Directly designate an eligible non-failable subscriber. A nested emit resumes at the interrupted statement. Local failure handling, defer and exit hooks complete before advancement. Mutation operands run before the active check. A protected active mutation panics before a membership search. An unordered conflicting IRQ is a separate race case. | .010, .061, .080–.082, .084–.085. SIG-06/12/13/18/19, ERR-16/17. |
| X06 | Preserve qualification through nested ranges. Capturing a location alone performs no element read. Value iteration reads each visited eligible scalar. Reject volatile row copying, bulk filling and unsupported width. An address expression can still read a volatile reference slot to designate an object. | .013, .045–.047, .050–.051, .086, .089, .099. HW-VOL-01–07, ABI-R07–10. |
| X07 | A known count in a relocatable record supplies an extent. An unresolved address cast to usize does not. Same-symbol address arithmetic retains its own rules. The callable address is encoded once. Taking the address of a stored callable designates its storage. Check retained vector dependencies separately. | .024–.026, .033, .094–.095, .097–.098. CT-08/17, HW-ABI-03, HW-LNK-01/05. |
| X09 | Calls prepare arguments before the pending entry hook. Each nested mask-saving aspect keeps independent state. Defers precede restoration in reverse order on early return or failure. A source still able to preempt requires independent protection. Panic starts no pending restoration. | .037, .044, .078–.079, .084, .091. ASP-V09, HW-IRQ-01–04. |
| X10 | A panic during a defer suppresses remaining cleanup and exits. A panic in B exit occurs after method cleanup and prevents A exit and result delivery. A recursive panic re-enters the designated handler. Mere divergence does not implicitly panic. | .003, .034, .078, .083, .096. ASP-F04–06, HW-PAN-01–04. |
| X11 | Establish boot dependencies, relevant metadata and the panic route before first use. A static reference initial state constructs no object. Persistent object reacquisition retires the earlier identity before arguments. Abandonment never revives it. Passive re-entry preserves compatible designations and raw redeclaration alone preserves contents. | .025, .058–.059, .064–.066, .074, .077, .095–.097. L-011.39/.140, HW-BOOT-01–03. |
| X12 | Isolate both halves and affected neighbours. Publish to DMA, retain protection until quiescence, make writes visible to the CPU, then publish readiness to the task. Cancellation alone is insufficient. A short transfer establishes only valid written contents. Reuse follows the last reader. A compiler memory effect alone does not guarantee device visibility. | .045, .064, .068, .084–.088, .091, .098. HW-MEM-01–05, HW-DMA-01–04. |
| X13 | An eligible direct call inlines its composed implementation. A named independent body retains its section. Each route runs hooks once. A named void entry export keeps its source signature while the separate uniform adapter returns zero after normal exits. Resolve retained dependencies. Preserve assembly clobbers and distinguish compiler emission from platform retention. | .001, .020, .042–.043, .070, .075, .091–.096, .098, .101. ASP-V22/31, HW-ASM-01–05, HW-LNK-03–05, HW-BOOT-02. |

## CV-57 — AUD-08 — Stages 1–5 conformance cases (revision 0.55)

**Specification:** §2.1–2.5, §3.1–3.5, §4.1–4.9, §5.1–5.6, §6.1.1–6.1.4, §6.2.1–6.2.3, §7.1–7.9, §8.1–8.10, §9.1–9.9, §10.1–10.8, §11.1–11.4, §11.5.1–11.5.2, §11.6, §12.1.1–12.1.3, §12.2.1–12.2.3, §13.1–13.5, §14.1–14.2, §14.3.1–14.3.3, §14.4–14.10.


These expected outcomes assume otherwise valid surrounding declarations and the initial target unless indicated.

| ID | Probe and expected outcome |
|---|---|
| AUD-08.001 | Accept one leading BOM. Reject consecutive leading BOMs. |
| AUD-08.002 | Reject malformed UTF-8 inside a comment. |
| AUD-08.003 | Reject `1as u32`, `0b102`, `0xFFu8`. Accept `1/*x*/as u32`. |
| AUD-08.004 | Tokenise `returnValue` as one identifier. |
| AUD-08.005 | Lex `1.2_5e+1_0` as a floating literal and lexically reject `1e_2`. Tokenise `1._5` as `1`, `.`, and `_5`, then parse member access on the integer literal. Reject that member access during semantic analysis. |
| AUD-08.006 | Accept an empty class list. Reject empty signal and assertion lists. |
| AUD-08.007 | Reject a repeated name even with different values. |
| AUD-08.008 | Accept an instance getter. Reject a property in place of `allocate`. |
| AUD-08.009 | Accept `value: voidable Task` for an eligible reference parameter. Reject a named parameter in a callable type. |
| AUD-08.010 | In `i8` context accept `-(128)`. Reject `-(128 as i8)`. |
| AUD-08.011 | Allow empty braces with all required fields defaulted. Reject a missing required field. |
| AUD-08.012 | Accept `.forEach((i, writable x) { });` on eligible writable elements. Reject an arrow or missing semicolon. |
| AUD-08.013 | Accept `new Task() on Memory.static.run()` for an eligible instance method. |
| AUD-08.014 | Accept `(derived as Base).run()`. Reject `derived as Base.run()`. |
| AUD-08.015 | Two valid aliases of one canonical path share one static field. Two hard-link paths do not. |
| AUD-08.016 | Reject a link chain leaving and returning to the selected root. |
| AUD-08.017 | Accept logical root `class`. Reject `9root`. |
| AUD-08.018 | Reject a private configuration type on an exported aspect. Allow private hook state. |
| AUD-08.019 | Reject a local named `Panic`. |
| AUD-08.020 | A same-named parameter cannot redirect an aspect application. |
| AUD-08.021 | Reject a constant depending on a later enum value even when its type is visible. |
| AUD-08.022 | Allow `input(value = value)` with a visible Vyr value. Reject a second operand named `value`. |
| AUD-08.023 | Reject a field sharing a signal name. |
| AUD-08.024 | Reject a field and associated constant both named `rate`. |
| AUD-08.025 | Reject trailing padding sized by the enclosing layout’s own earlier field offset. Accept a post-layout assertion checking that offset. |
| AUD-08.026 | Require `(250 + 10) as u8` to give 4 and `(1 / 2) as f32` to give 0.5. Reject `1.5 as u32`. Typed u8 addition wraps before widening. |
| AUD-08.027 | Preserve floating bits on identity conversion. Reject same-width truncation. |
| AUD-08.028 | Require negative zero for `-0` and `-(0)` in floating context. Converting typed integer zero gives positive zero. |
| AUD-08.029 | Reject a typed f64 operand in f32.fma. Preserve argument order. |
| AUD-08.030 | With address B, infer an address for `B - 1` without result context. In isize context compute address difference. |
| AUD-08.031 | Accept a typed arm paired with a compatible literal. Reject two untyped literals without context. |
| AUD-08.032 | Reject an oversized sibling literal even if the outer destination is larger. |
| AUD-08.033 | Accept comparison of a typed character with `"A"` in either order. Reject `"A" == "B"`. |
| AUD-08.034 | Allow upcasts per literal element. Reject conversion of a whole derived-reference array to a base-reference array. |
| AUD-08.035 | Reject an untyped bracket literal as a string source. Accept an eligible typed character array. |
| AUD-08.036 | Reject `view volatile status` as an ordinary binding expression. |
| AUD-08.037 | Reject whole literal assignment following an uninitialised declaration. Permit eligible field writes. |
| AUD-08.038 | Reject binding a volatile u32 layout member at offset one from a four-byte-aligned base. Address extraction alone remains eligible. Apply REV-01 even at aligned offsets. |
| AUD-08.039 | Reject an unsupported value read in an unreachable branch. Allow an otherwise eligible location-only iteration. |
| AUD-08.040 | Accept a resolved reference cast to its import alias. Reject a cast used to bypass absence handling. |
| AUD-08.041 | Accept two implementing classes in a conditional explicitly cast to their common interface. Reject an unresolved absent arm. |
| AUD-08.042 | Without external context reject sibling classes requiring an inferred ancestor. Allow compatible nested arms under an established base arm. |
| AUD-08.043 | Reject an unused outer signature containing a failable never signature. Accept a valid signature without a matching method. |
| AUD-08.044 | Reject a bare slice descriptor yield. Accept a compatible explicitly qualified yield. |
| AUD-08.045 | Reject addressing the original slot after testing presence. Permit addressing an eligible resolved local copy. |
| AUD-08.046 | Check present and absent success independently. Failure uses the resolved replacement. Reject `yield void`. |
| AUD-08.047 | If index evaluation changes the selected element from 10 to 99, read 99 from the captured storage. |
| AUD-08.048 | Rebind the source during indexing and mutate the original element. Access the updated original element. |
| AUD-08.049 | An invalid runtime start alone cannot suppress end effects. An end expression that transfers control prevents the pending range check. |
| AUD-08.050 | Observe one operand effect in both empty and default-only switches. |
| AUD-08.051 | Place default first. A later matching case executes alone. |
| AUD-08.052 | A source with no normal completion introduces no fallthrough. After normal source completion retain possible fallthrough even for a diverging block. |
| AUD-08.053 | Under `if (false)` reject an empty value handler. An otherwise compatible outward return satisfies local coverage but cannot supply a reachable method return. |
| AUD-08.054 | Accept a static assertion of `B <= B`. Reject one relying on `B < B + 128` for unresolved B. |
| AUD-08.055 | For unrelated symbols A and B allow `true ? A : B`. Reject `true ? 16 : A - B` in an isize constant. |
| AUD-08.056 | A field extent depending on the enclosing layout’s own offset query is cyclic. |
| AUD-08.057 | Round-trip `0x7FC01234` through f32 reinterpretation unchanged. Check arithmetic NaN bits against the documented policy across hosts. |
| AUD-08.058 | On the initial target reject a u64 index of 4294967295 and a u64 endpoint of 4294967296 for an unknown-length slice. |
| AUD-08.059 | Reject `samples[samples.LENGTH]` for a fixed array. A required runtime receiver remains ineligible for a static assertion. |
| AUD-08.060 | Allow an in-scope defer to inspect the error through a view. Reject writable access to the binding. |
| AUD-08.061 | Inspect both stored boolean values for 0x00 and 0x01 respectively. Consuming 0x02 as a boolean is UB. |
| AUD-08.062 | Reinterpret the two built-in constants as u32 and u64. Require 0x7FC00000 and 0x7FF8000000000000 in constant evaluation and at runtime. |
| AUD-08.063 | For u8, u32, u8 require ordinary offsets 0, 4, 8 and size/alignment 12/4. The corresponding exact layout without explicit padding gives 0, 1, 5 and 6/1. |
| AUD-08.064 | Record requests for three raw bytes aligned to 16, a u32 aligned to 16 and an object. Expect (3,16), (4,16) and the concrete object size/alignment pair. |
| AUD-08.065 | Replace elements 4–7 of eight u32 elements with f32. Original accesses to 0–3 remain valid. Access to 4–7 through the old slice is UB. Its LENGTH remains eight. |
| AUD-08.066 | Replace a u32 with another u32 and initialise it. Use the new binding successfully. Reading through the original binding is UB. An ordinary assignment alone preserves valid aliases. |
| AUD-08.067 | Reject local construction inside a failed handler in a loop condition and a void handler in an update. Accept otherwise eligible construction in a for initialiser and loop body. |
| AUD-08.068 | Release an uninitialised buffer, a partially written array and an absent allocated error slot without content reads. Repeat with deferred release. Reject an unresolved voidable object reference. |
| AUD-08.069 | Trace a derived embedded child and an array of two such children. For each child the base body completes before derived initialisers run. Array arguments are captured once. |
| AUD-08.070 | Compare addr this.children with addr this.children[0] after construction. Require equality. Reject direct extraction before construction in the declaring constructor. LENGTH remains available with a valid receiver. |
| AUD-08.071 | Check empty headerless final root and instance allocator at 1/1 and empty extensible root at 4/4. For a header-bearing base with one u8 and a derived u8 require offsets 4 and 8 and derived size 12. |
| AUD-08.072 | Check signed minimum divided by −1 and its remainder at each width. Expect minimum and zero. Dynamic zero divisors panic. Inspect optimised paths for execution of invalid operations. |
| AUD-08.073 | Multiply f32 values (1 + 2⁻²³) and (1 − 2⁻²³) into a variable, then subtract one in another statement. Require zero even with contraction enabled. Explicit FMA with addend −1 gives −2⁻⁴⁶. |
| AUD-08.074 | Round-trip a live buffer address through usize and remap a compatible aligned subregion; separately attempt an incompatible mapping. Preserve alias visibility for compatible accesses. Incompatible typed mappings are rejected when established statically, otherwise UB at formation. Numerical coincidence alone gives no access authority. Valid independent MMIO mappings remain eligible. |
| AUD-08.075 | Reject an unused external method naming native data in another participating module. Accept separate external address constants naming a method and a data symbol. |
| AUD-08.076 | With a four-byte-aligned layout base, reject forwarding a volatile u32 array member at either offset 1 or 4. Repeat with typed slices and nested arrays. For direct element access reject offset 1 and accept offset 4 under ordinary volatile rules. Preserve empty mapped slices. |
| AUD-08.077 | Assemble multiple copies of an inline template containing numeric local labels. Each branch must resolve within its own copy. Verify distinct operand registers even for equal inputs. |
| AUD-08.078 | Reject an unclosed outer block comment, a nested comment with an unclosed inner level and a documentation comment with unmatched nested delimiters. Accept a line comment ending at EOF. |
| AUD-08.079 | Use explicitly typed f32 operands. Converting −0.9 and 255.9 to u8 gives 0 and 255 respectively. Converting −128.9 to i8 gives −128. For 256.0 to u8, −129.0 to i8 and either infinity to an integer, reject known invalid casts and panic on dynamic invalid casts. In separate tests require `canCast` to return true for the valid cases and false for the invalid cases without panic. |
| AUD-08.080 | Let an effectful method `Probe.read()` return `Array<u8>[32]`. Reject `samples[Probe.read().LENGTH]` for a 32-element array. A valid runtime assignment of that length to a usize evaluates the receiver once. Reject `assert[static](Probe.read().LENGTH == 32);` because the receiver requires runtime evaluation. |
| AUD-08.081 | Apply the corrected L-011.24e and AUD-02.07a–b cases above. Accept otherwise eligible replacement of an entire inline aggregate containing readonly fields through direct `this` in the declaring constructor. Reject the same replacement through an alias. |
| AUD-08.082 | Reject malformed inline substitutions such as `${}`, unterminated assembly blocks and unbalanced register-list braces. Preserve substitution-like text in assembler comments and quoted literals. Verify that standalone assembly receives no Vyr operand substitution before target assembler validation. |

## CV-58 — REV-01 — Layout member access conformance

**Specification:** §5.3, §5.5, §6.1.2–6.1.4, §6.2.3, §7.5–7.9, §14.2, §14.3.1.


Assume otherwise valid types, storage, lifetimes and permissions. Test each rejection independently.

| Case | Probe | Expected outcome |
|---|---|---|
| REV-01.1 | Bind an entire nonvolatile Packet by view and by writable. Read words[0] through either and write through the latter. Extract its address. | Accept. The word is at byte offset 1. No extra padding. |
| REV-01.2 | Bind the tag, words, or words[0] through a named packet or whole-layout binding. Repeat through grouping, rebinding and qualified argument passing. | Reject every member binding, including the byte-aligned tag. |
| REV-01.3 | Select a nested layout field, a member array row and an element of that row. Attempt whole-array slicing, full and empty ranges and a qualified slice return. | Reject member-derived access in each case. |
| REV-01.4 | Iterate words by value, then with view and writable element bindings. Repeat with explicit indices. | Accept value iteration only. Retain bounds and volatile rules where applicable. |
| REV-01.5 | Bind an element of an ordinary array of Packet and slice that array. Select a member through the resulting element and attempt to bind it. | Accept the complete layout and slice. Reject the member binding. |
| REV-01.6 | Copy an eligible member value into a mutable local, then bind the local. Separately explicitly map a suitably aligned member address with compatible type, exact volatility and valid permissions. | Accept both. Ordinary invalid unchecked mappings retain UB. A dynamically misaligned nonempty mapped slice panics with InvalidSliceMapping; incompatible mapped element type follows §7.9, not a representation panic. |
| REV-01.7 | Directly read an aligned volatile u32 array element in a layout. Pass the same member array as qualified access. Repeat with a naturally aligned standalone volatile array. | Preserve the single direct read. Reject forwarding the member array. Accept eligible standalone forwarding. |

## CV-59 — L-019 — Atomic operations conformance (AT)

**Specification:** §4.7, §14.1–14.2, §14.3.1–14.3.3, §14.6, §14.6.1, §14.9–14.10.


These vectors are specification-level expected outcomes, not executed tests. All successful examples assume correctly typed, live, aligned, initialised (unless explicitly testing store initialisation) storage in a qualified software RAM region. Run positive cases at multiple optimisation levels and with LTO, and target-dependent cases on the physical board. Inspect final linked code for unexpected helpers, interrupts masking or accesses outside the selected extent.

| ID | Kind | Scenario | Expected outcome |
|---|---|---|---|
| AT-01 | Compile | Use `Atomic<u32>` as a variable type, instantiate it, extend it, define a user generic or redeclare Atomic/MemoryOrder. | Reject each; valid typed native operation and untyped fence compile. |
| AT-02 | Compile | Exercise each operation in §14.3.1 and target capabilities in §14.6.1 on every supported type and disallowed operation/type cell; test f64/u64/i64/char/enums/references/whole composites. | Accept exactly the supported combinations for the initial profile. |
| AT-03 | Runtime | Start count at 10; add 2, fetchAdd 3, exchange 7, load. | Void; previous 12; previous 15; observed 7. No hidden metadata. |
| AT-04 | Compile | Use load/exchange/fetchAdd/compareExchange as standalone non-discarded expressions; discard void store; discard an eligible fetch result instead. | Reject first two forms; accept explicit discard of a value. |
| AT-05 | Runtime | For each width exercise wrapping add/sub and bitwise and/or/xor and their fetch forms. | Exact-width result, old value returned by fetch, adjacent independently shared fields unchanged. |
| AT-06 | Runtime | CompareExchange succeeds and fails with distinct expected values, including desired equal to the previous value. Force an exclusive-store failure without value mismatch. | Boolean true/false by observation; no spurious false; success counts as a modification even when bits unchanged. |
| AT-07 | Runtime | Float exchange/CAS on +0/-0, identical and different NaN payloads, f32 add/sub/fetch variants. | Bitwise compare semantics; preserve representation where required; arithmetic follows §4.7. |
| AT-08 | Compile | Load through readonly/view; attempt to modify through each; use mutable variable or writable binding. | Load valid; modifications denied; eligible mutable operands accepted. |
| AT-09 | Compile | Pass constant, literal, computed result, getter/setter, volatile scalar, direct layout field/array element. | Reject; no implicit binding, accessor or dropped volatility. |
| AT-10 | Runtime | Use a class field, type member, array index, slice element and qualified binding; index/receiver and value evaluation increment separate counters. Force retries. | Capture address once; each operand/check evaluated once per invocation; correct selected location. |
| AT-11 | Classification | Store to valid mutable uninitialised scalar; load, exchange or CAS before initialisation; invalidate lifetime while evaluating value. | Store establishes value; other uninitialised reads and stale location use UB. |
| AT-12 | Compile | Verify MemoryOrder.SIZE and ALIGNMENT are 1 and the five members convert to u8 values 0–4 in the specified order. Every order/operation combination, omitted order, compile-time enum constant, runtime variable, wrong type, two order arguments to CAS, relaxed fence. Forward an ordinary method parameter as the order, including a constant caller and an inlined method; repeat with fixed-order wrappers and explicit runtime dispatch between allowed compile-time orders. | Exact one-byte enum representation and specified discriminants; exact table acceptance; default seqCst; invalid combinations and direct parameter forwarding diagnosed regardless of inlining; fixed-order wrappers and explicit dispatch accepted. |
| AT-13 | Compile | Use native atomic operation in const/static assertion, capture callable, directly defer, or apply aspect; defer ordinary wrapper. | Reject first five; wrapper follows ordinary callable rules. |
| AT-14 | Classification | Ordinarily initialise before publishing; atomically access aliases; unordered conflicting ordinary access; partial overlapping/incompatible atomic extents; lifetime ends concurrently. | First two valid; latter conflicts UB. |
| AT-15 | Concurrent | One-shot ordinary payload publication using release store and matching acquire load. Repeat replacing acquire by relaxed without additional sync. | Matching acquire publishes payload; relaxed alone does not order conflicting payload access. |
| AT-16 | Concurrent | Release write then contiguous relaxed RMW chain then acquire observing last RMW; repeat with intervening relaxed non-RMW store. | First synchronises with head; second does not via broken release sequence. |
| AT-17 | Concurrent | Exercise all three fence synchronisation patterns in §14.3.2. For fence-to-fence publication repeat with a relaxed load, exchange, successful and failed compareExchange, and void/fetch RMW forms that observe the publication, including the one-time exchange example below. Repeat with no qualifying atomic observation. | Matching observation and sequencing establish synchronisation regardless of whether a read result is returned; no qualifying observation means the fences alone do not synchronise. |
| AT-18 | Concurrent | Two initially zero atomic locations; each context seqCst stores 1 to its own then seqCst loads the other. | Both loads observing 0 prohibited; weaker orderings not promoted. |
| AT-19 | Concurrent | Repeated reads in one context with other writes; same-location alias RMWs; failed CAS after release. | Per-location coherence; no lost RMW changes; failed acquire CAS can synchronise on observed publication. |
| AT-20 | Optimisation | Shared atomic polling, discarded fetch, non-atomic protected payload across atomic handoff and LTO. | Preserve required observable accesses, synchronisation and intentional nontermination; no invariant cached shared poll. |
| AT-21 | Compile/classification | Known-invalid alignment, unsupported operation, unknown address subsequently found invalid; valid aligned mapped scalar. | Compile-time diagnosis when known; invalid dynamic contract UB; valid mapping accepted subject to region. |
| AT-22 | Physical | At 8/16/32-bit widths, interrupt a task executing RMW; nested interrupt also modifies same location; resume. Verify f32 retries with preserved FPU context. | Correct combined results and no spurious strong-CAS failure; no implicit masking/locks; retries may vary. |
| AT-23 | Physical | Exercise accepted operations in each qualified RAM region (including DTCM/OCRAM candidates) and at several optimisation levels. | Require documented support, correct barriers and exclusive semantics, no external atomic-runtime dependency. No claim for DMA/device storage. |
| AT-24 | Physical/performance | Compare representative counter, queue-index, scalar gain and publication operations with equivalent Clang native code. | Inspect assembly and compare latency/code size; no mandated cycle count or bounded retries. |

**AT-17 — Fence-to-fence publication through exchange (L-019.37R).** Assume valid shared `data: u32` and `flag: u32` storage, both initialised to zero before the two contexts execute. This is one-time publication; the producer does not rewrite data on observing flag reset.

```typescript
// Producer
data = 42;
Atomic.fence(MemoryOrder.release);
Atomic<u32>.store(flag, 1, MemoryOrder.relaxed);

// Consumer
if (Atomic<u32>.exchange(flag, 0, MemoryOrder.relaxed) == 1) {
    Atomic.fence(MemoryOrder.acquire);
    var result = data;
}
```

If the exchange observes the producer’s modification, the release fence synchronises with the acquire fence, and result is 42; no data race occurs on data. A consumer that does not observe the publication does not gain this guarantee. Repeat with the other qualifying read forms specified in AT-17; in every positive case arrange that the atomic read observes the publication and is sequenced before the acquire fence.

## CV-60 — Final V1.0 reconciliation: accepted design clarifications and external review amendments

**Specification:** §0.2, §1.2, §2.3, §2.5, §4.1, §4.6–4.7, §5.3, §6.1.3–6.1.4, §7.3–7.9, §8.4, §8.10, §9.9, §10.2–10.7, §11.1–11.2, §11.4–11.6, §12.2.1, §13.1–13.4, §14.1–14.10, Appendix A.

These independent vectors supplement the corrected retained cases above. Amendment labels identify coverage provenance, not independent normative sources. Compile-positive tests require successful validation in an otherwise valid fixture; compile-negative tests require rejection, including when the indicated violation is statically established in unreachable code. Runtime tests describe defined executions; classification-only UB cases are not executed as outcome tests. Where a target contract is required, select a documented supported target/region before running the case. An implementation-defined representation or conditional lowering strategy is inspected against its documentation rather than a guessed byte layout. No new language features or requirements are introduced.

### CV-60.1 Typed storage, address mappings and layout access (VY-01, VY-08, VY-11)

| ID | Kind | Fixture | Expected outcome |
|---|---|---|---|
| FR-TYPE-01 | Compile negative | `var sample: f32 = 1.0; var bits = view u32 at (addr sample);` Repeat with writable mapping, transparent grouping and a known representation-preserving address/usize round trip identifying the same storage. | Reject statically established incompatible mappings even though the two types have identical size and alignment (§7.9). |
| FR-TYPE-02 | Compile negative | Map a live `layout X` as a nominally distinct, equal-size `layout Y`; map a live `Array<u8>[N]` as an incompatible layout; map a live layout as a nonempty `view Slice<u8>` spanning its representation instead of actual u8 constituents. | Reject each when the origin and incompatible target are established. No privileged character/byte alias type or implicit layout overlay (§4.1, §7.9). |
| FR-TYPE-03 | Classification only | Pass a numerical address to a helper without statically identifying the origin, then form an incompatible live typed mapping. Repeat with an incompatible nonempty mapped slice. | UB at formation, even if never read. No mandatory runtime tag, provenance analysis, panic or diagnostic. An empty slice has no typed elements; its independent descriptor representation rules still apply (§6.1.3, §7.9, §13.4). |
| FR-TYPE-04 | Runtime | Map a live f32 using a compatible writable mapping and an independent compatible view; write through one, observe through the other. Also read and write actual compatible constituents through original aggregate and mapped aliases. | Correct alias visibility, no exclusivity assumption. Preserve valid access across optimisation/LTO; equal-sized incompatible aliases not authorised (§4.1, §7.8–7.9). |
| FR-TYPE-05 | Runtime | Establish an eligible writable typed mapping into sufficiently aligned raw `Storage[N]` or a live raw allocator reservation. Initialise through the mapping, then read via a compatible alias. Separately establish an eligible nonempty mapped slice with compatible elements. | Mapping does not read, write, allocate or initialise target contents. Subsequent explicit stores establish values; valid compatible accesses observe them (§7.9, §10.3, §10.5). |
| FR-TYPE-06 | Runtime and classification | Establish f32 in raw storage, then `var[replace] second = writable u32 at (addr region);` with valid extent/alignment, wholly covering the previous value. Write before reading second. Separately classify a read through the retired binding or uninitialised replacement. | Replacement ends old lifetime and does not convert/copy the old bits. New contents initially uninitialised; valid write establishes new value. Stale binding and uninitialised read are UB; replacement never revives earlier aliases (§10.3). |
| FR-TYPE-07 | Compile negative and runtime | Contrast numeric `u32.reinterpret(sample)` for an f32 value with direct incompatible address mapping. After an eligible reinterpretation reassign sample. | Reinterpret accepted: preserves source bits in an independent u32 value, not a live alias; incompatible mapping rejected (§4.6, §7.9). |
| FR-TYPE-08 | Compile and runtime | Form `(writable GpioRegs at GPIO_BASE).DR_SET = mask;` using an otherwise eligible register layout, valid platform mapping and an appropriately qualified field. Repeat with a direct grouped writable scalar mapping and an effectful address expression. | Grouped writable mapping designates storage, not a rebindable slot. Evaluate destination address/selection before RHS once; no implicit destination read; ordinary volatile rules apply. Reject write through grouped view mapping or direct layout-member binding (§5.3, §7.9, §8.4, §14.2). |
| FR-TYPE-09 | Compile and target-conditional runtime | Compile a valid passive typed mapping at raw address zero on a platform that documents accessible storage there; inspect the linked code/IR and, if safe on the selected target, read/write the specified location. Separately attempt class/allocator object at zero. | No spurious non-null assumption or zero-address rejection for valid raw storage. Object at zero is rejected when statically established, otherwise UB on zero-absence target; absence encoding unchanged (§7.7, §9.9, §10.5). |
| FR-TYPE-10 | Compile and classification | Map an aligned layout member address with its compatible type and permissions, then attempt an incompatible type or write through a readonly target via raw address. | Compatible explicit member-address mapping remains eligible; incompatible statically established mapping rejected, otherwise UB. No bypass of readonly protection. Direct layout-member binding prohibition unchanged (§5.3, §7.6, §7.9). |

### CV-60.2 Panic ABI and voidable error storage (DC-02, VYR-02)

| ID | Kind | Fixture | Expected outcome |
|---|---|---|---|
| FR-PAN-01 | Compile and target image | Query and inspect compiler-provided PanicInfo on Teensy; access reason, location, message and messageLength through handler parameter. Separately attempt to write each field. | Readonly fields: PanicReason, address, address, usize respectively, offsets 0/4/8/12, size 16, alignment 4. Reject field writes (§11.6, §14.6). |
| FR-PAN-02 | Native harness and runtime | Call retained `__vyr_panic(reason: u32, location: address): never` from native caller with valid codes and nonzero, then zero location; separately exercise unknown code. Repeat implicit checked runtime panic through Vyr. | Two-argument ABI maintained; corresponding reason (unknown code becomes Unknown), available code location or zero, message=0/messageLength=0. Handler receives PanicInfo and never returns (§11.6, §14.9). |
| FR-PAN-03 | Runtime and image | Independently raise `Panic.raise("A\0\u{E9}");` and `Panic.raise("");`; inspect retained literal bytes and handler-visible fields in a controlled harness. | Explicit reason. Nonempty message readable at retained static address, byte length 4, bytes 41 00 C3 A9 (hex), no NUL terminator required; empty literal length 0. Location is a target code address or 0 if unavailable. No hidden runtime String construction or cleanup (§11.6, §14.9). |
| FR-PAN-04 | Link and optimisation | Link an implicit-check library and an explicitly panicking library with one executable handler. Compare multiple optimisation levels including LTO. | Both reach designated handler; implicit two-argument boundary remains compatible with foreign caller, explicit UTF-8 diagnostic bytes and length preserved. No mandatory extra message arguments at implicit check sites or particular explicit entrypoint (§11.2, §11.6, §14.10). |
| FR-ERR-01 | Runtime | Declare a complete error E whose first identifier is zero; construct E.Zero() with data zero. Establish one voidable E slot as absent and another with this legitimate error. Test presence and transfer between compatible voidable slots and parameters. | Both states distinguishable; present error retains zero identifier and data. No all-zero sentinel requirement for complete errors (§11.4, §11.5.1). |
| FR-ERR-02 | Compile / linked ABI | Use voidable complete-error fields and parameters across separately compiled compatible components; inspect documented representation and completion handling. Separately attempt direct addr/view/writable on a voidable error slot or parameter, including after presence test. | Compatible representation and calling convention, may differ in size/alignment from E. Reject direct access forms even after test. No fixed tagged size required; incompatible ABI must not silently link (§11.2, §11.4). |
| FR-ERR-03 | Compile | Attempt independently voidable complete-error array or slice element; repeat with eligible ordinary E array and voidable object reference element. | Reject voidable E collection element; accept otherwise eligible ordinary E and voidable object reference collection. Existing slot/parameter exception does not extend to collection elements (§6.1.1, §11.4). |

### CV-60.3 Relocations, static storage and allocation (VYR-01, VYR-04, VY-18, DC-06)

| ID | Kind | Fixture | Expected outcome |
|---|---|---|---|
| FR-STATIC-01 | Image and platform startup | Declare explicitly uninitialised static fields with no section parameter; inspect emitted placement and platform copy/zero ranges, instrument startup writes. | Compiler uses documented implementation-defined section(s) excluded from startup initialisation. No initialisation or implicit clearing; no promised retained value across reset (§7.4, §14.8). |
| FR-STATIC-02 | Image and platform classification | Repeat with explicit valid custom non-initialised section. Separately configure that section to be zeroed by startup. | Valid custom placement preserves no-initialisation guarantee. Conflicting platform configuration does not conform; explicit section does not waive the guarantee (§10.4, §14.8). |
| FR-RELOC-01 | Compile / link | In a valid static class create two static passive descriptor values with address fields initialised to `addr Ring.b` and `addr Ring.a` respectively; a field target is declared later. Use valid access and completed types. | Forward symbolic address and circular relocation accepted; final addresses identify corresponding storage. No implicit runtime initialisation or cyclic evaluation (§7.3–7.4, §13.3, §14.8). |
| FR-RELOC-02 | Compile negative | Contrast forward address-only reference with forward constant value dependency, cyclic value dependencies, and cyclic representation dependence (including through a skipped arm). | Reject forward value dependency and value/representation cycles. Address-only exception does not admit local forward declarations or incomplete representation (§13.3–13.4). |
| FR-RELOC-03 | Compile / link | Use a declared external linker address constant in a valid static address array or vector-table record. Separately require its unresolved address as an immediately known numeric extent; provide an unresolved retained external dependency. | Eligible relocation accepted without content load; reject required immediate unresolved value and unresolved retained link dependency (§7.3, §13.1, §14.8). |
| FR-ALLOC-01 | Compile negative / classification | Language-managed raw acquisition with statically known zero capacity or invalid placement alignment; runtime zero capacity through a valid allocator; direct call to allocate with zero size or non-power-of-two alignment. | Reject statically invalid language-managed requirements. Runtime-invalid managed request and invalid direct call are UB, not AllocationError; diagnostics for invalid direct calls optional even if established (§10.5–10.6). |
| FR-ALLOC-02 | Runtime | Instrument allocator; valid positive size/alignment request cannot be satisfied. Compare successful aligned allocation and valid nested suballocation from backing region. | Recoverable AllocationError preserving live allocations/invariants, no pending initialiser/constructor argument evaluation on failure. Success yields stable contiguous valid raw reservation of at least requested capacity with required alignment; suballocation allowed (§10.5–10.6). |
| FR-ALLOC-03 | Classification | Success returns insufficient capacity, misaligned address, overlapping independently live allocation or invalid backing lifetime. | Contract violation UB, not recoverable failure or mandatory check. Distinct valid hierarchical suballocations do not violate the parent backing contract (§10.5). |
| FR-ALLOC-04 | Runtime | Interrupt successful allocator-backed initialisation by recoverable failure or normal control transfer after capture; compare failure before acquisition and panic. | Applicable inner defers, exactly one deallocate of captured base, then outer cleanup on abandonment after success. No deallocation for failed acquisition; panic runs no cleanup (§10.6, §11.6). |

### CV-60.4 Assembly, dispatch and linked ABI (DC-03, DC-05, DC-07, VYR-03, VY-10)

| ID | Kind | Fixture | Expected outcome |
|---|---|---|---|
| FR-ASM-01 | Runtime / IR | Execute inline asm with no outputs, then unused outputs and unused inputs with observable evaluation. Repeat with multiple distinct executed blocks and unreachable block, including LTO. | Executed assembly inherently volatile; preserve execution count, input effects and communication, order relative to other observable assembly/volatile effects. Unreachable block may be removed. No implicit memory barrier solely from volatility (§14.7, §14.3.3). |
| FR-ASM-02 | Runtime / machine code | Direct eligible volatile scalar input, output and inout in one or separate blocks; instrument accesses and effectful destination evaluation. Use legal width/alignment. | Input one volatile read during preparation. Output no implicit destination read, one volatile write on normal completion. Inout one volatile read then one write. Evaluate preparation and destinations once in textual order; writeback textual order, no reevaluation (§8.10, §14.2, §14.7, §14.9). |
| FR-ASM-03 | Compile and machine code | Use equal-valued inputs, an output written before all inputs are consumed, inout, and overlapping s/d register aliases and clobbers in independent valid and impossible allocation fixtures. | Distinct named operands use nonoverlapping registers/aliases and no clobber overlap. Earlyclobber or equivalent lowering; tied inout. Reject impossible allocation rather than weaken contract. No extra source modifier (§14.7). |
| FR-ASM-04 | Compile / runtime | Preparation transfers control or panics before assembly; compare ordinary completion with output and inout destinations that overlap as storage locations (not registers). | No assembly execution when preparation abandons operation. On normal completion capture destinations once, write back in textual order; overlapping storage writes preserve that order (§8.10). |
| FR-VOL-01 | Compiler output and target, classification | Through a valid dynamically addressed layout of natural alignment 1, read/write an aligned volatile u32 field. Separately supply guaranteed-invalid compiler placement, and classify dynamically misaligned unchecked access. | Single 32-bit access lowered with required operation alignment; do not split or widen, no stronger implicit requirement. Statically established invalid placement rejected; dynamic unchecked misalignment UB (§5.2, §14.2, §14.9). |
| FR-ABI-01 | Compile / image | Compare extensible, derived, final interface implementation and headerless standalone final classes, with multiple virtual and interface calls from unknown concrete receivers. Inspect documented metadata. | Exactly one pointer-sized header at offset zero where required; shared immutable dispatch-only descriptor, identifiable sections, no size/alignment/release fields. Class and interface dispatch O(1); no fixed dense table or signed anchor requirement (§9.9). |
| FR-ABI-02 | Separate component/link | Combine compatible Vyr components with consistent value/object layouts, dispatch metadata, callable representations, completion encodings and calling conventions. Repeat independently with deliberately incompatible configuration in each relevant category. | Accept compatible combination; reject incompatible combination, no silent mixing. Stable cross-version private ABI not required; independently validate native boundary compatibility (§11.2). |

### CV-60.5 Access arguments and formal grammar (DC-04, VYR-05, VY-12, VY-18)

| ID | Kind | Fixture | Expected outcome |
|---|---|---|---|
| FR-GRAM-01 | Compile | Compare `var x = new T() on pool failed { return void; };` in an eligible void method with a standalone typed passive acquisition on the same provider. Repeat with two acquisition clauses for the same reservation. | Accept eligible construction and standalone acquisition with appropriate handlers. Construction consumes its own clause, not an extra enclosing variable acquisition; reject duplicate provider clauses (§10.2, §10.6, Appendix A.5–A.6). |
| FR-GRAM-02 | Compile / evaluation | Resolve a failable allocator-producing call inside grouped provider expression with its own handler; append an acquisition handler. Compare an unparenthesised trailing failed handler and `new T() on Memory.local` followed by eligible result postfix selection. | Grouped handler belongs to provider, unparenthesised trailing failed handler belongs to acquisition; resolve provider before allocation. Intrinsic provider ends after Memory.local/Memory.static, result postfix applies to constructed result (§10.6, Appendix A.5–A.6). |
| FR-GRAM-03 | Compile | Supply ordinary view/writable parameter with explicit corresponding access expression, then forward the existing parameter explicitly. Compare bare value argument, bare binding forwarding and implicit writable-to-view forwarding. Test direct and static callable-reference invocation. | Accept explicitly compatible arguments and explicit permission reduction; reject all implicit formation or forwarding. The ordinary access parameter cannot be rebound in callee (§4.1, §7.8, §11.1–11.2). |
| FR-GRAM-04 | Compile / runtime | Supply eligible qualified slice using explicit access mode, forward a slice with explicit mode, and rebind slice parameter in callee. Compare bare descriptor forwarding. Repeat eligible constructor, setter and signal emission. | Explicit compatible forms accepted; bare implicit formation/forwarding rejected. Callee slice rebind does not affect caller descriptor. Direct explicit mapping or literal-backed view expresses its own access mode (§6.1.3, §11.1, §12.2). |
| FR-GRAM-05 | Compile | In an ordinary class use `signal[static, capacity: 4]` and `signal[capacity: 4, static]` in independent otherwise eligible declarations. Try duplicate flags, duplicate/missing capacity, zero capacity and ineligible static flag. | Either order equivalent; reject duplicate/missing/invalid/incompatible parameters. No change to dispatch, state or publisher authority (§2.3, §12.2.1, Appendix A.2). |
| FR-GRAM-06 | Compile / runtime | Valid collection `.forEach((item) { return void; });`; compare missing terminator and a transfer attempting to escape enclosing method. | Require semicolon, return void advances to next element, reject escaping transfer. No conversion to ordinary loop or callable (§2.5, §6.1.4, Appendix A.5). |
| FR-GRAM-07 | Compile | Exercise positive/negative forms represented in Appendix A: mandatory versus optional lists, parameter order/duplicates, specialised intrinsic forms, postfix handler grouping/order, full-expression mapping operands and terminating semicolons. | Apply both the formal productions and their contextual restrictions; parser strategy and diagnostic wording not prescribed. No acceptance merely because a broad grammar production matches a semantically invalid form (§2, §8, §10.6, §11, Appendix A). |

### CV-60.6 Devices, stack and floating-point environment (VY-02, VY-14, VY-19, DC-08)

| ID | Kind | Fixture | Expected outcome |
|---|---|---|---|
| FR-MMIO-01 | Target-conditional / image | Two software contexts independently issue documented eligible volatile scalar write-one-to-set operations to the same device register with nonconflicting masks, where the target documentation explicitly permits concurrent accesses. | Not a language data race under the device contract. Preserve each access width/count/order as required; no implicit interrupt masking, lock or language atomic fence. Verify observed device effects against the selected hardware contract (§14.1–14.2, §14.4). |
| FR-MMIO-02 | Classification | Contrast conflicting unordered ordinary volatile RAM accesses, accesses to a DMA buffer, and device-register accesses where the documented contract requires synchronisation that was omitted. | No device exception from volatility or numerical mapping alone. Ordinary RAM races remain UB; conflicting DMA access violates applicable handoff; unsupported unordered register access receives no MMIO exemption. No mandatory runtime detector (§14.1, §14.5). |
| FR-MMIO-03 | Classification / compiler output | Read-modify-write on a device control register whose contract requires exclusion for the sequence; separately publish ordinary RAM before enabling an interrupt. | Device exception does not make RMW sequence indivisible or synchronise ordinary payload. Use required platform protocols, compiler and processor barriers as applicable; volatile enable write alone is insufficient. No inserted implicit lock or memory barrier (§14.1, §14.3.3, §14.4–14.5). |
| FR-STACK-01 | Classification | Exhaust available execution stack through recursion, large local storage or calls/arguments. | UB; not mandated panic or AllocationError, and no required language runtime exhaustion check. Platform may provide detection and containment (§10.2, §11.6). Do not execute an uncontrolled overflow as an expected-outcome test. |
| FR-FP-01 | Runtime / physical target | Establish selected strict FP environment before first FP-dependent path, execute rounding/subnormal/NaN probes and explicit FMA before and after interrupt/context-switch activity using the platform's valid preservation protocol. Repeat supported opt-in configurations separately. | Selected semantics preserved, no language-generated configuration/context management. Verify platform responsibility for actual state where applicable. Existing Teensy native hard-float ABI unchanged (§4.7, §14.6, §14.8). |
| FR-FP-02 | Conditional implementation review | If a future documented target without hardware FP is implemented, exercise the same eligible arithmetic and constant-evaluation fixtures through supported freestanding software lowering. | Match selected FP semantics; no hardware FPU dependency required by the language. No requirement to supply a no-FPU backend in V1; freestanding helper constraints apply and target ABI is profile-specific (§4.7, §14.6). |
| FR-VERIFY-01 | Compiler, link and physical target review | Run positive/negative vectors, defined runtime effects, ABI/link and target-dependent cases at available optimisation levels and with LTO. Inspect final linked image for representation errors, section/retention defects, unexpected dependencies and prohibited fallbacks; review documented platform capabilities. | Actual evidence required before claiming conformance. Evaluate hardware guarantees on target, particularly volatile width, MMIO protocol, atomics and startup; use AT-21–AT-24 independently. Timing/code-size comparisons informative, no invented cycle thresholds. No outcome or diagnostic required for UB-only cases (§14.6.1, §14.10). |

### Amendment coverage index

| Accepted amendment | Primary coverage |
|---|---|
| DC-01 — Native atomics | CV-59 AT-01–AT-24; FR-VERIFY-01 |
| DC-02 — PanicInfo and diagnostic availability | HW-PAN-01–04; FR-PAN-01–04 |
| DC-03 — Descriptor layout implementation-defined | IF-R04; ABI-D01–D11; FR-ABI-01 |
| DC-04 — Formal grammar reconciliation | CV-14; AUD-01, AUD-08, REV-01 vectors; FR-GRAM-01–07 |
| DC-05 — Observable assembly execution | HW-ASM-01–05; FR-ASM-01–04 |
| DC-06 — Allocator validity and failure | ERR-19–25; FR-ALLOC-01–04 |
| DC-07 — Compatible internal ABI | ABI-D11; FR-ABI-02 |
| DC-08 — Target verification obligations | CV-52; AT-21–24; FR-VERIFY-01 |
| DC-09 — Generics excluded from V1 | CV-47 GEX-01–09; AT-01 |
| VYR-01 — Uninitialised static storage | HW-BOOT-01; FR-STATIC-01–02 |
| VYR-02 — Voidable error representation | FR-ERR-01–03 |
| VYR-03 — Inline assembly operands | FR-ASM-02–04 |
| VYR-04 — Relocatable static address dependencies | FR-RELOC-01–02 |
| VYR-05 — Acquisition disambiguation | FR-GRAM-01–02 |
| VY-01 — Strong typed storage and aliasing | CV-16, AUD-08.074, REV-01.6; FR-TYPE-01–07, 10 |
| VY-02 — Shared MMIO register contract | HW-MEM-01; FR-MMIO-01–03 |
| VY-08 — Direct grouped mappings | FR-TYPE-08 |
| VY-10 — Volatile lowering alignment | HW-VOL-05; FR-VOL-01 |
| VY-11 — Raw address zero | ABI-R03–05; FR-TYPE-09 |
| VY-12 — Explicit access arguments | FR-GRAM-03–04 |
| VY-14 — Stack exhaustion | FR-STACK-01 |
| VY-18 — Editorial inconsistencies | FR-GRAM-05–06; FR-RELOC-03 |
| VY-19 — Platform-neutral FP environment | FR-FP-01–02 |

