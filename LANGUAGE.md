# Vyr Language Specification

**Version:** 1.0 (Consolidated Normative Specification)\
**Tooling conventions:** `.vyr` source files, `vyrc` compiler, `Core` standard library.

---

## Contents

| Chapter    | Subject                                                                          |
| ---------- | -------------------------------------------------------------------------------- |
| 0          | [[#0. Specification Authority and Conformance]]                                  |
| 1          | [[#1. Language Charter and V1 Boundaries]]                                       |
| 2          | [[#2. Lexical Structure and Syntax Conventions]]                                 |
| 3          | [[#3. Modules, Imports and Visibility]]                                          |
| 4          | [[#4. Type System and Primitives]]                                               |
| 5          | [[#5. Composite Data and Enumerations]]                                          |
| 6          | [[#6. Native Collections and Text]]                                              |
| 7          | [[#7. Variables, Scope, Access and Addresses]]                                   |
| 8          | [[#8. Expressions, Evaluation and Control Flow]]                                 |
| 9          | [[#9. Classes, Interfaces and Object Model]]                                     |
| 10         | [[#10. Storage Providers, Allocators, Release and Memory Safety]]                |
| 11         | [[#11. Callables, Voidability, Errors and Panic]]                                |
| 12         | [[#12. Compile-Time Aspects and Signals]]                                        |
| 13         | [[#13. Compile-Time Evaluation and Static Assertions]]                           |
| 14         | [[#14. Hardware, Concurrency and Initial Target Profile]]                        |
| Appendix A | [[#Appendix A — Consolidated Formal Grammar (EBNF)]]                             |
| Appendix B | [[#Appendix B — Language Vocabulary]]                                            |
| Appendix C | [[#Appendix C — Deliberate V1 Exclusions and Deferred Features (Non-Normative)]] |

---

## 0. Specification Authority and Conformance

`LANGUAGE.md` is the authoritative specification of the Vyr V1 language. Its primary audience is compiler implementers, language designers, and development agents. Companion guides and existing compiler behaviour MUST NOT override this document.

### 0.1 Normative Vocabulary

| Term | Meaning |
| --- | --- |
| **MUST / MUST NOT** | Required or prohibited for conformance. |
| **SHOULD / SHOULD NOT** | Recommendation, not an unconditional requirement. |
| **MAY** | Permitted implementation choice. |
| **UNSPECIFIED** | The language deliberately leaves the outcome unconstrained; no documentation obligation is implied. |
| **IMPLEMENTATION-DEFINED** | The language permits a choice that the implementation MUST document. |
| **UNDEFINED BEHAVIOUR (UB)** | The language imposes no behavioural requirements on an execution violating the stated precondition. No diagnostic or runtime detection is required. |
| **DEFERRED** | Outside the V1 feature set; recorded in Appendix C with no implied commitment to a future design. |

### 0.2 Reading and Conformance Rules

* **Normative vs. Informative:** Chapters 2–14 and Appendix A (including declarative tables and prose) are normative. Chapter 1 is informative design rationale except for its binding exclusion of user-defined generics (§1.2). Appendix B is a vocabulary index; Appendix C is informative. Blockquotes labeled **Note (Informative)** contain rationale, lowering guidance, or non-binding engineering preferences.
* **Failure Categories:**
  * A **compilation error** means the compiler MUST reject the program. Diagnostic wording is unspecified unless explicitly stated.
  * A **panic** denotes non-returning, non-recoverable runtime failure where specified (§11.6).
  * **Compilation errors, panics, recoverable failures, and UB are distinct and not interchangeable.** Optional compiler diagnostics MUST NOT change accepted language semantics.
* **Optimisation:** An implementation MUST preserve all observable semantics across optimisation levels. Program validity and mandatory diagnostics MUST NOT depend on optimisation.
* **Example Conventions:** Code snippets are independent and may assume surrounding eligible declarations. Standalone executable snippets are method-body fragments, not module-level statements; when a snippet mixes named type declarations and executable statements, the named declarations are module-level and the executable portion is a separate method-body fragment unless stated otherwise.

---

## 1. Language Charter and V1 Boundaries

### 1.1 Design Principles (Informative)

Vyr is a native systems programming language with TypeScript-inspired readability, targeting freestanding embedded software (including real-time operating systems and audio DSP) without inheriting JavaScript or TypeScript runtime semantics.

* **Explicitness over brevity:** Prefer code whose intent and costs are directly visible. Avoid hidden allocation, hidden cleanup, implicit application initialisation, and hidden algorithmic work.
* **Concrete declarations and explicit abstraction:** Programmers express shared behaviour through methods, composition, single inheritance, nominal interfaces, and restricted compile-time aspects (§12.1). A reader can determine a declaration's member contracts without supplying hypothetical types.
* **Separation of semantic responsibilities:** Distinct concepts use distinct constructs even when machine representations coincide: `type` (logical data), `layout` (exact physical representation), `class` (state and behaviour), `address` (raw numerical location), `view`/`writable` (typed storage access bindings), and object references.
* **Safety through design, rather than analysis:** Vyr V1 enforces declared type, access, and runtime bounds/conversion guarantees, but does not mandate a borrow checker, lifetime proofs, or provenance tracking. Where straightforward language rules cannot guarantee correctness, responsibility remains with the programmer.
* **Explicit recoverable failure:** Successful absence (`voidable`) and recoverable failure (`failable: E`) are declared independently and handled explicitly at call sites. Fatal `Panic` bypasses recovery.
* **Class-centric execution:** All executable function implementations belong to classes or dedicated allocators. Module-level runtime variables and standalone functions are prohibited.
* **Hardware mechanisms, not hardware policy:** Vyr provides access to target machine capabilities; peripheral configuration, interrupt policy, startup, and scheduling belong to platform libraries, operating systems, and applications.

> **Note (Informative):** LLVM native code generation and Teensy 4.1 (Cortex-M7) are the initial engineering targets (§14.6), not a mandate to expose LLVM semantics or a particular internal representation.

### 1.2 Exclusion of User-Defined Generics (Normative)

Vyr V1 has no user-defined generic declarations, applications, constraints, or specialisations. The compiler MUST reject user-declared type parameter lists and generic extent or value parameter lists on every declaration category, including classes, types, layouts, interfaces, allocators, enumerations, errors, methods, constructors, and aspects. A user-defined name cannot acquire type arguments or extent arguments through use.

The notation `Array<T>[N]`, `Slice<T>`, `String[N]`, and `Storage[N]` describes four compiler-recognised constructs governed by Chapters 6 and 10. In this specification, `T` stands for an eligible element type and `N` for the applicable extent or capacity expression; these placeholders introduce no source-language parameter declarations. `Atomic<T>` is a compiler-recognised native operation qualifier and `Atomic.fence` is its untyped operation (§14.3), not a generic application or storage type. For `Atomic<T>`, T is the exact eligible scalar storage type.

Ordinary method and constructor parameters, constant expressions, definition parameters, and compile-time aspect configuration retain their respective rules. In particular, a configured aspect may use a configuration constant as a native array extent; this creates no user-defined type family.

---

## 2. Lexical Structure and Syntax Conventions

### 2.1 Source Encoding and Whitespace

* **UTF-8 Encoding:** Every source file MUST be well-formed UTF-8 throughout, including comments and raw assembly blocks. The compiler MUST reject malformed UTF-8 sequences and MUST NOT perform Unicode normalisation.
* **BOM:** The lexer MUST consume at most one optional UTF-8 BOM (`U+FEFF`) at byte offset zero. A second BOM is not whitespace. Within comments and text literals, `U+FEFF` follows ordinary character rules.
* **Whitespace:** Outside text literals and raw assembly, space (`U+0020`), horizontal tab (`U+0009`), carriage return (`U+000D`), and line feed (`U+000A`) separate tokens. Count `CRLF` as one line break. Indentation MUST NOT affect syntax.
* **Comments:** The lexer MUST recognise line comments (`// ...`, ending at a line break or EOF), block comments (`/* ... */`), and documentation comments (`/** ... */`). Block and documentation comments MUST nest and MUST close at every depth. Comments separate tokens.

### 2.2 Tokens, Delimiters and Boundaries

* **Longest Match:** At a token boundary outside literals and raw assembly, recognise comment openers first and otherwise the longest applicable operator or delimiter, including prohibited compound assignments (`+=`, `-=`, etc.) and increment/decrement (`++`, `--`) for rejection.
* **Identifier Boundary:** Consume the longest ASCII identifier matching `[A-Za-z_][A-Za-z0-9_]*` before exact, case-sensitive keyword classification. Unicode identifiers MUST be rejected in V1.
* **Number Boundary:** Reject an ASCII identifier continuation immediately following a numeric literal unless consumed as part of that literal (such as a valid exponent). Preserve range delimiters (`..`). Comments separate tokens.
* **Angle Brackets and Ranges:** Consecutive closing angle brackets (`>>`) in a syntactic type-argument context MUST be interpreted as the necessary closing delimiters without requiring intervening whitespace; ordinary shift expressions retain `>>`. `..` is the range delimiter in eligible indexing contexts (`1..4` tokenises as `1`, `..`, `4`, not a floating literal).
* **Native Atomic Syntax:** Recognise only the typed `Atomic<T>.operation(location, ...)` and untyped `Atomic.fence(...)` native invocation forms (§14.3, Appendix A.6). Parse T in a type-argument context; this syntax grants no general generic invocation, overloading, or default-argument facility.
* **Text Literals:** Double-quoted text literals (`"..."`) are a single lexical construct interpreted in context: `char`, `String[N]`, literal scalar sequences, literal-backed `view Slice<char>`, module paths (§3.4), section names (§2.3), native linker symbols (§14.8), assembly clobber names (§14.7), and diagnostic metadata (§11.6, §13.5). Single-quoted literals MUST be rejected. Escape processing follows §6.2.2.
* **`void` Marker:** `void` is a reserved return-type spelling, postfix handler introducer, and context-specific absence marker—not a general expression or storable value. Direct absence-marker positions are: `return void;`, eligible voidable slot/collection-element initialisation and assignment, eligible voidable arguments (including setters and `.fill(void)`), and presence comparisons (`== void`, `!= void`). `discard void`, `yield void`, inferred declarations from `void`, and direct `void` ternary branches MUST be rejected.

### 2.3 Definition Parameters

Definition parameters configure declarations using a square-bracket list immediately following the declaration keyword: `keyword[param1, param2: value]`.

* **Syntax:** Entries are comma-separated bare flags or `name: value` pairs. Trailing commas are prohibited. Each recognised flag MUST appear without a value; each value-bearing parameter MUST supply its required value form. Parameter order has no semantic significance, except that entries within a list-valued `aspect` parameter are ordered (§12.1). Duplicate, unknown, incompatible, or conflicting parameters MUST cause a compilation error.
* **Empty Lists:** An empty definition list (`[]`) is equivalent to omission only where an optional list is admitted: `class`, `allocator`, `var`, `new`, method and interface member `function`, and callable-reference `function` types. External address constants (`const[extern: "..."]`), signals (`signal[capacity: ...]`), and static assertions (`assert[static]`) require nonempty lists. Ordinary constants, `interface`, `type`, `layout`, `enum`, `error`, `constructor`, `aspect`, hooks (`before`/`after`), and `release` admit no definition list.
* **Section Names:** The value of `section` MUST be one double-quoted text literal (not a named constant, grouped expression, or runtime string), decoded under §6.2.2 and validated as nonempty printable ASCII without whitespace (§14.9).
* **Trailing Commas (General Rule):** A trailing comma before a closing delimiter is permitted only where expressly allowed: named import lists (§3.3) and error identifier lists (§11.5).

#### Definition Parameter Inventory

| Declaration Category | Accepted Parameters |
| --- | --- |
| `class` | `static`, `abstract`, `final` (mutually exclusive) |
| `signal` | Mandatory `capacity: expr`; optional `static` in ordinary classes |
| `var` | `static`, `voidable`, `alignment: N`, `section: "name"`, `native: "name"`, `replace`, `embedded` (context-restricted) |
| `allocator` | `static` |
| `new` | `section: "name"` (persistent construction only) |
| Method `function` | `static`, `inline`, `noinline`, `extern: "name"`, `native: "name"`, `asm`, `aspect: app-or-list`, `section: "name"`, `entry`, `panic`, `failable: E`, `voidable`, `get`, `set`, `abstract`, `override`, `final` (see §11.1 compatibility matrix) |
| Callable-reference `function` | `voidable`, `failable: E` |
| Interface member `function` | `get`, `set`, `failable: E` (methods only), `voidable` (context-restricted) |
| `assert` | Mandatory `static` mode only (`assert[static]`) |
| `const` | `extern: "name"` only for a linker address constant (§14.8) |
| `interface`, `type`, `layout`, `enum`, `error` | None |

Semantic static membership requires explicit `static` on static fields, methods, and signals of ordinary classes. Eligible members of `class[static]` and `allocator[static]` are implicitly static and MUST NOT specify `static`. Class constants are inherently static and MUST NOT specify `static`.

### 2.4 Identifier Classification

* **Reserved Keywords (MUST NOT be used as ordinary identifiers):**
  * Declarations & qualifications: `import`, `export`, `var`, `const`, `class`, `interface`, `allocator`, `aspect`, `signal`, `type`, `layout`, `enum`, `readonly`, `volatile`, `public`, `private`, `protected`, `padding`.
  * Callable & object operations: `function`, `constructor`, `this`, `extends`, `implements`, `super`, `new`, `construct`, `on`, `release`, `defer`, `asm`.
  * Control flow & failure: `if`, `else`, `switch`, `case`, `default`, `while`, `for`, `break`, `continue`, `return`, `fail`, `failed`, `yield`, `discard`.
  * Storage, conversions & special forms: `assert`, `view`, `writable`, `addr`, `at`, `as`, `void`, `never`, `uninitialized`, `true`, `false`.
* **Contextual Keywords (valid as ordinary identifiers outside their specific grammatical roles):** `static`, `abstract`, `final`, `inline`, `noinline`, `native`, `extern`, `entry`, `panic`, `voidable`, `get`, `set`, `override`, `error`, `failable`, `from`, `before`, `after`, `alignment`, `section`, `replace`, `embedded`, `capacity`, `length`, `input`, `output`, `inout`, `clobber`.
* **Protected Compiler-Provided Type and Intrinsic Qualifier Names:** Primitive type names (`u8`–`u64`, `i8`–`i64`, `f32`, `f64`, `boolean`, `char`, `address`, `usize`, `isize`), `Array`, `Slice`, `String`, `Panic`, `PanicInfo`, `PanicReason`, `AllocationError`, `SignalError`, `Storage`, `Memory`, `Atomic`, and `MemoryOrder` MUST NOT be redeclared as user-defined types or conflicting intrinsic names, or used as local import aliases for type declarations (§3.3). They need not be lexer-level keywords.
* **Protected Intrinsic Member Names:**
  * Reject any user-declared type-qualified member whose name is supplied by that type's intrinsic interface (`SIZE` and `ALIGNMENT` on `type`/`layout`/`enum`/`error`; `offsetOf` on `type`/`layout`; `canCast` on `enum`). A distinct instance-only field may retain such a name where otherwise eligible.
  * `SIZE`, `ALIGNMENT`, `OBJECT_SIZE`, and `OBJECT_ALIGNMENT` MUST NOT be declared as user-defined member names in any `class`, `interface`, or `allocator` declaration (§9.9).
* **Ordinary Identifiers:** Words such as `null`, `fill`, `let`, `link`, `symbol`, `naked`, `destroy`, `destructor`, `virtual`, and `aspects` are not reserved in V1.

### 2.5 Declaration Qualifiers and Statement Termination

* **Qualifier Ordering:** Where member accessibility applies, exactly one accessibility modifier (`public`, `private`, `protected`) MUST appear first, before storage qualifiers and the declaration keyword. At an eligible storage qualifier position, `readonly` and `volatile` MAY appear in either order, at most once each; duplicates and incompatible combinations MUST be rejected. In a qualified access type or explicit mapping, the access mode (`view` or `writable`) MUST precede `volatile` (if applicable), followed by the storage type (e.g., `writable volatile u32`).
* **Termination:**
  * Semicolon required: variable, constant, composite/class field, `padding`, `assert[static]`, `import`, `signal`, bodyless `extern`/`abstract`/interface method or accessor declarations, and non-braced executable statements, including the `.forEach(...);` iteration statement.
  * No trailing semicolon: method/constructor/hook implementations, `class`, `interface`, `allocator`, `aspect`, `type`, `layout`, `enum`, `error`, and braced control-flow statements.
  * Standalone empty statements (`;`) MUST be rejected.
  * Postfix `void` and `failed` handlers have no independent terminator; the enclosing statement determines termination.

---

## 3. Modules, Imports and Visibility

### 3.1 Module Model

* **Source Unit:** One `.vyr` source file defines exactly one module and one top-level declaration scope. A module creates no runtime object.
* **Module Contents:** A module consists of zero or more `import` declarations, followed by zero or more module-level declarations and non-exported `assert[static]` items interleaved in any order.
* **Permitted Module Declarations:** `class` (including `static`, `abstract`, `final`), `interface`, `allocator` (including `static`), `type`, `layout`, `enum`, `error`, `aspect`, and `const` (including `const[extern: "..."]`). Module-level runtime variables (`var`), executable statements, and standalone functions MUST be rejected.
* **Unified Namespace:** Module declarations and local names introduced by imports share a single namespace. Duplicate local names across categories MUST be rejected.
* **Nominal Identity:** Independent declarations in different modules are distinct even if their names and definitions match.
* **Empty Modules and Explicit Dependencies:** A module may be empty. No file gains access to declarations by sharing a directory, root, or compilation; all external source names require explicit imports. Compiler-provided intrinsics remain available without imports. There are no implicit standard library imports.

### 3.2 Declaration Visibility and Exports

* **Private by Default:** A module declaration without `export` is module-private. Importing a non-exported declaration MUST be rejected.
* **Export Syntax:** Place `export` immediately before the declaration keyword (e.g., `export class[static] Clock`). Module-level `public`, `private`, and `protected` modifiers MUST be rejected. Individual class members, enum members, error identifiers, and static assertions cannot be exported separately.
* **Named Exports Only:** Each export retains its declaration name. Default exports, separate export lists, export-side renaming, and re-exports of imported declarations MUST be rejected.
* **Visible Contract Exposure:** Every type required to express an externally accessible contract MUST itself be externally accessible. Check recursively through public and protected fields, methods, parameters, results, properties, signals, accessible constructors, callable signatures, declared failure types, exported interfaces, exported composite members, exported constant types, exported aspect configuration parameters, and native container type arguments. Every direct base class and implemented interface of an exported class MUST be externally accessible.
* **Implementation Privacy:** Private fields, initialisers, method and constructor bodies, failure handlers, aspect hook implementations (including internal hook state), and constant calculations may use module-private declarations. Inlining or constant folding MUST NOT grant source-level visibility.

### 3.3 Named Imports and Local Aliases

```text
import-declaration ::= "import" "{" import-item ("," import-item)* ","? "}" "from" module-path ";"
import-item        ::= identifier ("as" identifier)?
```

* **Placement:** All `import` declarations MUST precede the first non-import declaration or static assertion. Local or late imports MUST be rejected.
* **Named Imports:** The import list MUST be nonempty and MAY include a trailing comma. Each imported name MUST denote an `export`ed declaration in the target module, even if unused. Wildcard, namespace, default, dynamic-path, and side-effect-only imports MUST be rejected.
* **Local Aliases:** `Name as LocalName` binds `LocalName` in the importing module to the original declaration without creating a new nominal identity or runtime storage. Multiple distinct aliases to the same declaration are permitted. Duplicate local bindings (even for the same source declaration) MUST be rejected. Binding an imported type declaration to a protected compiler-provided type name (§2.4) MUST be rejected, even if unused.
* **Immutability:** An import binding cannot be reassigned or rebound. Access through it preserves the declaration's original accessibility and mutability rules.

### 3.4 Source Roots, Paths and Canonical Identity

* **Configured Logical Roots:** Every `module-path` MUST be a double-quoted text literal starting with the exact name of an explicitly configured logical source root (matching `[A-Za-z_][A-Za-z0-9_]*`; keywords are eligible), followed by `/` and the path to a `.vyr` file beneath it. Neither the importing directory nor the compiler working directory supplies an implicit search base. `Core` resolves through the same configured root mechanism.
* **Path Restrictions:**
  * Forward slashes (`/`) only; backslashes, empty components, trailing slashes, absolute filesystem paths, environment expansion, wildcards/globs, URLs, and relative components (`./`, `../`) MUST be rejected. Validate the decoded path value; escapes cannot bypass restrictions.
  * The final component MUST include the explicit `.vyr` extension. Directories and implicit index files MUST be rejected.
  * Root and path matching MUST be case-sensitive on every host, even on case-insensitive filesystems.
* **Root Containment:** Resolve the configured physical root first, then validate each import independently. The resolved file MUST remain within the selected physical root throughout resolution, including intermediate symbolic link targets. In-root links are permitted; escapes (even with subsequent re-entry), broken links, and link cycles MUST be rejected.
* **Canonical Module Identity:** The canonical resolved path establishes module identity. Distinct valid paths under overlapping configured roots or in-root symbolic links reaching the same canonical path share one semantic module (preserving declaration identity, static fields, static signal lists, static allocators, class/interface metadata, error/ID identity, and single counting of `entry`/`panic` handlers). Distinct hard-link paths or files with identical contents at distinct canonical paths remain separate modules.
* **Resolution Diagnostics:** Reject duplicate logical root registrations, unknown roots, invalid paths, case mismatches, missing/inaccessible files, directory targets, and root escapes. Do not recover by searching alternate roots.

### 3.5 Dependencies, Cycles and Reachable Modules

* **Forward Visibility:** Module-level named types, aspects, and callable declarations resolve independently of textual order within applicable scope. Constant value dependencies retain declaration-before-use (§13.3); an imported constant counts as declared at its import.
* **Cycles:** Circular imports between distinct modules are permitted if every underlying semantic dependency resolves (e.g., mutual class references or mutually recursive methods). Direct self-imports (including through another root or alias) MUST be rejected. Circular inheritance, recursive by-value/embedded containment, and circular constant value or representation dependencies MUST be rejected within and across modules.
* **No Transitive Bindings:** If module A imports B and B imports C, C's names do not become visible in A; A must import them explicitly if named in source.
* **Order Independence & Reachability:** Starting from the designated entry module or explicitly selected compilation roots, recursively discover and validate all imported modules (including unused imports). Unreachable files in a source root do not participate. Import order, root registration order, filesystem enumeration, and processing order MUST NOT affect bindings or semantics.

---

## 4. Type System and Primitives

### 4.1 Type Identity and Compatibility Categories

Every primitive type (`u8`–`u64`, `i8`–`i64`, `f32`, `f64`, `boolean`, `char`, `address`, `usize`, `isize`) and every named `type`, `layout`, `class`, `interface`, `allocator`, `enum`, and `error` declaration establishes a distinct **nominal type identity**. In particular, `usize` and `isize` are distinct from fixed-width integer types of equal width and alignment; representation equivalence never authorises implicit conversion.

Identity belongs to the declaration, not its spelling, field structure, or physical representation; accessing one declaration through different import paths or local aliases preserves its identity (§3.4).

Constructed types establish identity recursively from their components:

* `Array<T>[N]` requires identical element type (including element absence contract) and equal evaluated numerical extent `N`.
* `Slice<T>` requires identical element type and identical access and volatile qualifications.
* `String[N]` requires equal evaluated capacity `N`.
* Callable-reference types require exact parameter count, order, parameter types/qualifications/absence contracts, return type, voidability, failability, and exact nominal error type.

Vyr distinguishes four compatibility categories: **type identity**, **value assignment compatibility** (which permits specific explicit exceptions such as cross-capacity `String[N]` assignment, class upcasts, and statically verified class-to-interface conversions), **storage access compatibility** (which requires matching target identity, representation, stride, element absence contracts, and exact volatility, while permitting explicit `writable`-to-`view` permission reduction), and **callable signature compatibility** (strictly invariant).

### 4.2 Primitive Types

| Category | Types | Semantics |
| --- | --- | --- |
| Signed integers | `i8`, `i16`, `i32`, `i64`, `isize` | Two's complement; wrapping arithmetic at operand width. |
| Unsigned integers | `u8`, `u16`, `u32`, `u64`, `usize` | Wrapping arithmetic at operand width. |
| Floating-point | `f32`, `f64` | IEEE 754 binary32 and binary64. |
| Boolean | `boolean` | One byte: `false` = `0x00`, `true` = `0x01`. Semantic consumption of any other byte is UB. No numeric truthiness. |
| Character | `char` | Four bytes; one Unicode scalar value (`U+0000`–`U+10FFFF`, excluding surrogates `U+D800`–`U+DFFF`). |
| Raw address | `address` | Unsigned platform-width byte address (§7.7). |
| Non-storable | `void`, `never` | `void` denotes absence of a value (§2.2, §11.4); `never` is return-only for non-returning callables (§11.3) and is not a general bottom type. |

Target-specific sizes and alignments are defined in §14.6.

### 4.3 Operator Eligibility

Arithmetic denotes eligible numeric unary/binary operators; `%` is integer-only. Logical operators (`&&`, `||`, `!`) are `boolean`-only. Equality concerns resolved ordinary values; presence tests against `void` (`== void`, `!= void`) are separate (§11.4).

| Category | Arithmetic | Bitwise | Equality | Ordering |
| --- | --- | --- | --- | --- |
| Integer | Yes | Yes | Yes | Yes |
| Float | Yes (no `%`) | No | Yes | Yes |
| `boolean` | No | No | Yes | No |
| `char` | No | No | Yes | Yes |
| `enum` | No | No | Same enum | No |
| Error ID `E.ID` | No | No | Same nominal ID | No |
| Complete error `E` | No | No | Same nominal error (both fields) | No |
| `address` | Restricted (§7.7) | No | Yes | Yes |
| Object reference | No | No | No (presence tests separate) | No |
| Callable reference | No | No | No | No |
| Composite, array, string | No | No | No | No |

### 4.4 Numeric Literals

A **digit run** begins with an ASCII digit of the selected base; each subsequent digit MAY be preceded by a single underscore (`_`). Consecutive, trailing, or prefix-adjacent underscores MUST be rejected. Numeric type suffixes are prohibited.

* **Integer literals:** A decimal run (leading zeros do not imply octal) or a lowercase prefix `0x` (hex, either case), `0b` (binary), or `0o` (octal) followed by a matching digit run.
* **Floating literals:** Two decimal runs separated by `.` with an optional exponent, or one decimal run with a mandatory exponent. An exponent is `e` or `E`, an optional `+`/`-`, and a decimal run. Other signs are separate tokens.
* **Contextual Typing:** Numeric literals have no default type and MUST obtain their type from context or an explicit `as` cast. Integer-form literals in a floating context resolve by one rounding of their mathematical value to the contextual precision. Decimal-point and exponent forms require a floating context; an integer destination never selects a floating source precision.
* **Representability:** Integer literals MUST fit their resolved type. Floating literals round normally, but overflow to infinity or complete underflow of a nonzero literal to zero MUST be rejected.

### 4.5 Arithmetic, Division, Remainder and Shifts

* **No Implicit Conversions or Promotion:** Ordinary numeric binary operators (including shifts) require identical typed operands and preserve the operand type. Contextual literals participate without a cast. Comparisons return `boolean`.
* **Integer Wrapping:** Integer arithmetic wraps at operand width both at runtime and during compile-time evaluation.
* **Unary Numeric Operators:**
  * Unary `-` on an already typed integer (signed or unsigned, including `usize`/`isize`) preserves the type and negates modulo bit width; negating a signed minimum yields that same minimum.
  * Unary `-` directly applied to an unresolved integer literal (ignoring only redundant parentheses; an intervening `+`, cast, or other operation prevents direct literal recognition) checks representability as a signed mathematical value in the resolved type before materialisation (permitting `-128` for `i8`, and rejecting `-1` for `u8`).
  * Unary `+` on numeric operands is an identity operation preserving type and value.
  * Unary `-` on `f32`/`f64` preserves the type and reverses the IEEE 754 sign bit (including signed zero and infinities). In a floating context, `-0` and `-(0)` resolve the literal magnitude at the selected precision and apply floating negation, yielding negative zero.
* **Integer Division and Remainder:** Division truncates toward zero; nonzero signed remainder has the sign of the dividend. Signed minimum divided by `-1` wraps to signed minimum with remainder `0`. Division or remainder by zero is a compilation error when statically known (§13.4) and a runtime panic otherwise.

  > **Note (Informative):** Because LLVM `sdiv`/`srem` on `INT_MIN / -1` and division by zero incur immediate backend UB, lowering MUST guard against executing invalid LLVM division/remainder instructions; discarding the result afterwards is insufficient.
* **Shifts:** Both typed operands MUST have the same type. Negative counts or counts greater than or equal to the operand bit width are a compilation error when statically known and a runtime panic otherwise. Signed right shifts sign-extend; unsigned right shifts zero-fill; left shifts discard high bits.

### 4.6 Numeric Conversions and Conversion Intrinsics

* **`as` Cast Context:** For a numeric `as` conversion, preserve independently established operand types first; where eligible, use the numeric destination recursively as fallback context for unresolved numeric expressions (without inferring a floating precision from an integer destination). Between identical integer or identical floating types, `as` preserves the representation.

| Conversion | Behaviour |
| --- | --- |
| Integer → Integer | Checked, value-preserving across all widths and signedness. |
| Integer → Float | Round to nearest, ties to even; precision loss permitted. |
| `f32` → `f64` | Exact for finite values; preserves signed zero, infinity, and NaN classification. |
| `f64` → `f32` | IEEE 754 rounding; overflow to infinity and underflow to subnormal or zero permitted. |
| Float → Integer | Truncate toward zero, then require representability; reject NaN and infinity. |
| Numeric ↔ `boolean` | Prohibited in both directions. |

Invalid checked conversions are a compilation error when statically known (§13.4) and a runtime panic otherwise.

* **Destination-Qualified Intrinsics:** Source arguments to `T.reinterpret(v)`, `T.truncate(v)`, and `T.canCast(v)` MUST establish their types independently of `T`.
  * `T.reinterpret(v)`: Preserves bits between equally sized numeric primitives (including identical types); no runtime checks. Reject unsupported types, unequal widths, `boolean`, `char`, `address`, and composites.
  * `T.truncate(v)`: Preserves low bits from a strictly wider integer to a narrower integer (any signedness combination); no runtime checks. Reject equal-width, widening, non-integer, and `address` truncations.
  * `T.canCast(v)`: Returns `boolean` applying the exact validity rules of `v as T` without panicking (for identical numeric types, evaluates `v` once and returns `true`). Unsupported conversion pairs are compilation errors; `canCast` does not suppress failures while evaluating `v`.

### 4.7 Floating-Point Semantics

* **Strict Defaults:** IEEE 754 special values (NaN, infinities, signed zero) apply; floating division by zero produces IEEE results and does not panic. Subnormals are preserved, rounding is fixed round-to-nearest ties-to-even, expression grouping is preserved, and no automatic FMA contraction occurs.
* **Execution Environment:** The compiler and target profile MUST implement the selected floating-point semantics regardless of whether floating-point operations use hardware or freestanding software. The platform and execution environment MUST establish and preserve any conditions required for those semantics, including across calls, context switches and interrupts as applicable (§14.8). Vyr does not require a hardware FPU, perform implicit FPU configuration, or provide floating-point context management.
* **Explicit FMA:** `f32.fma(a, b, c)` and `f64.fma(a, b, c)` require exactly three operands of the named precision, supply that context to literals, evaluate left to right once, and return the named precision with a single final rounding.
* **Opt-In Relaxations:** Flush-to-zero, automatic contraction, and reassociation are three independent program-configuration opt-ins (§14.6). For each fixed target and configuration, required compile-time evaluation MUST follow one deterministic policy within the selected permissions, independent of optimisation. When enabled, automatic contraction and reassociation MAY combine eligible floating-point operations across statement boundaries and inlined calls, while still respecting volatile accesses, inline assembly barriers, and observable side effects. Code requiring strict rounding boundaries MUST use strict defaults (with explicit `f32.fma`/`f64.fma` where fused multiply-add is desired).


### 4.8 Built-In Constants and Representation Properties

* **Primitive Constants:** Compile-time, type-qualified constants: `MIN`, `MAX` (integers and finite floats), plus `MIN_POSITIVE`, `MIN_NORMAL`, `EPSILON`, `INFINITY`, and `NAN` (floats). The exact bit patterns of `f32.NAN` and `f64.NAN` MUST be `0x7FC00000` and `0x7FF8000000000000` respectively on every target.
* **`SIZE` and `ALIGNMENT`:** Type-qualified compile-time `usize` properties (in bytes) for supported primitives, concrete data types, static method reference types, and (for references vs. complete objects) classes, interfaces, and allocators (§9.9). Parenthesise qualified or callable type expressions, e.g. `(function(u32): void).SIZE`.
* **Non-Wrapping Representation Arithmetic:** Compiler calculations of sizes, offsets, padding, alignment, and strides MUST NOT wrap; reject unrepresentable target representations recursively.

### 4.9 Characters

`char` occupies four bytes and holds a valid Unicode scalar value. Double-quoted literals in `char` context MUST decode to exactly one scalar (§6.2.2). Explicit checked `as` conversions are supported between `char` and any integer type (validating Unicode scalar range for integer-to-`char`, and representability for `char`-to-integer; unresolved integer literals converted to `char` receive `u32` context), mirrored by `canCast`. Direct `reinterpret`, `truncate`, float, and `boolean` conversions involving `char` MUST be rejected. Equality and scalar-value ordering are supported; arithmetic and bitwise operations are prohibited.

---

## 5. Composite Data and Enumerations

### 5.1 `type` and `layout` Declarations

`type` describes logical data with compiler-managed representation; `layout` describes exact physical representation relative to its base address. Both have value semantics and MUST be declared at module level. Standalone type aliases (`type A = B;`) MUST be rejected.

* **Prohibited Members:** Methods, constructors, inheritance, interface implementations, visibility modifiers (`public`/`private`/`protected`), mutable static fields, `static` definition parameters, and `Storage[N]` fields MUST be rejected.
* **Permitted Members:** Instance data fields (with optional `readonly`/`volatile` qualifiers), associated `const` declarations (inherently type-qualified compile-time values occupying no instance storage), `assert[static]` items (§13.5), and (in `layout` only) `padding N;` declarations. Fields and associated constants share one user-declaration namespace per composite.
* **Field Eligibility:** Storable primitives, enums (including error IDs `E.ID`), eligible nested composites, and fixed-size arrays of eligible elements. Complete errors and `String[N]` are permitted in `type` but prohibited recursively in `layout`. `void`, `never`, object references, slice descriptors, storage access bindings, and callable references are prohibited recursively in both.
* **Finite Non-Empty Storage:** Zero-sized composites (including those with only associated constants) and direct or indirect recursive value containment (including through arrays) MUST be rejected. Padding-only layouts are permitted if their total size is positive.

### 5.2 Representation, Padding and Alignment

| Property | `type` | `layout` |
| --- | --- | --- |
| Implicit padding | Permitted | Prohibited |
| Explicit `padding N;` | Prohibited | Supported (`N` = nonnegative compile-time `usize`) |
| Field order | Declaration order in V1 | Exact declared byte offsets |
| Alignment | Target ABI natural alignment | 1 byte by default (placement may be stronger) |

* **Ordinary `type` Placement:** Start at offset 0; place each stored field in declaration order at the earliest offset satisfying its natural alignment. Aggregate alignment is the maximum stored field alignment; round the final size up to this alignment. No additional padding is permitted.
* **Exact `layout` Placement:** Size MUST equal the sum of stored field sizes and declared `padding N;` bytes. `padding N;` reserves `N` unnamed, inaccessible bytes (`0` is permitted). `layout` does not imply `volatile`.
* **Unaligned & Volatile Access:** Ordinary accesses to potentially unaligned layout fields are supported using only established alignment guarantees. Volatile accesses MUST satisfy the width and alignment rules of §14.2 and §14.9.

### 5.3 Layout Member Access and Binding Eligibility

A complete `layout` MAY be the target of an otherwise eligible `view` or `writable` binding (its natural alignment is 1 byte). Selecting a stored field of a `layout`—whether through a named value or a whole-layout binding—starts a **layout member access path**. Further field selections, array indexing, and redundant grouping preserve that classification recursively through nested layouts and arrays at every depth.

The compiler MUST reject forming any storage binding, slice, or qualified `forEach` element binding from a layout member access path, regardless of actual or provable alignment, volatility, element type, or range length (including empty ranges, initialisation, rebinding, argument passing, returns, and yields). An access path through an ordinary `type` or array to a complete `layout` remains eligible until it selects a layout field.

Direct reads, writes, indexing, value-only `forEach`, and `addr` remain eligible on layout members under their ordinary rules. Direct layout-member access paths are also ineligible for native atomic operations (§14.3.1). A permitted value copy into independent storage starts a new access path; explicit address mapping (`at`) of an extracted member address remains eligible under §7.9.

### 5.4 Nested Composites, Literals and Initialisation

* **Nesting:** A `type` may contain a `type` or `layout`; a `layout` may contain another `layout` but MUST NOT contain an ordinary `type` (recursively, including arrays).
* **Defaults and Literals:** Both kinds support compile-time field defaults; fields without defaults are never implicitly zero-initialised. Composite literals use named-field syntax `{ field: expr, ... }` (no positional literals, no trailing commas, no anonymous type synthesis). In a known composite context, `{}` is valid exactly when no required field is missing (including padding-only layouts). Unknown fields, duplicate fields, missing required fields, associated-constant initialisers, and explicit padding initialisers MUST be rejected.
* **Evaluation Order:** For direct literal initialisation of fresh aggregate storage, evaluate supplied field expressions in source order and initialise each directly as it completes (preserving volatile writes). Initialise defaulted fields afterwards in declaration order, and zero-initialise explicit layout padding. If evaluation transfers control or panics, no later initialiser executes and completed writes are not rolled back.

### 5.5 Copying, Comparisons and `offsetOf`

* **Copying:** `type` values copy independently (implicit padding contents are UNSPECIFIED). `layout` values MUST copy their complete memory representation, including explicit padding bytes (even if padding was not explicitly initialised; this alone is not UB). All permitted composite copies MUST be snapshot-equivalent under overlap.
* **Qualifier Restrictions:** Copying composites containing `volatile` fields (recursively) MUST be rejected; literals for volatile-containing aggregates are permitted only in fresh direct initialisation, never for later whole-value replacement (including after `uninitialized`). Whole-value replacement of existing storage containing `readonly` constituents (recursively) MUST be rejected (except under declaring-constructor authority, §9.4). The intrinsic read-only fields (`id`, `data`) of a complete error do not by themselves make a mutable error slot ineligible for whole-value replacement.
* **Comparisons:** Direct composite comparison operators (`==`, `!=`, `<`, `<=`, `>`, `>=`) MUST be rejected in V1.
* **`T.offsetOf(field)`:** Returns the compile-time `usize` byte offset of a directly declared instance field of a `type` or `layout`. Reject unknown fields, associated constants, padding, nested paths, and class fields. The complete containing representation MUST be established before evaluating `offsetOf`; reject any cyclic dependency back to that representation.

### 5.6 Enumerations

```text
enum-declaration ::= "export"? "enum" identifier ":" integer-type "{" enum-item ("," enum-item)* "}"
enum-item        ::= identifier "=" constant-expression
```

* **Rules:** Module-level only; no trailing comma, no terminating semicolon, no accessibility modifiers or definition lists. MUST contain at least one member. Every member MUST have an explicit compile-time value representable by the underlying integer type; duplicate names or duplicate evaluated values MUST be rejected.
* **Representation & Operations:** Size, alignment, and representation match the underlying integer type. Assignment, `==`, and `!=` are supported for the same nominal enum type only; arithmetic, bitwise, relational, and implicit integer conversions are prohibited.
* **Conversions:** Explicit `as` conversions are permitted between an enum and any integer type (validating the full numerical value for membership or representability without truncation; unresolved integer literals converted to an enum receive its underlying integer type as context), mirrored by `canCast`. Invalid conversions are a compilation error if statically known and a runtime panic otherwise. Direct `reinterpret`, `truncate`, float, `boolean`, and cross-enum conversions are prohibited. (For error identifier types `E.ID`, only `u32` conversions are permitted; see §11.5.)

---

## 6. Native Collections and Text

### 6.1 Native Arrays (`Array<T>[N]`) and Slices (`Slice<T>`)

#### 6.1.1 Array Types and Representation

`Array<T>[N]` is a fixed-size homogeneous value type. Both `T` and `N` are mandatory; `N` MUST be a positive compile-time integer expression (untyped literals receive `usize` context; zero extents are prohibited).

* **Element Eligibility:** Storable primitives, enums, complete errors, `String[N]`, eligible `type`/`layout` values, nested arrays, object-reference slots (ordinary or `voidable`), and static method references. `void`, `never`, ordinary storage bindings, and slice descriptors are prohibited. Independently `voidable` collection elements are restricted to object references (`Array<voidable Task>[N]`); voidable error elements are prohibited.
* **Layout & Properties:** Elements occupy contiguous storage in ascending index order with stride equal to stored element size (including element padding). Array alignment equals element alignment; stronger placement alignment does not change size or stride. `LENGTH`, `SIZE`, and `ALIGNMENT` are compile-time `usize` properties accessible on the type or an array variable without reading elements.
* **Multidimensional Sugar:** `Array<T>[N][M]` is sugar for `Array<Array<T>[M]>[N]` (row-major, first extent outermost).

#### 6.1.2 Initialisation, Assignment and Indexing

* **Declarations & Literals:** New array value declarations MUST state their array type explicitly. Array literals `[e0, e1, ...]` require an established destination type, evaluate left to right, check each element for assignment compatibility (including eligible string copies and reference upcasts), and MUST match `N` exactly. `uninitialized` bypasses all writes.
* **Assignment:** Whole-array assignment copies independent elements with snapshot-equivalent overlap semantics, requiring identical element types and evaluated extents (invariant). Native array equality, ordering, and casts are prohibited.
* **Indexing & Bounds:** Zero-based `array[index]` accepts any integer type (untyped literals receive `usize` context; full numerical value is checked without truncation). Capture the storage-backed array location before evaluating `index`, then validate `0 <= index < LENGTH` before accessing the element. Statically known invalid indices are compilation errors; runtime invalid indices panic.
* **Qualifications:** `view Array<T>[N]` and `writable Array<T>[N]` provide non-copying access. `volatile` arrays are permitted for eligible scalar/enum elements and recursively nested fixed arrays of such elements (`view volatile Array<T>[N]`, `writable volatile Array<T>[N]`); row value copies, value-only row iteration, and `.fill()` on volatile arrays MUST be rejected. Direct qualified bindings to individual object-reference or callable-reference elements are prohibited.

#### 6.1.3 Slice Types, Creation, Ranges and Access

A slice is a non-owning descriptor comprising a data `address` and runtime `usize` element count. Qualified slice types MUST be written `view Slice<T>` or `writable Slice<T>` (with optional `volatile` after the access mode for eligible elements); `readonly view Slice<T>` and `readonly writable Slice<T>` MUST be rejected. New slice declarations MUST state their complete type explicitly.

* **Creation & Ranges:** Contextual whole-array creation (`view arr`) and explicit range indexing (`view arr[start..end]`, inclusive `start`, exclusive `end`; omitted endpoints default to `0` and `LENGTH`) require explicit `view`/`writable`. Evaluate source (capturing descriptor/location), `start`, and `end` left to right once before validation. Require `0 <= start <= end <= LENGTH` (invalid bounds: compilation error if statically known, else panic `InvalidRange`). After bounds validation, compute start address, byte count, and exclusive end without wrapping (invalid representation: compilation error if known, else panic `InvalidSliceMapping`). Empty slices (`LENGTH == 0`) require a representable start address and no element alignment or accessibility.
* **Capture, Subslicing & Rebinding:** Capture the source descriptor (address, count, permissions, alignment) before evaluating any index or range operand. Subslicing is relative to the source slice's own length and produces a flattened independent descriptor. Explicit rebinding (`s = writable arr[4..8]`) replaces the descriptor without reading its previous state; bare slice assignment (`a = b`) MUST be rejected.
* **Properties & Lifetime:** Instance `s.LENGTH` (element count) and `s.SIZE` (accessible byte count) are runtime `usize` properties. Type-qualified `(writable Slice<T>).SIZE` and `.ALIGNMENT` describe the descriptor representation. Evaluating an uninitialised descriptor is UB. An initialised descriptor retains its captured address and count after target storage expires: descriptor-only `LENGTH`, `SIZE`, `addr`, copying, forwarding, and valid subslicing remain defined, while element access is UB.
* **Callables & Fields:** Qualified slice parameters are passed by value and MAY be rebound locally without affecting the caller. Passing or forwarding a qualified slice argument requires an explicit access mode (§11.1). Qualified slice returns are permitted; callers may initialise an explicitly typed slice directly from a return, while rebinding, forwarding, or returning a returned descriptor requires explicit `view`/`writable`. Returning a slice of ordinary value-parameter storage does not extend its lifetime (later element access is UB).
* **Explicit Address Mapping:** `view Slice<T> at addrExpr length countExpr` (and `writable` / `volatile` forms) evaluates `addrExpr` then `countExpr` once. Validate nonnegative `usize`-representable count; if nonempty, validate element alignment, representable byte count, and representable exclusive end address (compilation error if statically known, else panic `InvalidSliceMapping`). Nonempty mappings also obey the typed-storage and lifetime requirements in §7.9; incompatible typed mappings are not recoverable slice representation panics. `addr slice` returns the underlying data address without element access.

#### 6.1.4 Iteration (`.forEach`) and Bulk Filling (`.fill`)

* **`.forEach`:** Compiler-recognised iteration on native arrays and slices:

  ```text
  collection.forEach(([index,] [view | writable] element) { statements });
  ```

  `index` is readonly `usize` (`0` to `LENGTH - 1`). Without `view`/`writable`, `element` is a mutable local copy of the exact immediate element type; object-reference and static method-reference elements MUST use copied bindings. Capture source address and extent once before iteration. Each iteration has a fresh lexical scope. `.forEach` is a strict control-transfer boundary: `return void;` advances to the next element; `break`/`continue` target only loops inside the block; `yield` targets only handlers inside the block; transfers cannot escape to the enclosing method.
* **`.fill(value)`:** Modifies existing mutable non-volatile array or writable slice storage. Capture the receiver once, then evaluate and validate `value` once (even for an empty slice), and write it in ascending order across all recursively nested array leaves. Reject `.fill()` on `readonly`, `view`, `volatile`, or temporary storage.
* **Constant Arrays:** Constant arrays permit value reads and value-only `.forEach()`; `addr`, storage bindings, and slices of constant arrays or their constituents MUST be rejected.

### 6.2 Native Strings and Text (`String[N]`)

#### 6.2.1 Model, Representation and Properties

`String[N]` is a native inline value type storing up to `N` Unicode scalar values (`char`), where `N` is a positive compile-time integer expression. Capacity `N` is part of type identity; new string declarations MUST state `String[N]` explicitly.

* **Observable Representation:** A `usize` occupied length at offset 0 followed by `N` contiguous `char` slots, aligned as an ordinary `type` (alignment = `max(usize.ALIGNMENT, char.ALIGNMENT)`). Internal fields are not named members. A valid string has `0 <= LENGTH <= N` and valid Unicode scalars in all occupied slots.
* **Properties:** `CAPACITY`, `SIZE`, and `ALIGNMENT` (compile-time `usize`, type or instance, no content read); `LENGTH` (read-only instance `usize` occupied character count).

#### 6.2.2 Text Literals and Escapes

Double quotes delimit both `char` and `String[N]` literals; single-quoted literals MUST be rejected. Text literals have no default type and require context. Empty literals (`""`) may supply `String[N]`, literal sequences, or literal-backed `view Slice<char>`, but not `char`. In `char` comparisons, a typed `char` supplies character context to a text literal on either side; comparing two unresolved text literals MUST be rejected.

Supported escapes: `\n`, `\r`, `\t`, `\0` (`U+0000`, an ordinary occupied character), `\\`, `\"`, and `\u{...}` (1 to 6 hexadecimal digits, no prefix/sign/underscores/whitespace, valid Unicode scalar). Unknown escapes and `\'` MUST be rejected.

#### 6.2.3 Initialisation, Assignment and Operations

* **Initialisation & Cross-Capacity Assignment:** Explicit initialisation is mandatory (`uninitialized` writes nothing, including length). Assignment copies logical contents (`LENGTH` and occupied scalars) across any capacities with snapshot-equivalent overlap semantics; destination capacity never changes. An eligible non-volatile `Array<char>[M]` or `Slice<char>` may supply its scalar sequence to any `String[N]` value destination by checked copy (a bare bracket literal `[...]` is not inferred as a char array in string contexts). Capacity violations are compilation errors when statically known (§13.4) and runtime panics (`StringCapacityExceeded`) otherwise, validated before modifying the destination.
* **Indexing & Ranges:** Zero-based indexing and half-open ranges (`s[start..end]`, yielding qualified `Slice<char>`) validate against the live `LENGTH` of the captured storage after evaluating explicit index/range operands left to right. Indexing cannot extend `LENGTH`.
* **Permanent Invalidation on Shrinkage:** If a string shrinks so that a captured character binding or nonempty `Slice<char>` falls outside occupied `LENGTH`, that character access (and any nonempty subslice derived from it) is permanently invalidated; subsequent element access is UB even if the string later regrows. Appending does not invalidate existing ranges.
* **`.equals(other)`:** Returns `boolean` by exact case-sensitive occupied scalar sequence comparison, independent of capacity. Accepts `String[M]`, text literals, and non-volatile char arrays/slices. Native `==`, `!=`, and ordering operators on strings MUST be rejected.
* **`.append(other)`:** Returns `void` and appends in place on mutable string storage. Accepts `String[M]`, `char`, text literals, and non-volatile char arrays/slices. Captures receiver storage identity before evaluating the argument, validates total length without overflow before mutating, and is overlap-safe. Native `+` on strings MUST be rejected.
* **Volatile Exclusion:** String assignment from a sequence, `.append()`, and `.equals()` MUST reject volatile character arrays/slices; `volatile String[N]` is prohibited.
* **Literal-Backed Slices:** `view "text"` in a contextual `view Slice<char>` position establishes an immutable static-lifetime character slice (a bare text literal without `view` MUST be rejected). Named constant strings cannot be addressed or bound.
* **Iteration, Mapping & Composites:** `.forEach()` iterates `0 .. LENGTH - 1` using the captured extent (appending does not extend an active iteration; shrinking below it makes subsequent element access UB). `view String[N] at addr` and `writable String[N] at addr` are eligible raw mappings (content validity is required only on semantic consumption). `String[N]` is eligible in `type`, `class`, `Array`, and `Slice`, but prohibited recursively in `layout`.

---

## 7. Variables, Scope, Access and Addresses

### 7.1 Declarations and Type Inference

* **Variable & Constant Syntax:** `var name: Type = expression;` declares a mutable runtime variable; `const name: Type = expression;` declares an immutable compile-time value. `let` is not supported. Each declaration MUST declare exactly one variable, constant, or field (comma-separated declarations MUST be rejected).
* **Type Inference:** The `: Type` annotation MAY be omitted when the initialiser has an unambiguous type. Numeric and composite literals still require context. Explicit type annotations are mandatory for:
  * new `Array<T>[N]`, `Slice<T>`, and `String[N]` declarations,
  * all `var[voidable]` declarations (ordinary `var` MUST NOT infer a voidable contract),
  * all `uninitialized` declarations, and
  * all class and allocator fields (§9.3).
* **Access Inference:** Explicit ordinary access expressions infer their complete binding type (e.g., `var alias = writable buffer;` infers `writable Array<T>[N]`, not a slice). Bare binding reads infer the underlying value type, subject to the explicit annotation rules above.
* **Linker Constant Exception:** Ordinary `const` declarations require an initialiser. Only `const[extern: "symbol"] NAME: address;` omits it (§14.8).

### 7.2 Initialisation and `uninitialized`

Every ordinary variable declaration MUST have an explicit initialiser, except raw `Storage[N]` reservations (§10.3) and `var[embedded]` declarations (§9.5). The compiler MUST NOT implicitly default- or zero-initialise variables.

* **`uninitialized`:** Requests runtime storage without emitting any initialisation writes (bypassing declared composite defaults and layout padding zeroing). Requires an explicit type annotation; MUST be rejected on `const`, on `readonly` local/static storage, and on local/static value aggregates recursively containing `readonly` constituents (instance-field constructor authority is governed by §9.4). `uninitialized` is a whole-storage declaration initialiser, never an expression or aggregate literal constituent.
* **Uninitialised Reads (UB):** All semantic reads of uninitialised storage are UB, regardless of type or bit pattern. Operations that do not read contents (eligible `addr`, fixed representation queries, initialising writes, and eligible passive/raw `release`) remain permitted. Eligible aggregates may be initialised field by field or element by element; reading an established constituent is valid independently of other uninitialised constituents, while whole-value copies require all semantically read constituents to be valid.

### 7.3 Constants and Relocatable Constants

* **Compile-Time Evaluation:** Constant initialisers MUST be eligible compile-time expressions (§13). Eligible constant types are primitives, enums, error identifiers, complete errors, eligible composites, fixed arrays, `String[N]`, and static method references. Constant slice descriptors, object references, storage access bindings, and `volatile` constants (recursively) MUST be rejected.
* **Non-Addressability:** Constants and their constituent fields/elements MUST NOT be addressed (`addr`) or used to form storage bindings or slices. Compiler materialisation does not confer addressability. Use `readonly var` for addressable immutable storage. (Direct literal-backed `view "text"` slices remain an independent exception, §6.2.3.)
* **Relocatable Constants:** Symbolic addresses (eligible static-duration symbols and external linker address constants (§14.8) with constant byte displacements, prior relocatable constants, and representation-preserving `address`/`usize` round trips), static callable references, and native executable addresses MAY initialise constants, static fields, and eligible aggregates via relocations. Unresolved relocatable values MUST be rejected wherever an immediately known numerical value is required (§13.1).

### 7.4 Scope, Shadowing and Static Initialisation

* **Lexical Scope & Ordering:** Every executable block introduces a lexical scope. Local variables and constants are accessible only after their declaration (no hoisting). Duplicate declarations in the same scope MUST be rejected. Module-level named types and class members in ordinary method bodies resolve independently of textual order; constant value dependencies retain declaration-before-use (§13.3).
* **No Shadowing:** Shadowing an accessible variable, constant, or parameter from an enclosing lexical scope MUST be rejected. Non-overlapping scopes may reuse names.
* **Type & Intrinsic Qualifier Protection:** A module value declaration, imported value binding, parameter, or lexical value binding MUST NOT introduce the spelling of an accessible type qualifier in its scope, including imported or intrinsic qualifiers (`Memory`, `Panic`, `Atomic`, `MemoryOrder`). Explicitly qualified member names remain separate. A local or parameter MAY reuse an aspect name (subject to ordinary lexical shadowing) or a class member name (since instance members require `this.` and static members require class qualification).
* **Static Storage & Startup:** Static class fields have program duration and MUST establish an explicit compile-time initial state (fully evaluable or permitted relocatable, including eligible static bindings/slices and static absence in voidable reference/error slots), `uninitialized`, or eligible `void`. `readonly` static fields require a compile-time initial value. Explicitly `uninitialized` static storage MUST NOT be implicitly cleared or initialised by startup, including when explicitly placed in a section (§10.4, §14.8). No implicit application initialisation executes before entry (§14.8).

### 7.5 Assignment and Explicit Operations

* **Statement-Only Assignment:** Assignment (`dest = expr;`) is a statement only; assignment inside expressions, conditions, or arguments, and chained assignments MUST be rejected.
* **Value vs. Reference Semantics:** Primitives, composites, arrays, and strings copy values; object references copy the reference without cloning, allocating, or releasing. Self-assignment is permitted (retaining volatile read/write on volatile scalars; volatile composite self-assignment remains prohibited).
* **Prohibited Shorthands:** Compound assignment (`+=`, `-=`, `*=`, `/=`, `%=`, `&=`, `|=`, `^=`, `<<=`, `>>=`) and increment/decrement (`++`, `--`) MUST be rejected.

### 7.6 Access Qualifications (`readonly` and `volatile`)

* **`readonly`:** Qualifies eligible value storage and object-reference slots. Modification through a `readonly` path MUST be rejected recursively through value fields and array elements, stopping at object-reference boundaries (a `readonly` object-reference slot prevents reassigning the slot, not mutating the referenced object). `readonly view T`, `readonly writable T`, `readonly view Slice<T>`, `readonly writable Slice<T>`, and redundant `readonly` on parameters MUST be rejected. Writable bindings MAY designate mutable aggregates containing `readonly` constituents (which remain protected), but MUST NOT designate an effectively `readonly` path.
* **`volatile`:** Preserves each source-level observable read/write in order without elimination, merging, or reordering relative to other volatile or assembly effects (§14.2). Eligible on individual storable primitive/enum locations, arrays/slices of such elements (including recursively nested fixed arrays), and individual object-reference slots (§9.9). Prohibited on whole composites, `String[N]`, callable-reference slots, and object-reference arrays/slices. `readonly volatile` is permitted.
  * Ordinary `view`/`writable` expressions inherit target volatility; explicit access types and mappings write `volatile` after the access mode (`writable volatile u32`).
  * `volatile` is not atomicity, thread safety, a memory barrier, or cache coherency (§14.1–§14.3). Target volatile widths and alignment rules are enforced under §14.2 and §14.9. Native atomic operations reject volatile paths (§14.3.1).

### 7.7 Raw Addresses (`address`) and Address Arithmetic

`address` is a distinct, unsigned platform-width byte address. Offsets are bytes with no pointee scaling.

| Operation | Result & Semantics |
| --- | --- |
| `address + usize`, `address - usize`, `address + isize`, `address - isize` | `address`, wrapping at platform width |
| `address - address` | `isize`, wrapping if necessary |
| `<`, `<=`, `>`, `>=`, `==`, `!=` | `boolean`, unsigned ordering |
| `address as usize`, `usize as address` | Explicit representation-preserving conversion |
| `address + address`, `*`, `/`, `%`, bitwise ops | Prohibited |

* **Literal Context:** Unresolved integer offset literals receive `usize` context. For `address - literal`, an expected `isize` result selects address difference and gives the literal `address` context; otherwise it selects a `usize` byte offset. Negative offsets require explicit signed typing.
* **Address Derivation:** Access to compiler-managed storage through a numerical address MUST derive from a legitimate address of that storage (preserving `addr` derivation through `usize` round trips, address arithmetic, and allocator subdivision, subject to extent, lifetime, alignment, and permission rules). Numerical coincidence alone does not authorise access; violating this precondition is UB. Valid linker symbols and independently addressed external storage (including MMIO) remain supported.
* **Address Zero:** Numerical address zero is not intrinsically an invalid raw storage address. Where the platform permits an otherwise valid mapping or raw allocation at zero, the compiler MUST preserve its ordinary storage semantics and MUST NOT infer invalidity solely from the numerical address. Derived mappings must not receive backend non-null assumptions unless independently justified. The object-reference absence encoding and prohibition on class and instance allocator objects starting at address zero (§9.9) are unchanged.

### 7.8 Storage Access Bindings (`view T` and `writable T`)

`view T` (observational) and `writable T` (read/write) are non-owning, non-nullable bindings to existing addressable value storage.

* **Alignment Guarantee:** Every valid ordinary storage binding designates storage satisfying the natural alignment of `T`; every element of a valid nonempty slice satisfies its element type's natural alignment. Layout member access paths are ineligible (§5.3).
* **Eligible Targets:** Locals, static class fields, eligible value fields and array elements, and immutable value parameters (`view` only). Excluded: constants and their constituents, literals (except `view "text"` slices), temporaries, object-reference slots, callable-reference slots, unresolved voidable error slots/parameters (even after a presence test), and layout member paths.
* **Transparent Access & Rebinding:** Bare use reads the target value; assignment through `writable` writes the target. `view` of a `writable` binding is permitted; `writable` of a `view` MUST be rejected; no implicit `writable`-to-`view` conversion. Explicit `view`/`writable` expressions on the RHS rebind mutable local or field bindings without reading the previous binding or target, preserving category, target identity, and exact volatility. Ordinary access parameters cannot be rebound. Forming and forwarding access arguments requires explicit `view` or `writable` (§11.1). Atomic location designation is a separate native operation, not implicit creation of a storage access binding (§14.3.1).
* **Permitted Locations:** Locals, method parameters, and class/static fields. Prohibited recursively in `type`/`layout`, constants, module-level variables, ordinary returns (qualified slices are an exception, §6.1.3), and arrays of bindings.

### 7.9 Address Extraction (`addr`) and Explicit Memory Mapping (`at`)

* **`addr`:** Obtains the `address` of existing addressable storage, the target of a `view`/`writable` binding, the underlying data address of a slice, the complete object address of a resolved object-reference expression, or the native executable entry address of a directly designated `native`/`extern`/`asm` static method (§11.2). Performs no read of the designated storage, except that evaluating a volatile object-reference slot performs one volatile read to obtain the reference. Direct `addr` on constants, temporaries (other than object references), or unresolved voidable error slots MUST be rejected.
* **Explicit Mapping (`at`):** `view T at addrExpr` and `writable T at addrExpr` (with optional `volatile` after the access mode) bind `T` at an explicit `address` operand (contextual literals permitted).
  * Eligible targets: primitives, enums, complete errors, `String[N]`, `type`/`layout`, and fixed arrays not recursively containing object or callable references. Direct slice mapping uses `at addrExpr length countExpr` (§6.1.3).
  * Preconditions: Valid target storage, permissions, and applicable alignment MUST hold at formation; violating them is UB even without later access (target content initialisation is separate). No allocation, defaults, or target reads/writes occur at formation. Explicit remapping MUST NOT be used to write inherently `readonly` storage.
  * A parenthesised ordinary address mapping directly designates its target storage and MAY be used for eligible member access, indexing and value reads or writes (e.g., `(writable GpioRegs at GPIO_BASE).DR_SET = mask;`). It creates no independent rebindable slot. A writable mapping is an eligible assignment destination subject to §8.4 and all ordinary access, type and layout-member rules; a view mapping does not grant write permission.
* **Typed Storage & Aliasing:** An ordinary mapping of existing live typed storage (including an address obtained using `addr`) MUST designate a value or eligible constituent of compatible storage type (§4.1), not reinterpret its bytes as an incompatible type. Identical size, alignment or bit representation alone does not establish compatibility. A mapped nonempty slice MUST meet this rule for each element; an empty slice designates no elements. Legitimate aliases and overlapping accesses to actual compatible values or their eligible constituents remain permitted, subject to existing access, lifetime and concurrency rules. Neither `view` nor `writable` promises exclusivity. Optimisation MUST preserve valid aliases, including overlaps between aggregates and their constituents, and respect lifetime changes when storage is reused.
  * A mapping into eligible raw storage (including an allocator reservation) MAY establish passive typed contents, without implicit initialisation. Independently addressed external storage, including MMIO, MAY be mapped under its applicable platform representation and access contract. Neither raw numerical address manipulation nor an intermediate binding bypasses the typed-storage rule for existing live contents. To establish a different type over existing eligible passive contents, use an explicit `[replace]` mapping (§10.3); this ends affected lifetimes and does not reinterpret their values. For equal-width numeric bit reinterpretation of an existing value, use `T.reinterpret(v)` (§4.6).
  * **Diagnostics:** Statically established incompatible mappings MUST be rejected, including direct `addr` of a known incompatible typed location (e.g., `var sample: f32 = 1.0; var bits = view u32 at (addr sample);`). Strip transparent parentheses when determining a directly designated origin and apply established constant address displacements and completed representation facts where they identify the target. Incompatible mappings whose invalidity is not statically established are UB at formation, even if never accessed; no implicit dynamic type check, runtime type metadata or general address-provenance/data-flow analysis is required in V1 (§13.4).

---

## 8. Expressions, Evaluation and Control Flow

### 8.1 Evaluation Order and Capture

Within the expression tree determined by precedence, associativity, and grouping, required operands MUST evaluate **left to right, exactly once per occurrence**, except destination-first acquisition and release sequencing (§10.6–§10.7). Each required operand completes and captures its value before the next begins; subsequent side effects MUST NOT alter an already captured independent value. If an operand transfers control or panics, later operands MUST NOT execute.

Object references MUST be valid at evaluation and at each semantic consumption (including presence tests, `addr`, argument passing, stores, aggregate copies, and deferred operations). Capture does not extend lifetime.

### 8.2 Precedence and Associativity

Highest binding strength first. Assignment is a statement and has no expression precedence. `on` is a dedicated acquisition/release clause introducer, not an operator.

| Priority | Operators | Associativity |
| ---: | --- | --- |
| 1 | `()` grouping | — |
| 2 | `.`, `[]`, `()` invocation, postfix handler suffix (`void` then `failed` where both apply) | Left |
| 3 | Unary `-`, `+`, `!`, `~`, `addr`, `view`, `writable` | Right |
| 4 | `as` (consumes a complete eligible type, e.g. `E.ID`; parenthesise before postfix receiver) | Left |
| 5 | `*`, `/`, `%` | Left |
| 6 | `+`, `-` | Left |
| 7 | `<<`, `>>` | Left |
| 8 | `&` | Left |
| 9 | `^` | Left |
| 10 | `\|` | Left |
| 11 | `<`, `<=`, `>`, `>=` | Left |
| 12 | `==`, `!=` | Left |
| 13 | `&&` | Left |
| 14 | `\|\|` | Left |
| 15 | `? :` | Right |

### 8.3 Contextual Inference and Logical Operators

* **Contextual Inference:** Type constraints propagate recursively through expression trees from expected result types and typed operands to unresolved literals and compatible subexpressions. Already typed expressions retain their types; destination context cannot widen or convert them. Unresolved or conflicting constraints are compilation errors.
* **Logical Operators:** `&&`, `||`, and `!` require `boolean` operands and return `boolean`. `&&` and `||` short-circuit (evaluating the right operand only when required), while type-checking both operands.

### 8.4 Assignment Destinations

Resolve and capture the destination operation (storage location, binding/descriptor slot, instance setter + receiver, or static setter) once before evaluating the RHS, without implicitly reading the destination's old value. Evaluate and capture the complete RHS value (including aggregate literals and overlapping copies) before performing the store, rebind, or setter call. If the RHS transfers control or panics, the pending write MUST NOT execute. If RHS evaluation invalidates the captured destination or receiver, executing the pending operation is UB. A grouped `writable T at addrExpr` mapping or eligible member/element selection through it designates a storage destination, not a binding slot (§7.9). Its address and any selection operands are evaluated and captured before the RHS; the layout-member binding prohibition (§5.3) remains unchanged.

### 8.5 Expression Statements and `discard`

Only invocations returning `void` or `never` (including an eligible handler on a `void` invocation) may appear as standalone expression statements. Value-producing expressions MUST be consumed or explicitly discarded with `discard expression;`. Native atomic invocations follow the same result rule: void-returning modifications and fences may be standalone statements; load, exchange, compareExchange and fetch results MUST be consumed or discarded (§14.3).

* `discard` supplies no contextual type to its operand and MUST reject `void` or `never` operands.
* `discard` accepts eligible potentially absent sources (invocations, getters, slots, parameters, indexed elements), evaluating once and ignoring presence or absence. Failable operations still require an explicit `failed` handler even under `discard`.
* `discard` preserves all observable effects, volatile accesses, bounds/conversion checks, and panics. Discarding an object reference does not release the object.

### 8.6 Conditionals (`if` and `? :`)

* **`if` Statements:** `if (cond) { ... } else if (cond) { ... } else { ... }`. Parentheses and braces are mandatory; conditions MUST be `boolean` and evaluate in order until the first true branch. Each branch is an independent lexical scope.
* **Conditional Expressions (`cond ? a : b`):** Evaluates `cond` once and only the selected arm; both arms are type-checked. Both arms MUST produce resolved eligible values (unresolved absence, `void`, storage bindings, and slice descriptors are prohibited). A ternary produces a value, never an assignable location.
  * A typed composite arm supplies its nominal type to an unresolved composite literal in the other arm; two untyped literals require outer context.
  * A typed `String[N]` arm supplies capacity `N` to a sibling text literal; distinct typed string capacities have no common conditional type.
  * Class and interface common-type rules follow §9.6 and §9.8 (no common-ancestor inference for sibling classes; interface target across distinct types requires explicit interface context).

### 8.7 `switch` Statements

`switch (expr) { ... }` evaluates `expr` once. Supported operand types are integers (including `usize`/`isize`), enums (including `E.ID`), and `char`.

* Contains zero or more `case v1, v2: { ... }` groups and at most one `default: { ... }` at any position. Any matching explicit `case` takes precedence over `default` regardless of source order.
* Case expressions receive operand-type context, MUST be compile-time values with no implicit conversion, and MUST be unique across all cases after evaluation.
* Each body is a mandatory braced lexical scope with no fallthrough. An empty `switch` evaluates its operand once and continues; a `default`-only `switch` executes `default`. `break` and `continue` target loops only, never `switch`.

### 8.8 Loops, `break`, `continue` and Scope Exit

* **`while (cond) { ... }`:** Evaluates `boolean` `cond` before each iteration; each iteration has a fresh lexical scope.
* **`for (init; cond; update) { ... }`:** All three clauses are mandatory, separated by `;` (no trailing `;` on `update`). `init` is one variable declaration or assignment (scoped to the loop); `cond` is a `boolean` expression; `update` is one assignment, permitted standalone invocation, or `discard`. Each body iteration has a nested scope; `update` runs after body cleanup on normal completion or `continue`, and is skipped by `break` or `return`.
* **`break;` and `continue;`:** Target the innermost lexically enclosing loop (never `switch`). A `break` or `continue` in a loop header (`init`, `cond`, or `update`) MUST NOT target that loop or silently retarget an outer loop.
* **Scope Exit:** Normal block exit, `break`, `continue`, `return`, `yield`, and `fail` unwind exited scopes inner-to-outer, running executed `defer` registrations LIFO before each scope's local storage expires. `return`, `yield`, and `fail` capture their outgoing value before cleanup. Invoking a `never` method does not trigger lexical cleanup; `Panic` bypasses all pending cleanup.

### 8.9 Structural Reachability and Control-Flow Analysis

The compiler MUST perform structural control-flow analysis on ordinary Vyr bodies independently of optimisation:

* **Mandatory Diagnostics Everywhere:** Statically known invalid operations (§13.4), syntax, typing, and literal errors MUST be rejected even in unreachable or statically skipped code.
* **Constant Pruning:** Prune `if`/`while`/`for` alternatives by truth value only when the complete condition is a fully evaluable constant expression (§13). A skipped operand contributes no reachable transfer.
* **Switch Exhaustiveness:** A `switch` is exhaustive if it has `default` or covers all valid values of its operand domain (all declared enum members, representable integer values, or Unicode scalars). For a nonconstant operand, `default` (or unmatched exit) is reachable iff at least one valid value is uncovered. For an evaluable constant operand, only its selected arm contributes to reachability.
* **Handlers & Outcomes:** For a reachable invocation/acquisition after operand evaluation, analyse every declared outcome (present, absent, failure) without flow-sensitive state propagation. Validate every value-producing `void` or `failed` handler assuming local entry even if the enclosing operation is unreachable; every normally continuing path MUST `yield` a compatible replacement.
* **`.forEach` & `assert[static]`:** After normal source evaluation, `.forEach` is always treated as potentially completing normally (regardless of extent or block body); a transfer during source evaluation creates no continuation through `.forEach`. `assert[static]` adds no runtime control-flow edge.
* **Return Coverage:** Non-voidable value-returning methods MUST have at least one statically reachable compatible value `return` and no normally completing fallthrough (`Panic.raise` is `never` and does not satisfy the reachable value-return requirement). Voidable methods prohibit normally completing fallthrough. `never` methods prohibit any reachable `return` or normal fallthrough.

### 8.10 Inline Assembly Operand Sequencing

For inline `asm` blocks (§14.7), prepare all `input`, `output`, and `inout` operands in textual source order across and within clauses, evaluating each once before assembly executes:

* `input`: captures value.
* `output`: captures directly writable value storage (not properties) without reading its old value.
* `inout`: captures directly writable value storage and loads its existing value.

If preparation transfers control or panics, assembly MUST NOT execute. On normal assembly completion, write back all `output` and `inout` results to their captured destinations in textual source order without re-evaluating destinations (overlapping destinations apply writes in textual order). Volatile scalar storage is eligible under the ordinary operand, width and alignment rules (§14.2, §14.7, §14.9). A direct volatile scalar `input` performs one volatile read during preparation; a volatile `output` performs one volatile write on normal completion and no implicit read of its destination; a volatile `inout` performs one volatile read during preparation and one volatile write on normal completion. Any other volatile accesses during operand expression or destination evaluation retain their ordinary semantics.

---

## 9. Classes, Interfaces and Object Model

### 9.1 Object Model and Reference Semantics

* **Object References:** Ordinary `class` types, `interface` types, and concrete instance `allocator` types have **reference semantics** (collectively termed **object references**). A reference slot holds a non-owning reference designating a living compatible object, independent of storage origin (local, persistent, embedded, or allocator-backed).
* **Non-Owning Copies & Aliasing:** Initialising, assigning, passing, returning, or discarding an object reference copies the reference value only—never the object. It performs no cloning, allocation, construction, release, reference counting, or lifetime extension. Independent slots designating the same object observe its mutations.
* **Non-Nullable by Default:** Ordinary object references are non-nullable (`null` and `T?` do not exist). Legitimate persistent or parameter absence uses explicit `voidable` contracts (§11.4). Uninitialised and stale references are invalid, not absent; evaluating or consuming them is UB, while overwriting a mutable slot without reading its previous value is permitted.
* **Object Identity & Comparisons:** Each independently constructed object has distinct identity; storage reuse creates a new identity and never revives stale references. Direct `==`, `!=`, and relational comparisons between object references MUST be rejected (eligible presence tests against `void` remain valid). Use `addr` for explicit numerical address comparisons.
* **Conversions:**
  * Implicit and explicit `as` conversions are permitted for class upcasts (§9.6), statically verified class-to-interface conversions (§9.8), and identity `as` casts to the same nominal class, interface, or instance allocator (including import aliases).
  * Unrelated class/allocator conversions, downcasts, interface cross-casts, runtime type tests, and `as` conversions between object references and raw `address` MUST be rejected in V1.
  * Eligible conversions preserve the complete object address, actual class, identity, state, and lifetime without representation adjustment.
* **Parameters, `this`, and `readonly`:**
  * Ordinary object parameters are unqualified (`task: Task`) and immutable bindings; `view`, `writable`, and redundant `readonly` object parameters or qualified object arguments MUST be rejected.
  * `readonly` on an object-reference slot prevents reassigning the slot, not mutating the referenced object.
  * `this` is an immutable reference designating the current receiver in instance methods, accessors, and constructors; instance member access MUST be explicitly qualified (e.g., `this.field`). Self-release via `this` is permitted outside its own constructor (§10.7).
* **Instance Allocator Reference Eligibility:** Concrete instance allocator references share all general object-reference semantics (ordinary/voidable slots, parameters, returns, arrays, slices, `readonly`, individual `volatile` slots, `addr`, and eligible `release`), excluding class inheritance and interface participation. Static classes and static allocators are not storable reference types.

### 9.2 Class Declarations, Categories and Encapsulation

* **Declaration Syntax:** Module-level only, no terminating semicolon, one complete definition (no partial classes or declaration merging). Empty classes are permitted.

  ```text
  class-declaration ::= "export"? "class" definition-parameters? identifier
                        ("extends" base-class)?
                        ("implements" interface-list)?
                        "{" class-member* "}"
  ```
* **Class Categories:** Definition parameters `static`, `abstract`, and `final` are mutually exclusive:

| Capability | Ordinary | `class[static]` | `class[abstract]` | `class[final]` |
| --- | --- | --- | --- | --- |
| Instance members & constructors | Yes | No | Yes | Yes |
| Static members & constants | Yes | Yes (implicit) | Yes | Yes |
| Direct instantiation (`new`) | Yes | No | No | Yes |
| Reference type | Yes | No | Yes | Yes |
| Inheritable (`extends`) | Yes | No | Yes | No |
| Object-resident class header | Required | N/A | In concrete descendants | Required if derived or implements interfaces; else none |
| New public/protected instance methods/accessors | Overridable unless `final` | N/A | Overridable unless `final` | Statically selected |

* **Unified Member Namespace & Ordering:** Fields, constants, methods, logical properties (one getter and/or one setter), and signals share one member namespace per class regardless of static membership. Method overloading is prohibited. Member declaration order is unrestricted; method and accessor names resolve independently of textual order (constant initialisers retain declaration-before-use, §13.3).
* **Explicit Accessibility:** Every class member (except `assert[static]`) MUST declare exactly one of `public`, `private`, or `protected` first:
  * **Private instance members** (fields, methods, properties, signals) are accessible **only through direct `this`** (ignoring redundant grouping parentheses) in the declaring class implementation. Aliases of `this`, other same-class instances, and static methods MUST be rejected.
  * **Protected instance members** are accessible **only through direct `this`** in the declaring class or its descendants (plus eligible `super` method/accessor calls). Static methods and cross-instance access MUST be rejected.
  * **Private static members and private constructors** have declaring-class accessibility (including static factory methods). **Protected static members** are accessible in the declaring class and descendants via declaring-class qualification.
  * `protected` members are permitted in `class[final]` (except `protected` constructors, which are prohibited in `class[final]`) and prohibited in `class[static]`.
* **Static Qualification:** All static member and constant accesses MUST be qualified with their **declaring** class name (never an instance, unqualified name, or derived class). Eligible members of `class[static]` are implicitly static and MUST NOT specify `static`; class `const` declarations are inherently static and MUST NOT specify `static`.

### 9.3 Instance Fields, Static Members and Properties

* **Fields:** Instance and static fields MUST declare an explicit type.
  * Eligible types: primitives, enums, complete errors, `type`/`layout` values, fixed arrays, `String[N]`, object references (ordinary or `voidable`), ordinary `view`/`writable` storage bindings, qualified `Slice<T>`, and static callable references.
  * Ordinary instance fields MUST have an explicit compile-time initialiser, `void` (if `voidable`), or `uninitialized`. Static fields follow §7.4.
  * `readonly` and `volatile` MUST NOT qualify storage binding or slice descriptor slots (target qualifications remain independent). Individually declared `volatile` object-reference slots (including `voidable`) are permitted; volatile reference arrays/slices are prohibited.
* **Properties (Accessors):** Declared using `function[get]` (zero explicit parameters, non-`void`/non-`never` result) and `function[set]` (one explicitly typed parameter, explicit `void` return).
  * Getter-only, setter-only, and paired properties are permitted, with independent explicit accessibility. Static membership MUST match within a pair.
  * Paired getter result and setter parameter MUST have identical underlying types (including qualifications, extents, capacities, and callable signatures). Top-level absence contracts (`function[get, voidable]` vs. `value: voidable T`) are independent; `[voidable]` on a setter declaration MUST be rejected.
  * Properties have no implicit backing storage, cannot be addressed (`addr`) or bound (`view`/`writable`), cannot be invoked with call syntax or extracted as callable references, and do not perform automatic composite write-back.
  * Reading invokes the getter once; simple assignment captures the receiver once before RHS evaluation and invokes the setter once without calling the getter. Accessors MUST NOT combine with `extern`, `native`, `asm`, `entry`, `panic`, or `failable`.

### 9.4 Constructors and Initialisation

* **Syntax & Multiplicity:** `public|protected|private constructor(params) { ... }` (no `function` keyword, no return type, no definition parameters, no trailing semicolon, at most one explicit constructor per class). Normal completion is by fallthrough or `return void;`. Constructors cannot be `failable`, cannot have aspects, and cannot be called directly or extracted as callables.
* **Implicit Constructor:** An ordinary, abstract, or final root class with no explicit constructor and no directly declared `var[embedded]` fields receives an implicit `public` parameterless constructor that runs its declaration initialisers. Every derived class and every class directly declaring `var[embedded]` fields MUST declare an explicit constructor.
* **Initialisation Order:**
  1. Acquire complete concrete object storage once and establish the actual-concrete-class descriptor binding (if required) before any initialisers or constructor code runs.
  2. For a derived class, execute statements preceding `super(...)` and evaluate `super` arguments left to right (descending the hierarchy). Direct evaluation of `this` is prohibited before `super(...)` completes.
  3. At the root, run its directly declared ordinary instance field initialisers and establish its instance signals (§12.2) in textual declaration order, then run the root constructor body.
  4. On normal completion of each base constructor, run the derived level's own ordinary instance field initialisers and establish its instance signals in textual declaration order, then resume its constructor body.
  5. Skip `var[embedded]` and `Storage[N]` declarations during declaration initialisation (embedded objects are constructed explicitly by `construct`).
* **`readonly` Field Initialisation:** `readonly` instance fields MAY be declared `uninitialized`. Within the lexical declaring constructor, direct assignments through direct `this` MAY write (and rewrite) the declaring class's own `readonly` fields and eligible inline `readonly` constituents (including whole-aggregate replacement if all affected locations have write authority and copy rules allow it). This authority does not transfer across aliases, helper methods, object references, embedded objects, bindings, slices, accessors, or derived constructors. Writable bindings/slices to `readonly` fields remain prohibited even inside the constructor.
* **Partial Construction & Escape:** `this` may escape during construction; semantic reads of uninitialised fields are UB. Direct `release this` and `defer release this` inside its own constructor MUST be rejected; indirect invalidation before normal completion is UB.
* **Local Construction Duration:** Unqualified `new T(args)` (or `on Memory.local`) has enclosing lexical scope duration (each loop body iteration has its own scope). Local construction MUST be rejected anywhere within a `while`/`for` condition or `for` update clause (including inside nested `void`/`failed` handlers), but is permitted in a `for` initialiser.

### 9.5 Embedded Composition and Embedded Arrays

* **Embedded Fields:** `accessibility var[embedded] name: ConcreteClass;` (optional `alignment: N`; no initialiser, no `uninitialized`/`void`, no `readonly`/`volatile`/`section`/`replace`/`voidable`). Permitted only as non-static instance fields of classes (not in `type`, `layout`, `allocator`, locals, or static fields). Target MUST be a directly instantiable concrete class (not `abstract`, `static`, `interface`, or `allocator`).
* **Embedded Arrays:** `accessibility var[embedded] name: Array<ConcreteClass>[N];` (one-dimensional, positive compile-time extent `N`, concrete class elements only). Elements occupy contiguous storage with uniform stride equal to `ConcreteClass.OBJECT_SIZE` (stronger array base alignment strengthens base placement only and MUST NOT change stride).
  * Indexed access `this.arr[i]` yields an ordinary object reference (with mandatory bounds checking).
  * Supports compile-time `LENGTH`, `SIZE`, and `ALIGNMENT` (available before construction with a valid receiver) and ordinary value-copying `.forEach(...)`.
  * Prohibits whole-array copying/assignment/passing/returning, slices/ranges, `view`/`writable` bindings, `.fill()`, and element assignment. After complete array construction, `addr this.arr` yields the address of the first embedded object.
* **Explicit `construct` Statement:** `construct this.field(args);` (statement only, direct `this` in the lexical declaring constructor).
  * Each directly declared embedded field or embedded array MUST have **exactly one** `construct` statement at the outermost level of the declaring constructor body (never in nested blocks, branches, loops, or handlers).
  * Reject any structurally reachable normal constructor completion before all required `construct` statements complete, and reject direct `this.field` reference evaluations lexically before its `construct` completes (including in its own arguments).
  * For an embedded array, evaluate and capture `args` once left to right, then construct elements `0 .. N - 1` in ascending order using the full construction sequence (§9.4).
* **Lifetime, Release & Cycles:** Embedded objects share their enclosing object's lifetime; enclosing expiry, release, or replacement invalidates all embedded descendants recursively. Direct `release` or `defer release` of an embedded field or element MUST be rejected; indirect release is UB. Direct or indirect cycles through embedded containment and inheritance MUST be rejected.

### 9.6 Single Inheritance and `super`

* **Single Inheritance:** `class Derived extends Base` (at most one direct base). `Base` MUST be an accessible ordinary or `abstract` class (`static`, `final`, `interface`, `allocator`, and data types MUST be rejected). Direct or indirect inheritance cycles (including combined with embedded containment) MUST be rejected.
* **No Hiding:** Redeclaring any member name from an ancestor (including `private` ancestor fields, methods, properties, or signals) MUST be rejected, except for valid explicit `override` of an eligible inherited contract. Adding a missing getter/setter to an inherited property MUST be rejected.
* **Base Constructor (`super(args);`):** Every derived class MUST declare an explicit constructor containing **exactly one** `super(args);` statement at the outermost body level (statements may precede it; direct `this` is prohibited before it completes; no structurally reachable normal completion may bypass it). The direct base constructor MUST be `public` or `protected` (`protected` constructors allow declaring-class construction and direct derived `super(...)` only).
* **`super` Member Access:** `super.method(args)`, `super.prop`, and `super.prop = val` directly select the effective inherited implementation starting from the immediate base of the lexical declaring class, bypassing virtual dispatch for that call only (nested calls dispatch normally). Permitted only in derived instance implementations (and constructors after `super(...)`). `super` is not a first-class value, cannot access fields, cannot target unresolved `abstract` contracts, and cannot select arbitrary ancestors (`super.super`).
* **Upcasts & Conditionals:** Implicit and explicit `as` upcasts to any ancestor are permitted. In a conditional `? :` without outer context, if one arm is an ancestor of the other, infer that ancestor; do not infer a common ancestor of sibling classes (an explicit compatible base context allows sibling arms). Arrays, slices, and callable signatures remain invariant.

### 9.7 Polymorphism, Overrides and Abstract Contracts

* **Default Class Polymorphism:** In ordinary and `abstract` classes, newly introduced `public` and `protected` instance methods and accessors are overridable by default unless marked `final`. `private`, `static`, newly `final`, and newly introduced `class[final]` methods/accessors are statically selected (no `virtual` keyword exists).
* **Overrides (`override`):** Implementing or replacing an inherited overridable contract MUST use `override`. Exact match is required for member/accessor category, accessibility, parameter count/order/types/qualifications/voidability, return type/voidability, and failability + exact nominal error type (no covariance or contravariance). Parameter names, `inline`/`noinline`, `section`, and `aspect` may differ. Accessors are overridden independently.
* **Finality (`final`):** `function[final]` on a newly introduced public/protected instance method/accessor in an extensible class prevents overriding and creates no class dispatch slot. `function[override, final]` seals an inherited contract while retaining its inherited dispatch slot. Explicit `final` MUST be rejected on `private`, `static`, `abstract`, and `class[final]` declarations.
* **Abstract Contracts (`abstract`):** Only `class[abstract]` may declare bodyless `public`/`protected` instance `function[abstract]` methods or accessors. `override, abstract` (re-abstraction) MUST be rejected. Every concrete (`ordinary` or `final`) class MUST fulfil all inherited abstract contracts with compatible overrides, even if never instantiated.
* **Dispatch & Construction:** Calls dispatch on the actual concrete class in O(1) time independent of inheritance depth and method count. Because the concrete class descriptor is established before any initialisers or constructor code (§9.4), actual-class dispatch applies throughout construction (reading unestablished derived state is UB).

### 9.8 Interfaces and Interface Dispatch

* **Declaration:** Module-level `export? interface Name { ... }` (no definition parameters, no trailing semicolon, no interface inheritance). MUST contain at least one bodyless instance method or accessor contract (`function`, optional `get`/`set`/`voidable`/`failable: E` on methods; no `public`/`private`/`protected`, `abstract`, `override`, `final`, `static`, fields, constants, signals, constructors, or bodies). Interface members are inherently `public`.
* **Implementation:** A class (`ordinary`, `abstract`, or `final`—never `static`, `allocator`, or data types) declares participation via `implements I1, I2` (nonempty, no duplicates, no trailing comma). Derived classes inherit interface participation transitively and MUST NOT redundantly re-list inherited interfaces.
  * Each contract MUST be satisfied by an exact-matching `public` instance method or accessor in the class hierarchy (no `override` is required solely for implementing an interface; ordinary fields cannot satisfy accessors).
  * `class[abstract]` MUST establish a matching `public` declaration (implemented or `abstract`) for every contract of its interfaces; concrete classes MUST fulfil all contracts.
* **Conversions & Dispatch:** Implicit and explicit `as` conversions are permitted from any resolved class reference whose static class type establishes the interface directly or by inheritance. Conditional expressions with distinct implementing arms require explicit interface context. Interface calls dispatch in O(1) time to the actual concrete class's implementation (including overrides and `final` methods).

### 9.9 Physical Object Representation, Descriptors and Queries

* **Complete Object Layout:**
  * **Header:** Every concrete object of an extensible class, derived class (including `class[final]` descendants), or interface-implementing class (including standalone `class[final]` implementers) MUST contain exactly one hidden pointer-sized class descriptor binding at offset 0. Standalone `class[final]` classes without interfaces and all instance `allocator`s have no header.
  * **Base Prefix & Fields:** Single inheritance uses base-first layout, preserving the complete base prefix (including base trailing padding) with inherited offsets unchanged. Declared instance fields, embedded objects/arrays, signals, and inline `Storage[N]` reservations follow in declaration order at the earliest offsets satisfying their alignments. Round complete size up to aggregate alignment (minimum positive size: 1 byte if headerless, pointer size if header-bearing).
  * **Shared Descriptors:** Each required concrete descriptor is shared, immutable, and dispatch-only (omitting size, alignment, and release fields). Both class virtual dispatch and interface dispatch MUST execute in O(1) time. The exact internal layout of class and interface dispatch tables is IMPLEMENTATION-DEFINED (and MAY require whole-program index assignment for final executables in V1). Descriptors are emitted in identifiable compiler sections (e.g., `.vyr.descriptors`, `.vyr.interface_tables`).
	  * *Note (Informative):* The initial V1 compiler may use a bidirectional anchor where class dispatch slots precede the anchor (`-ptrSize * (k + 1)`) and an application-wide indexed interface table begins at the anchor (`+ptrSize * j`).
* **Thin References & Zero Absence:** Class, interface, and instance allocator references are one native pointer wide (4 bytes on Teensy 4.1). Ordinary and `voidable` reference slots have identical size and alignment. On initial targets, all-zero encodes `voidable` absence; consequently, no valid class or instance allocator object (including embedded objects) may start at address zero (statically established violation is a compilation error; dynamic establishment is UB).
* **Representation Queries:** `SIZE`, `ALIGNMENT`, `OBJECT_SIZE`, and `OBJECT_ALIGNMENT` are compile-time `usize` type-qualified queries (and are reserved as member names in all `class`, `interface`, and `allocator` declarations):

| Category | `SIZE` / `ALIGNMENT` | `OBJECT_SIZE` / `OBJECT_ALIGNMENT` |
| --- | --- | --- |
| Concrete `class` / Instance `allocator` | Reference | Complete object |
| `class[abstract]` / `interface` | Reference | Rejected |
| `class[static]` / `allocator[static]` | Rejected | Rejected |

* **Finite Representation Dependencies:** Reject cyclic compile-time representation dependencies (including through `SIZE`/`OBJECT_SIZE`/`ALIGNMENT`/`offsetOf`, extents, capacities, and constants) even if unused. Independently represented reference cycles (e.g., `Array<Node>[4]`) remain permitted.

---

## 10. Storage Providers, Allocators, Release and Memory Safety

### 10.1 Fundamental Memory Model and Providers

Vyr separates **storage** (a reservation with capacity, alignment, location, duration, and placement), **provider** (the source managing that reservation), **value** (typed data), and **binding** (scoped access with permissions). Storage duration, contents lifetime, and binding scope are independent.

| Provider Category | Selection & Responsibility |
| --- | --- |
| Local | `Memory.local` (default for local passive variables, raw reservations, and unqualified `new`); compiler-managed lexical duration. |
| Persistent | `Memory.static`; compiler/linker-managed program-duration reservation, one per semantic site. |
| Allocator-managed | Explicit `allocator[static]` name or valid concrete `allocator` reference expression; explicit `allocate`/`deallocate` contract. |
| External | Pre-existing storage accessed via `at` (§7.9), not acquired via `on`. |

`Memory` is an intrinsic namespace containing only `local` and `static`; neither is a storable value. There is no ambient allocator, root heap, universal allocator interface, or implicit fallback.

### 10.2 Local and Persistent Storage

* **Local (`Memory.local`):** Requires statically known size and alignment; acquired per lexical execution (including recursion and loop iterations), expires on lexical exit after pending defers, and cannot be explicitly released early. Available stack capacity, including call frames, local storage, recursion and by-value arguments, is a platform/execution-environment responsibility. Stack exhaustion is UB; no mandatory language panic, recoverable allocation failure, stack guard or runtime exhaustion check is supplied. Platform-specific detection and containment MAY be provided.
* **Persistent (`Memory.static`):** Has statically known capacity/alignment and one reservation per semantic declaration or construction site for program duration (including across recursion and inlining).
  * Executable persistent passive declarations initialise on **every execution** (no once-only or lazy guard); re-execution preserves compatible storage designations, while `uninitialized` establishes no valid value. An executable persistent raw `Storage[N]` declaration performs neither initialisation nor replacement.
  * Repeated persistent `new` construction retires the previous complete object (including embedded descendants and dependent accesses) upon successful acquisition before evaluating arguments; abandonment does not restore the retired identity. Recursive or concurrent overlapping construction at one persistent site is UB.
* **Eligible Standalone Acquisitions:** Standalone `on` selection applies to passive typed variables (primitives, enums, errors, composites, `String[N]`, fixed `Array<T>[N]` as one reservation), raw `Storage[N]`, and `new` object construction. Standalone `on` selection on a single object/callable reference slot, ordinary storage binding, or slice descriptor MUST be rejected.

### 10.3 Raw Storage (`Storage[N]`) and Explicit Replacement (`[replace]`)

* **`Storage[N]`:** Declares a non-value raw reservation of `N` bytes (positive compile-time `usize` for local, persistent, and embedded fields; runtime-evaluable positive `usize` for allocator-backed standalone reservations; zero capacity is a compilation error when static and UB when dynamic). No value initialiser (including `uninitialized`) is permitted.
  * Permitted as standalone declarations and inline fields of classes/allocators; prohibited as `type`/`layout` fields.
  * Cannot be assigned, copied, passed, returned, indexed, or used as an array element. Exposes `addr r`, `r.SIZE` (captured requested capacity), and `r.ALIGNMENT` (guaranteed requested alignment). While the original standalone binding remains in scope, these three queries remain valid even after allocation invalidation without accessing the target.
* **Explicit Passive Replacement (`[replace]`):** Permitted on an eligible `writable` typed address mapping declaration (e.g., `var[replace] second = writable f32 at (addr region);`) or `writable` mapped slice declaration (observational replacement MUST be rejected).
  * At establishment (for mapped slices, only after operand evaluation and mandatory validation succeed), ends the lifetimes of all completely covered eligible passive contents—even when the replacement type is identical—leaving the new contents uninitialised until written.
  * An empty mapped slice replaces nothing. Replacement MUST wholly cover affected values/constituents and cannot override `readonly` storage. This explicitly establishes new typed contents rather than allowing incompatible live aliases (§7.9). For a slice, replacement invalidates element access only for elements whose contents lifetimes end; unaffected elements remain valid. Reinitialisation never revives previous bindings.

### 10.4 Alignment and Section Placement

* **`[alignment: N]`:** Requires a positive compile-time power of two, not weaker than natural alignment (raw `Storage[N]` defaults to 1 byte). Permitted on eligible passive storage declarations, raw reservations, and `var[embedded]` fields. Prohibited on standalone reference slots, `new`, and `release`. Stronger placement alignment never changes `T.SIZE`, `T.ALIGNMENT`, `T.OBJECT_SIZE`, `T.OBJECT_ALIGNMENT`, or array stride.
* **`[section: "name"]`:** Requires one double-quoted literal (§2.3). Permitted on independently placed persistent reservations (static fields, executable persistent declarations, persistent `new`) and implemented methods (§14.8). Prohibited on local/allocator storage, embedded fields, local reference slots, and constants. Explicit placement MUST preserve the startup initialisation contract of the reservation, including the no-initialisation guarantee for explicitly `uninitialized` static storage (§14.8).
* **`[native: "name"]`:** Permitted on independently emitted passive static data and fixed static raw reservations (§14.8).
* Unsupported placement or alignment MUST fail compilation or linking.

### 10.5 Dedicated Allocators

Only a declared `allocator` (concrete instance allocator) or `allocator[static]` (static allocator) is eligible as an allocator provider. Both MUST implement exactly one each of the following public methods (ordinary methods, not properties; implicitly static in `allocator[static]`):

```typescript
public function[failable: AllocationError] allocate(size: usize, alignment: usize): address
public function deallocate(location: address): void
```

* **Allowed & Prohibited Members:** Allocators may declare ordinary passive/reference fields, inline `Storage[N]` reservations, constants, ordinary methods, statically dispatched properties, and `assert[static]`. Instance allocators may declare one constructor (or receive an implicit public parameterless constructor). Prohibited: inheritance, interfaces, `abstract`/`override`/`final`/`protected` members, signals, linker constants, embedded class objects, and embedded allocator instances.
* **Contract:**
  * A valid `allocate` request has positive `size` and power-of-two `alignment`. Success returns a contiguous raw region of at least the requested capacity, aligned to the requested alignment. The reservation MUST remain stable, valid and non-conflicting with other independently live allocations for its allocation lifetime, while its provider and required backing dependencies remain live. Hierarchical suballocation within a parent backing reservation is permitted. The caller may rely only on the requested capacity and alignment; success establishes raw storage, not initialised typed contents. A success that violates the allocation contract is UB. Address zero is a valid raw address (not a failure sentinel), though unsuitable for establishing an object on zero-absence targets (§9.9).
  * Valid unsatisfied requests fail with `AllocationError` (§11.5.2) while preserving all live allocations and allocator invariants. A direct call to `allocate` with invalid size or alignment is a contract violation (UB), even when statically apparent; diagnostics are optional. Language-managed acquisitions instead follow §10.6.
  * `deallocate` is non-failable and receives only the original allocation base address. Wrong provider, interior/wrong address, repeated release, invalid provider/backing, or violated allocator ordering (e.g., LIFO) is UB.
  * Ending an allocator's or its backing storage's lifetime invalidates all dependent allocations; subsequent use or release of invalidated allocations is UB.

### 10.6 Acquisition Grammar, Sequencing and Incomplete Cleanup

`on` introduces the provider clause (`Memory.local`, `Memory.static`, static allocator name, or concrete allocator reference expression). An unparenthesised trailing `failed` handler after `on` belongs to the acquisition; resolve a voidable or failable provider expression inside parentheses (e.g., `new Task() on (getPool() void { return void; }) failed { ... }`). In construction, an intrinsic provider ends immediately after `Memory.local` or `Memory.static` (subsequent postfix operations apply to the constructed result).

* **Request Validity:** Statically established invalid language-managed requirements MUST be rejected at compilation; runtime-invalid requirements (including a zero runtime capacity) are UB, not recoverable allocation failures. Valid unsatisfied requests fail with `AllocationError`.
* **Exact Request Sizes:** Pass exact byte quantities to `allocate`: passive typed storage uses stored size and natural (or strengthened) alignment; raw storage uses evaluated capacity and declared alignment; `new T(...)` uses `T.OBJECT_SIZE` and `T.OBJECT_ALIGNMENT`. Stronger placement never rounds up `size`.
* **Mandatory Destination-First Order:**
  1. Determine required representation and evaluate runtime raw capacity once (if applicable).
  2. Evaluate and capture the provider once.
  3. Acquire storage. On `AllocationError`, run the mandatory `failed` handler and MUST NOT evaluate initialisers or constructor arguments.
  4. For class construction, establish the required concrete class descriptor binding (§9.4, §9.9). Evaluate initialiser/constructor arguments left to right and initialise contents.
  5. Establish the resulting binding or reference on normal completion.
* **Failure Handlers:** Allocator-backed acquisition MUST have an explicit `failed` handler (even when discarded). Passive and raw acquisition handlers MUST transfer control away or not complete normally; `new` handlers MAY `yield` a compatible replacement reference (retaining its actual provenance). Local and persistent acquisitions are non-failable.
* **Incomplete-Acquisition Cleanup:** If normal control flow or recoverable failure abandons an allocator-backed acquisition after step 3 succeeds but before initialisation completes, run applicable inner scope defers, invoke `deallocate` on the captured provider with the acquired base address alone, and then continue outer scope cleanup. `Panic` performs no cleanup.

### 10.7 Explicit Release (`release`) and Deferred Operations (`defer`)

* **Explicit Release:** `release operand on provider;` (no definition parameters).
  * **Eligible Operands:** Independently allocator-backed named passive typed variables, raw `Storage[N]` reservations, and resolved valid object references (class, base, abstract, interface, or concrete instance allocator). For passive/raw operands, capture the allocation base without reading contents (uninitialised contents or absent error slots do not prevent release). For object references, evaluate once to obtain the complete allocation base in O(1) time without consulting the class descriptor.
  * **Mandatory Direct-Origin Rejection:** Reject directly established ineligible origins—constants, passive temporaries, raw addresses, bindings, direct local/persistent constructions, direct embedded fields/elements, and conditionals where both arms are directly ineligible—stripping transparent parentheses and eligible reference conversions. Indirect invalid origins are UB.
  * **Execution:** Capture operand base address once, then evaluate and capture provider once, then invoke `provider.deallocate(base)`. Client allocation and contents lifetimes end upon entering `deallocate` before any deallocation entry hooks or body execute. All aliases become stale (not absent); no slots are cleared, no destructors run, and no independent referenced allocations are released.
* **Deferred Operations (`defer`):**
  * **Eligible Forms:** Non-failable ordinary static/instance/virtual/`super`/native/external/assembly method calls (returning non-`never`), non-failable static callable-reference calls, and `defer release operand on provider;`. Prohibited: failable calls, `never` calls, direct handlers attached to the deferred call, assignments, blocks, properties, signal operations, `.forEach`, `.fill`, `.append`, and `defer super()`.
  * **Registration & Execution:** Evaluate and capture receiver/callee, arguments (including required string capacity checks), or release base + provider once at registration; registration completes only after all captures succeed. Ordinary/voidable results are discarded at execution. Registered operations run on normal lexical exit (`fallthrough`, `return`, `break`, `continue`, `yield`, `fail`), inner-to-outer and LIFO within each scope, before local storage expires. Earlier release does not cancel a deferred release (later execution is UB). `Panic` bypasses all pending defers. Native atomic operations and fences cannot be directly deferred; an otherwise eligible ordinary wrapper method may be deferred (§14.3.1).

### 10.8 Memory Safety and Responsibilities

Vyr V1 has no borrow checker, lifetime annotations, garbage collection, reference counting, or mandatory provenance tracking. The compiler enforces declared type/access compatibility, storage acquisition/release syntax and direct-origin rules, allocator contracts, and evaluation/cleanup ordering. The programmer is responsible for valid lifetimes, addresses, provider identity, backing dependencies, allocator release ordering, resource cleanup, leak avoidance, and synchronisation (§14.1). Consuming invalid external typed representations (e.g., invalid `boolean`, `char`, `enum`, `String[N]`, or callable bits) is UB.

---

## 11. Callables, Voidability, Errors and Panic

### 11.1 Method Declarations, Signatures and Parameter Matrix

All executable functions belong to classes or dedicated allocators. Method identity is `(declaring type, name, member/accessor category)`; signature is `(ordered parameter contracts, return type, voidability, failability + exact error type)`. Signatures are strictly invariant; overloading is prohibited.

* **Parameters:** `name: [voidable] Type` (comma-separated, no defaults, no named or variadic parameters). Parameter bindings are immutable except qualified `Slice<T>` parameters (§6.1.3). `void` and `never` are not parameter types.
* **Argument Evaluation:** Evaluate receiver/indirect callee once before arguments; evaluate arguments left to right once, completing each argument's value formation (including checked string copies) before the next.
* **Qualified Access Arguments:** Every source-level argument supplying an ordinary storage binding or qualified slice parameter MUST explicitly use the required access mode (`view` or `writable`), including forwarding an existing binding or slice. Examples: `Mixer.process(view buffer);`, `Mixer.modify(writable buffer);`. An eligible explicit mapping or literal-backed view already expresses its access mode; no redundant prefix is required. Bare value expressions MUST NOT implicitly form or forward these access arguments. Storage access compatibility, permission reduction and exact volatility remain governed by §4.1, §6.1.3 and §7.8–7.9. This applies to direct and indirect calls, constructors, eligible setter arguments and signal emission; compiler-internal forwarding of already formed arguments does not require another source expression.
* **Method Definition Parameter Compatibility Matrix:** Each row lists compatible *other* method parameters (unlisted pairs are prohibited; category, signature, and body rules apply independently):

| Parameter | Compatible Other Parameters |
| --- | --- |
| `static` | `inline`, `noinline`, `extern`, `native`, `asm`, `entry`, `panic`, `voidable`, `get`, `set`, `aspect`, `failable`, `section` |
| `inline` | `static`, `native`, `voidable`, `get`, `set`, `entry`, `override`, `final`, `aspect`, `failable`, `section` |
| `noinline` | `static`, `extern`, `native`, `asm`, `entry`, `panic`, `voidable`, `get`, `set`, `override`, `final`, `aspect`, `failable`, `section` |
| `extern` | `static`, `noinline` |
| `native` | `static`, `asm`, `inline`, `noinline`, `entry`, `aspect`, `section` |
| `asm` | `static`, `native`, `noinline`, `section` |
| `entry` | `static`, `native`, `inline`, `noinline`, `aspect`, `section` |
| `panic` | `static`, `noinline`, `section` |
| `voidable` | `static`, `inline`, `noinline`, `get`, `abstract`, `override`, `final`, `aspect`, `failable`, `section` |
| `get` | `static`, `inline`, `noinline`, `voidable`, `abstract`, `override`, `final`, `aspect`, `section` |
| `set` | `static`, `inline`, `noinline`, `abstract`, `override`, `final`, `aspect`, `section` |
| `abstract` | `voidable`, `get`, `set`, `failable` |
| `override` | `inline`, `noinline`, `voidable`, `final`, `get`, `set`, `aspect`, `failable`, `section` |
| `final` | `override`, `inline`, `noinline`, `voidable`, `get`, `set`, `aspect`, `failable`, `section` |
| `aspect` | `static`, `inline`, `noinline`, `native`, `entry`, `voidable`, `get`, `set`, `override`, `final`, `failable`, `section` |
| `failable` | `static`, `inline`, `noinline`, `voidable`, `abstract`, `override`, `final`, `aspect`, `section` |
| `section` | `static`, `inline`, `noinline`, `native`, `asm`, `entry`, `panic`, `voidable`, `failable`, `get`, `set`, `override`, `final`, `aspect` |

### 11.2 Static Method References, Inlining, Native ABI and Entry

* **Static Method References:** Only static methods produce first-class callable values (`function[voidable?, failable: E?](paramTypes...): ReturnType`; parameter names omitted). Validate signatures recursively when the type is formed, even if unused. Exact signature compatibility required (including qualified slice parameters/returns). Non-nullable (`uninitialized` permitted); eligible in locals, parameters, returns, class fields, constants, and standalone arrays; prohibited recursively in `type`/`layout`. Representation is IMPLEMENTATION-DEFINED (supports `SIZE`/`ALIGNMENT`; no equality or `as address` conversion). General lambdas/closures are prohibited.
* **Inlining:** `inline` MUST inline eligible direct calls independently of optimisation (failure is a compilation error); `noinline` prohibits inlining. Reject `inline` on `extern`, `asm`, and statically selected recursive cycles (direct or mutual, computed on the validated composed source before optimisation; virtual/interface calls remain dynamic for this check, while `super` and new non-overridable calls are statically selected).
* **Native & External Methods (`extern: "sym"`, `native: "sym"`):** Static only, target-native ABI (§14.6), exact case-sensitive ASCII symbol name. Eligible native types: fixed-width integers/floats, `usize`, `isize`, `address`, and return-only `void`/`never`. All declarations naming one exact native symbol MUST agree in signature (and MUST NOT conflict with native data symbols, §14.8). `addr` directly on an accessible `native`, `extern`, or `asm` static method yields its native executable entry address (`address`).
* **Standalone Assembly (`asm`):** Static only, raw target assembly body, no compiler-inserted prologue/epilogue/checks, never inlined, target-native ABI. Calls to opaque `asm`/foreign methods conservatively assume reads/writes of all accessible storage.
* **Internal ABI:** All linked Vyr components MUST use compatible target representations, object layouts and offsets, class and interface dispatch metadata (including indices and slots), callable representations, completion encodings and internal calling conventions. Incompatible components MUST NOT be silently combined; the implementation must use compatible build settings or reject the combination. Vyr V1 provides no guarantee of private binary compatibility across compiler versions or incompatible build configurations. Native boundary compatibility is a separate requirement. This does not prescribe a descriptor layout (§9.9).
* **Application Entry (`entry`):** Exactly one static ordinary Vyr method per executable (libraries exempt), zero parameters, return type `void`, `i32`, or `never` (incompatible with `extern`, `asm`, `voidable`, `failable`, `panic`). The compiler MUST emit and retain `__vyr_entry(): i32` under the target-native ABI: `void` maps to `0` after cleanup/exit hooks, `i32` passes through, `never` does not return. A separate `native: "name"` export on the entry method retains its declared source signature.

### 11.3 Return Semantics

Every explicit return MUST be `return expr;` or `return void;` (bare `return;` MUST be rejected everywhere). Return expressions are captured before lexical cleanup and aspect exit hooks. Internal transfer of a captured reference after cleanup is not a new semantic consumption; subsequent source-level consumption of a stale returned reference is UB. Returning ordinary `view T`/`writable T` bindings is prohibited; qualified `Slice<T>` returns are permitted.

### 11.4 Voidability (`voidable`) and Absence Handling

* **Callable Voidability (`function[voidable]`):** Permits a value-returning method or getter to complete normally with a value or with `void` (prohibited on `void`, `never`, constructors, `set`, `entry`, `panic`, `extern`, `native`, `asm`). Voidable methods MUST NOT fall through normally.
* **Persistent & Parameter Voidability:** Eligible for **object references** (class, interface, instance allocator) and **complete errors** (`E`) only:
  * Storage: `var[voidable] name: Type = ...;` (explicit type required; `= void` establishes legitimate absence; no implicit default).
  * Parameters: `name: voidable Type` (including absence-aware setters).
  * Collection elements: `Array<voidable RefType>[N]` and `Slice<voidable RefType>` (object references only, not errors).
  * Voidable error slots/parameters reject direct `addr`, `view E`, and `writable E` even after a presence test.
  * The physical representation, size and alignment of voidable complete-error storage and parameters (`voidable E`) are IMPLEMENTATION-DEFINED and need not match ordinary `E`. Absence MUST be distinguishable from every valid `E` value, including an error whose identifier and data are both zero. Linked components MUST use compatible representations and calling conventions (§11.2).
* **Handling & Resolution:** Postfix `void { ... }` attaches to an eligible individual invocation, getter, slot, parameter, or indexed voidable element (ignoring redundant parentheses).
  * In a value-consuming context, every normally continuing path in `void { ... }` MUST `yield expr;` of the source's declared value type (qualified slice yields require explicit `view`/`writable`). `yield void;` is prohibited.
  * On an ordinary `void` call or an immediately `discard`ed voidable source, `void { ... }` may fall through and MUST NOT `yield`.
* **Presence Tests & Direct Transfers:**
  * `expr == void` and `expr != void` (either operand order; `void == void` rejected) test any potentially absent source without flow-sensitive refinement.
  * Compatible voidable **object-reference** sources support direct transfer/forwarding to voidable slots, elements, parameters, setters, and voidable returns without a `void` handler (even when a `failed`-only suffix is present).
  * Compatible voidable **error** slots/parameters transfer to matching voidable error slots/parameters/setters, while potentially absent error calls/getters and returns require explicit resolution.

### 11.5 Recoverable Failures (`error`, `failable`, `fail`, `failed`)

#### 11.5.1 Error Declarations and Values

```text
error-declaration ::= "export"? "error" identifier "{" error-item ("," error-item)* ","? "}"
error-item        ::= identifier ("=" constant-expression)?
```

* Module-level only, nonempty, nominal value type, no user fields/methods/inheritance/aspects. Reject identifier names `ID`, `id`, and `data`.
* **Identifier Type `E.ID`:** Distinct nominal `u32` enum. First member defaults to `0`; subsequent omitted values increment the preceding value by 1 (compile-time error on overflow or collision). Explicit `as` and `canCast` conversions are permitted between `E.ID` and `u32` only.
* **Complete Error `E`:** Value type with two read-only fields: `id: E.ID` and `data: usize`. Constructed via `E.Code()`, `E.Code(n)`, `E(idVar)`, or `E(idVar, n)` (omitted `n` defaults to `0`). `==` and `!=` compare both fields for the same nominal `E`; no ordering. Eligible in `type`, arrays, slices, constants, ordinary/voidable storage, and raw mappings; prohibited in `layout` (where `E.ID` is permitted), aspect configuration, and retained aspect state. Physical layout is IMPLEMENTATION-DEFINED (supports `SIZE`/`ALIGNMENT`).

#### 11.5.2 Failable Contracts, `fail` and `failed`

* **Contract:** `failable: E` names exactly one nominal error type. Eligible on ordinary/abstract/override/interface methods and static callable-reference types. Prohibited on constructors, accessors, `never`, `extern`, `native`, `asm`, `entry`, `panic`, and signal subscribers. Overrides, interface implementations, and callable references MUST match failability and exact nominal `E`.
* **`fail expr;`:** Evaluates and captures one value of the enclosing callable's exact `E`, executes lexical defers (inner-to-outer, LIFO) and applicable aspect exit hooks, and exits on the failure path. No implicit propagation.
* **Mandatory `failed` Handler:** Every failable call or allocator-backed acquisition MUST attach a postfix `failed { ... }` or `failed (binding) { ... }` (even under `discard`). If both `void` and `failed` appear on one operation, `void` MUST precede `failed`; they are mutually exclusive siblings.
  * The optional `binding` is immutable of type `E`, addressable for `addr`/`view` (not `writable`), expiring at handler block exit.
  * In a value-consuming context, every normally continuing path MUST `yield` a resolved value of the operation's successful type (no fallthrough). For `void`-returning calls or immediately `discard`ed calls, fallthrough is permitted and `yield` is prohibited.
* **Compiler-Provided Errors:**
  * `SignalError`: `CapacityExceeded` (`data` = capacity), `SubscriptionNotFound` (`data` = 0).
  * `AllocationError`: `OutOfMemory` (`data` = requested bytes), `UnsupportedAlignment` (`data` = requested alignment), `RequestTooLarge` (`data` = requested bytes), `RegionUnavailable` (allocator-defined), `Other` (allocator-defined).

### 11.6 Panic and Fatal Failure

Panic is a non-returning, non-recoverable containment boundary. Panic MUST NOT unwind the stack or execute pending `defer`s, incomplete-acquisition releases, or aspect exit hooks. A panic inside the panic handler re-enters the handler without mandatory recursion protection.

* **Handler Designation:** `function[static, panic] name(info: PanicInfo): never` (omit `static` in `class[static]`). Exactly one per final executable (libraries exempt); incompatible with `entry`, `extern`, `native`, `asm`, `inline`, `failable`, `voidable`, and `aspect`. Ordinary Vyr code MUST NOT directly call or capture the panic handler.
* **Explicit Panic:** `Panic.raise("diagnostic literal");` accepts one compile-time double-quoted diagnostic literal (not a `String[N]` or `Slice<char>`) and has `never` control-flow semantics.
* **Compiler-Provided:** **PanicInfo**:
    ```
    type PanicInfo {
        readonly reason: PanicReason;
        readonly location: address;
        readonly message: address;
        readonly messageLength: usize;
    }
    ```
    
    - `reason`: The `PanicReason` code describing the failure.
    - `location`: The target code address of the panic site (e.g., the return address captured at panic entry), or `0` if unavailable.
    - `message` / `messageLength`: For `Panic.raise("...")`, `message` is the address of the retained static UTF-8 byte sequence and `messageLength` is its byte length (may be `0` for `""`). For non-explicit panics (or panics raised via `__vyr_panic`), `message` is `0` and `messageLength` is `0`.

* **Native Boundary:**
    - Retain `__vyr_panic(reason: u32, location: address): never` under the target-native ABI for runtime-generated panics and foreign/assembly callers; it constructs `PanicInfo` with `message = 0, messageLength = 0` and invokes the designated `panic` handler.
    - `Panic.raise("...")` invokes the panic handler (directly or via an internal compiler entrypoint) with `reason = PanicReason.Explicit`, `location`, and the retained UTF-8 `message` and `messageLength`, avoiding extra arguments at implicit runtime check sites.


#### Unified Failure Classification

| Condition | Classification |
| --- | --- |
| Invalid checked conversion, integer `/`/`%` by zero, invalid shift, index, range, mapped/derived slice representation, or string capacity | Compilation error if statically known (§13.4); else **Panic** |
| Floating-point division by zero | IEEE 754 result |
| Structural signal operation during active dispatch, or dispatch depth overflow | **Panic** |
| Full signal `add` or missing `remove` outside dispatch; valid unsatisfied allocator request | Recoverable **Failure** (`SignalError` / `AllocationError`) |
| Statically established invalid language-managed allocation requirement | Compilation error (§10.6) |
| Runtime-invalid language-managed allocation requirement; invalid direct allocator request or successful allocation violating its contract | **UB** (§10.5–10.6) |
| Legitimate `void` completion | Normal completion |
| Semantic uninitialised read, stale reference, expired storage/character access, data race, invalid external representation, wrong allocator/origin, repeated release, dynamically invalid typed mapping (§7.9), dynamic object at address 0, stack exhaustion (§10.2) | **UB** |
| Hardware fault | Not automatically a language panic |

---

## 12. Compile-Time Aspects and Signals

### 12.1 Compile-Time Aspects (`aspect`)

#### 12.1.1 Declarations, Hooks and State Transfer

An `aspect` is a module-level compile-time declaration providing reusable entry (`before`) and exit (`after`) hooks for eligible callable implementations. Aspects are not types, values, or classes: they MUST NOT be instantiated, used as types/providers, addressed, inherited, or directly invoked.

```text
aspect-declaration ::= "export"? "aspect" identifier ("(" config-params? ")")? "{" aspect-member* "}"
aspect-member      ::= const-declaration
                     | "before" "(" ")" ":" ("void" | state-type) block
                     | "after" "(" (identifier ":" state-type)? ")" ":" "void" block
```

* **Body & Scope:** Contains only `const` declarations and hooks (at least one hook; at most one `before` and one `after`; no runtime fields, methods, constructors, or aspect-body `assert[static]`). Hooks resolve names in the aspect's declaring module and have independent lexical scopes (no access to target `this`, parameters, locals, or result; no privileged private/protected access). Hooks may resolve aspect constants regardless of textual position, while constant initialisers retain declaration-before-use.
* **Hook Signatures & State Matching:**
  * Stateless: `before(): void` and/or `after(): void`.
  * Stateful: `before(): T` MUST be paired with `after(state: T): void` with exact type identity for `T` (omitted/stateless `after` or mismatched `T` MUST be rejected).
  * **Eligible State Types `T`:** Ordinary data values—primitives (including `address`), enums (including `E.ID`), eligible `type`/`layout` values, fixed arrays of eligible data, and `String[N]`. Excluded recursively: object references, callable references, storage bindings, slices, complete errors (`E`), `void`, and `never`.
* **Hook Control Flow & Storage:**
  * Stateful `before` MUST produce `T` via `yield expr;` on every normally continuing path (at least one reachable `yield`; nested `void`/`failed` handlers retain their own `yield` target).
  * Direct `return` targeting a hook (including `return void;`) and direct `Memory.static` reservations inside hooks MUST be rejected.
  * Hook-local `defer`s run at normal exit of that hook (after capturing yielded state in `before`). Hooks cannot directly `fail`; internal failable calls must be handled locally.
  * Each runtime invocation retains independent state per application.

#### 12.1.2 Compile-Time Configuration Parameters

* **Parameters:** Optional comma-separated explicitly typed parameters (no defaults, named args, variadics, or dependent parameter types). Parameterless declarations may omit `()` or write `()`.
* **Eligible Config Types:** Immediately evaluable compile-time data—integers, floats, `boolean`, `char`, `usize`, `isize`, immediate `address`, enums (including `E.ID`), eligible composites, fixed arrays, and `String[N]`. Excluded recursively: relocatable addresses, callable/object references, bindings, slices, complete errors (`E`), and `volatile` data.
* **Arguments & Validation:** Arguments MUST be fully evaluable constant expressions resolved in the application context. Parameters are immutable compile-time values usable anywhere constants of their type are eligible (including local array extents and state types `T`). Validate independently resolvable rules even if unapplied; validate parameter-dependent rules for every concrete application (even in unused/unreachable methods).

#### 12.1.3 Application, Eligibility and Execution Order

* **Application Syntax:** `aspect: app` or `aspect: [app1, app2, ...]` (no trailing comma, no nested lists, no duplicate resolved aspect declaration in one list). Eligibility of `aspect` is enforced even for `aspect: []`.
* **Eligible Targets:** Implemented ordinary methods (instance/static, virtual/override/final, `native`, `void`/`i32` `entry`), implemented getters/setters, and allocator methods (including `allocate`/`deallocate`). Prohibited: `never` methods (including `never` `entry`), constructors, `abstract` methods, interface contracts, `extern`, standalone `asm`, and `panic` handlers.
* **Implementation-Level Composition:** Aspects belong to the implementation, not the signature or contract. Overrides do not automatically inherit aspects; `super` runs the selected base implementation's aspects; callable references and signal subscriptions invoke the composed implementation.
* **Normal Execution Order:**
  1. Caller evaluates receiver/callee and arguments and selects implementation.
  2. Run `before` hooks in list order (each completing its own local cleanup and capturing state before the next).
  3. Run the method body and capture its legitimate completion (value, `void`, absence, or recoverable `fail` error).
  4. Run method-local scope cleanups (`defer`s and incomplete-acquisition releases).
  5. Run `after` hooks in **reverse** list order (each completing its own local cleanup before the next).
  6. Deliver the captured completion to the caller.
* **Panic:** Any `Panic` or non-returning path in an entry hook, body, cleanup, or exit hook prevents all subsequent hooks, body execution, pending cleanups, and result delivery.
* **Synchronisation:** Aspect composition provides no implicit atomicity, barrier, or exclusion; platform exclusion hooks must obey §14.4. Native atomic operations and fences cannot directly receive aspects; ordinary wrapper methods retain ordinary aspect eligibility (§14.3.1).

---

### 12.2 Signals and Subscriptions (`signal`)

#### 12.2.1 Declarations, Storage and Authority

A `signal` is a dedicated class member (never a first-class value, type, or interface member) with fixed inline or static capacity:

```text
signal-declaration ::= accessibility "signal" "[" signal-parameter ("," signal-parameter)* "]"
                       identifier "(" method-parameter-list? ")" ";"
signal-parameter   ::= "static" | "capacity" ":" const-usize
```

* The definition list MUST contain exactly one `capacity` and at most one eligible `static` flag; their order has no significance (§2.3, Appendix A.2). `capacity` MUST be a positive compile-time `usize` expression. Instance signals reserve full subscriber storage inline in the object (included in `OBJECT_SIZE`); static signals have one static list.
* **Initial State:** Each instance signal is established empty (count 0, active depth 0) once at its declaring level during construction (§9.4); static signals start empty in the static image.
* **Access & Inheritance:** Signals are inherited and non-virtual (no overriding, hiding, or overloading). Ordinary `public`/`protected`/`private` accessibility governs subscription, removal, and inspection. **Publisher authority** (`emit` and `clear`) belongs **only** to the declaring class (and for instance signals, only through direct `this` on the declaring instance).

#### 12.2.2 Operations and Restricted Binding

| Member | Result | Required Behaviour |
| --- | --- | --- |
| `add(method)` | `void`, `failable: SignalError` | Append registration (duplicates allowed). If full, fail with `SignalError.CapacityExceeded(capacity)` without mutation. |
| `remove(method)` | `void`, `failable: SignalError` | Remove most recent match. If absent, fail with `SignalError.SubscriptionNotFound()` without mutation. |
| `removeAll(method)` | `usize` | Remove all matches; return count removed (`0` if absent). |
| `contains(method)` | `boolean` | Return `true` iff at least one match exists. |
| `count` | `usize` | Read-only runtime registration count (including duplicates). |
| `capacity` | `usize` | Read-only declared maximum capacity. |
| `clear()` | `void` | Remove all registrations (publisher authority required). |
| `emit(args...)` | `void` | Synchronously invoke subscribers in registration order (publisher authority required). |

* **Restricted Binding:** The argument to `add`, `remove`, `removeAll`, and `contains` MUST directly designate an eligible non-failable `void`-returning static method or instance/virtual/interface method on a resolved non-voidable receiver (ignoring redundant parentheses; stored/computed callable values are ineligible). Parameter count, order, types, qualifications, and voidability MUST match the signal exactly (no variance).
* **Identity:** Static registrations match by method identity. Instance registrations match iff both object identity and concrete method implementation identity agree (independent of base/derived/interface static type). Registration captures receiver identity once without extending lifetime.
* **Direct `defer`:** Signal operations cannot be directly deferred; use an ordinary wrapper method.

#### 12.2.3 Evaluation, Dispatch, Reentrancy and Lifetime

* **Evaluation & Active-Dispatch Panic:** Evaluate signal receiver then operands once in call order. For structural mutations (`add`, `remove`, `removeAll`, `clear`), check active dispatch **after** operand evaluation and **before** capacity/match checks: any structural mutation on an actively dispatching signal MUST **panic** (`SignalMutationDuringDispatch`), even if no change would occur.
* **Delivery:** Evaluate and convert emission arguments once before dispatch (even if empty). Invoke each registration synchronously in registration order in the emitter's context (each receiving a fresh copy of value arguments, shared object references, and live storage bindings; composed aspects execute normally).
* **Reentrant Emission:** Nested `emit` starts immediately at registration 0 with its own arguments; upon normal return, the interrupted subscriber completes before the outer dispatch advances. The dispatch-depth counter representation is IMPLEMENTATION-DEFINED, MUST support a nesting depth of at least 255 (e.g., an 8-bit unsigned counter), and MUST NOT wrap; if the next dispatch depth cannot be represented, **panic** (`SignalDepthOverflow`) before entering.
* **Lifetime & Concurrency (UB):** Ending a publisher's lifetime during active dispatch, invoking or searching (`contains`/`remove`/`removeAll`) a list containing an expired instance receiver, or unsynchronised conflicting concurrent access to signal state is UB. (`count`, `capacity`, `add`, `clear`, and list expiry do not evaluate existing receiver identities.) For conflict analysis, treat occupancy, registrations, and activity as distinct logical storage (empty `emit` does not write activity).

---

## 13. Compile-Time Evaluation and Static Assertions

### 13.1 Eligibility and Classification

* **Expression-Only Model:** V1 evaluates language-defined constant expressions structurally without executing user-defined methods, getters, setters, constructors, loops, or statements. Program validity and required results MUST be independent of optimisation.
* **Result Classification:**
  * **Fully evaluable:** Complete value established during compilation.
  * **Relocatable:** Retains permitted symbolic information (static-duration symbols and external linker address constants (§14.8) with constant byte displacements, `address`/`usize` round trips, static callable references, native executable addresses, or aggregates containing them).
* **Required Contexts:** `const` initialisers, field defaults, static initial states, array extents, string capacities, `padding`, `alignment`, `section` literals, `enum` values, `error` codes, `switch` cases, `signal` capacities, aspect configuration arguments, and `assert[static]`. Immediate numerical contexts MUST reject unresolved relocatable results.
* **Runtime Storage:** Reads of runtime storage are always ineligible (even for `readonly` locals or static fields). Native atomic operations and fences are structurally ineligible in constant expressions and static assertions, including unselected operands. Explicit atomic order arguments themselves MUST be immediately compile-time evaluable (§14.3.2).

### 13.2 Permitted Operations

* **Operators:** All eligible arithmetic (wrapping integers, target-precision IEEE floats), bitwise/shift, comparison, logical, `as`, `truncate`, `reinterpret`, `canCast`, and `f32.fma`/`f64.fma`.
* **Short-Circuit & Conditionals:** In a required constant expression, **both** arms of `? :` and **both** operands of `&&`/`||` MUST be structurally eligible constant operations (including under the relocation model) and validated for mandatory diagnostics and dependencies, while only the selected arm/operand is evaluated.
* **Data & Queries:** Composite literals/field reads, fixed arrays, `String[N]` (`.equals()`, indexing, properties), enums, error construction/field reads, and fixed representation queries (`SIZE`, `ALIGNMENT`, `OBJECT_SIZE`, `OBJECT_ALIGNMENT`, `offsetOf`, fixed `LENGTH`/`CAPACITY` without runtime receiver evaluation).
* **Symbolic Placement Independence:** For two addresses based on the same symbol, `==`, `!=`, and `-` MUST resolve when placement-independent (comparing displacements at platform width with wrapping `isize` difference); `<=`/`>=` resolve `true` and `<`/`>` resolve `false` when displacements are equal. Ordering of unequal displacements or operations on unrelated symbols remain unresolved.

### 13.3 Target Consistency and Dependencies

* **Target Model:** Evaluate using the target profile's widths, endianness, alignments, and floating-point policy (§14.6), independent of the host. For arithmetic-generated NaNs in required evaluation, each target/configuration MUST document one deterministic bit pattern independent of host or optimisation (while preserving exact bits for `reinterpret`). Compiler representation arithmetic MUST NOT wrap.
* **Declaration Order & Cycles:** Value dependencies of constant initialisers, static initialisers, enum member values, and error identifier values retain declaration-before-use within a module; imported constants count as declared at their import. Reject all cyclic evaluation or representation dependencies (including through skipped arms or `offsetOf` back to an incomplete layout) across all reached modules.
* **Symbolic Address Dependencies:** Permitted relocations designating eligible static-duration storage (including `addr`, static storage bindings and slice bases) depend on symbol identity and completed representation, not on the stored initialiser value. Where the target declaration is visible under ordinary access and scope rules, such address-only dependencies MAY reference static class fields declared later and MAY form relocation cycles, provided no cyclic value evaluation or representation dependency is introduced. This exception does not permit forward references to local declarations or to unevaluated constant values, nor relax any existing relocation, binding, lifetime or access eligibility rule.

### 13.4 Mandatory Static Diagnostics

Mandatory static knowledge comprises language-defined constant evaluation and expressly required static facts (resolved operand widths, fixed array extents, fixed string capacities, and fixed representation properties even on runtime receivers)—without general runtime variable propagation.

Reject the following violations at compile time whenever mandatory static facts suffice, **including in unreachable or statically skipped code**:

* Integer `/` or `%` by zero.
* Negative shift count or count `>=` operand bit width.
* Invalid checked `as` conversion (numeric, `char`, `enum`, `E.ID`).
* Negative index, index `>=` established length/capacity, or index `>= usize.MAX` (and range endpoint `> usize.MAX` even on dynamic-length slices).
* Invalid range endpoints (`start > end`, negative, or exceeding established length/capacity).
* Invalid mapped/derived slice representation (length, start, byte count, alignment, or exclusive end).
* Established string capacity violation (including fixed capacity upper bound).

Where invalidity is only established at runtime, preserve prior side effects and panic on the evaluated path. Separately, incompatible typed mappings follow §7.9: reject statically established violations; otherwise invalid formation is UB, not a panic. No general runtime variable propagation or provenance analysis is required.

### 13.5 Static Assertions (`assert[static]`)

```text
static-assertion ::= "assert" "[" "static" "]" "(" expression ("," diagnostic-text-literal)? ")" ";"
```

* **Condition & Message:** Condition MUST be a fully evaluable `boolean` expression. Optional second argument MUST be one double-quoted diagnostic text literal.
* **Placement:** Permitted in modules (after imports, non-exported), `class`, `allocator`, `type`, `layout` bodies, and ordinary executable blocks (including aspect hook blocks). Prohibited in `interface`, `enum`, `error`, and aspect bodies outside hooks.
* **Validation:** Checked in all reached modules regardless of reachability, instantiation, or optimisation. `false` MUST produce a compilation error identifying the source location and message (if present). True assertions emit no runtime code or data. Within a declaration body, assertions may query the enclosing declaration's completed representation without creating a cycle.

---

## 14. Hardware, Concurrency and Initial Target Profile

### 14.1 Execution Contexts, Conflicts and Data Races

* **Execution Contexts:** Independent flows of execution (tasks, interrupt activations, other processors). Ordinary calls, synchronous signals, and aspect hooks run in their caller's context. External peripherals and DMA engines are external agents (§14.5).
* **Conflicts & Data Races:** Two accesses conflict if their storage extents overlap by at least one byte and at least one writes (beginning or ending lifetime counts as a write). Conflicting accesses from different contexts, at least one non-atomic and neither happening before the other, constitute a **data race (UB)**—including on a single CPU and through `volatile` paths, except for device accesses expressly permitted by the platform contract below. Ordinary accesses do not become atomic merely because of their width or alignment. The compiler MUST NOT introduce races into valid executions (e.g., by widening field writes into adjacent fields).
* **Device Access Exception (MMIO):** Individual eligible volatile scalar accesses to device registers in platform-defined device storage MAY conflict across software execution contexts without happens-before only when the documented platform/hardware contract permits those particular accesses without additional synchronisation. Such accesses are not language data races; their device effects and returned values follow that contract, while evaluation, width, alignment, volatility and lifetime rules remain applicable (§14.2). The programmer MUST respect the applicable register access protocol, including aliases of hardware registers, side effects, ordering and any required synchronisation. A volatile declaration, an explicit address mapping, or an aligned address alone does not qualify storage for this exception. Ordinary RAM (including DMA buffers and volatile RAM) retains the ordinary data-race rules. The exception does not make a sequence of accesses, including a read-modify-write, atomic, does not introduce happens-before for ordinary memory, and does not relax external-agent handoff (§14.5).
* **Ordering:** Within a context, evaluation/control-flow establishes *sequenced before*. A documented platform protocol or native atomic synchronisation relation (§14.3.2) establishes *synchronises with* between the specified participants and events. *Happens before* is their acyclic transitive closure. A protocol MUST order or exclude all conflicting pairs requiring happens-before and supply the necessary compiler and processor visibility in both directions. Compatible atomic accesses may conflict without happens-before under §14.3; unordered incompatible or partially overlapping atomic conflicts are UB. A context switch, scheduling decision, priority, or elapsed time alone supplies no synchronisation. Non-atomic reads of ordinary memory observe the preceding visible write to each byte, with no intervening ordered write, subject to valid initialisation, lifetime, representation and race freedom.

### 14.2 Volatile Access and Mapped Storage

* **Observable Operations:** Each evaluated `volatile` scalar read/write MUST emit exactly one observable access of its declared width, preserving order relative to other volatile and assembly effects. Do not speculate, eliminate (even if discarded), merge, split, narrow, or widen volatile accesses. Simple assignment performs no implicit destination read; self-assignment retains both read and write.
* **Width & Alignment Enforcement:** Check every evaluated volatile operation (including in unreachable/skipped code and fresh aggregate initialisation) against the target's supported volatile widths (§14.9). Lower each permitted volatile scalar access with the target-required alignment of that operation width, even when its enclosing layout has natural alignment 1. The actual address MUST meet this alignment in a defined execution; use that guarantee when lowering, without imposing stronger alignment or mandatory dynamic checks. The compiler MUST NOT lower an eligible access as a sequence of narrower accesses.
	- **Direct Volatile Accesses:** Reject any volatile access whose effective address is **statically proven misaligned** for its operation width (for example, a fixed field offset within a `layout` not divisible by the required volatile alignment when the base alignment is at least that width, or an explicit `at` mapping with a constant address not satisfying the required alignment). When the base address alignment is not statically known to be misaligned (such as a `layout` with 1-byte default alignment mapped via `at` to a runtime address, or placed with sufficient `[alignment: N]`), the access is permitted and dynamic misalignment is UB.
	- **Compiler-Placed Storage & Volatile Bindings:** Reject declaring or accessing a volatile field in compiler-placed storage (locals, static fields, or ordinary `type`/class fields) whose declared placement alignment and fixed offset cannot guarantee the required volatile alignment (for example, a local `var r: GpioRegs;` without `[alignment: 4]` when `GpioRegs` contains a `volatile u32` field). Reject forming or rebinding volatile scalar, array, or nonempty slice bindings on directly identified compiler-placed storage whose declared placement and fixed offset do not establish required alignment (after applying §5.3 layout member exclusions). Dynamic misaligned volatile accesses are UB.

### 14.3 Native Atomic Operations, Memory Ordering and Compiler Visibility

#### 14.3.1 Atomic Operations, Storage Eligibility and Results

V1 provides the native atomic operations and fences defined below; there is no dedicated atomic storage type, general user-defined intrinsic declaration, or implicit atomicity on ordinary accesses. Platform-defined synchronisation remains available under §14.1–14.2 and §14.4–14.5. Multicore target implementation remains outside the initial profile.

`Atomic<T>` is a compiler-recognised operation qualifier, not a class, allocator, storable type, generic declaration or specialisation. It cannot be constructed, extended, overloaded or used in a type position. `T` is one eligible scalar type. Use the following forms; no type argument is permitted on the fence form.

```typescript
Atomic<u32>.add(count, 1);
var now = Atomic<u32>.load(count);
Atomic<f32>.add(gain, 0.5);
Atomic.fence();
```

Atomicity belongs to the evaluated operation, not to the declaration, storage representation, access binding or value. No extra storage, metadata, lifetime or ownership mechanism is introduced. The first argument of a typed atomic operation designates storage directly (not a by-value argument or an implicit source-level access binding). No explicit `view` or `writable` creation is required.

The first operand MUST designate an existing eligible scalar location: permitted local/static variable, stored field of a class or ordinary type, array/slice element, or location reached through an existing eligible storage-access binding. The location's resolved type MUST exactly match T. Other value operands follow existing type compatibility and contextual literal rules. An observational or readonly location permits load only; modifying operations require mutable storage and write permission. A compile-time constant, computed expression, ordinary method result, getter/setter property, volatile-qualified storage/path or direct layout-member-derived location is not eligible. Existing access, visibility, bounds, lifetime and permission rules remain in force. Explicit address remapping does not repair an invalid storage contract and must satisfy §7, §14.2 and the atomic memory-region requirements.

Capture the designated location exactly once without a preliminary ordinary read. Evaluate remaining operands once in textual order, then perform the operation; an internal retry MUST NOT reevaluate operands, receiver, indexes or checks. Lifetime and validity must hold throughout, including after evaluation of the other operands. Permissions are not weakened by atomic access. Ordinary reads and writes remain ordinary; mixing them with atomic operations is governed by §14.1 and §14.3.2.

No implicit locks, allocation, scheduler dependency, cache maintenance, lifetime extension or fallback to ordinary access. Whole composites, arrays, slices, strings, layouts, class/interface/allocator references, callable references and storage-access descriptors are not atomic operands; eligible contained scalar elements remain available. Store may initialise valid mutable uninitialised storage without reading it; every other typed operation requires valid initialised contents. Atomic operations and fences are native runtime operations, not ordinary methods, and cannot themselves be captured as callable references, directly deferred, annotated with aspects or used in constant evaluation/static assertions. An ordinary eligible wrapper method remains available. Results participate in ordinary runtime expression/discard rules.

Target support applies in addition to eligibility (§14.6). Future profiles may add supported widths of the defined integer and floating categories. No additional operation or type is implied.

| Operation | Value operands after location | Result | Integer | Float | boolean | address |
|---|---|---|---|---|---|---|
| load | none | T, observed value | yes | yes | yes | yes |
| store | value | void | yes | yes | yes | yes |
| exchange | value | T, previous value | yes | yes | yes | yes |
| compareExchange | expected, desired | boolean | yes | yes | yes | yes |
| add, sub | value | void | yes | yes | no | no |
| fetchAdd, fetchSub | value | T, previous value | yes | yes | no | no |
| and, or, xor | value | void | yes | no | no | no |
| fetchAnd, fetchOr, fetchXor | value | T, previous value | yes | no | no | no |

All value operands have type T. The fetch forms have identical modification semantics to their non-fetch counterparts, retaining the pre-modification value. Exchange stores its operand and returns the value it replaced. An unused value result requires explicit `discard` (§8.5); do not discard void. No multiply/divide/shift/min/max operation is supplied.

**Computation.** CompareExchange observes the previous value, stores desired and returns true if it matches expected, otherwise performs no modification and returns false. This is strong comparison: a failed exclusive-store attempt alone cannot report false. Float comparison uses the exact stored bit representations (signed zero differs; identical NaN representations match), not numeric equality. Floating loads/stores/exchange/comparison preserve their representation subject to existing valid-value rules. Arithmetic follows Chapter 4 at the declared width: integer addition/subtraction wraps, bitwise operations preserve the width, floating addition/subtraction follows the existing target floating rules without implicit widening or relaxed reassociation. A retry uses the newly observed value and the previously evaluated operand. Every successful read-modify-write is one indivisible abstract modification; failed attempts do not add source-level modifications.

#### 14.3.2 Atomic Ordering, Coherence and Fences

**Ordering.** `MemoryOrder` is a compiler-provided nominal enum, available without import. It has underlying type `u8` with explicit values `relaxed = 0`, `acquire = 1`, `release = 2`, `acqRel = 3`, `seqCst = 4` (no correspondence to hardware or LLVM ordering codes is required). As an ordinary enum it follows §5.6, including checked conversions and representation queries; its `SIZE` and `ALIGNMENT` are both 1 on Teensy 4.1. It is not an eligible atomic operand. An optional final argument of type MemoryOrder is required to be immediately compile-time evaluable if present; omission selects seqCst. This is a fixed native grammar, not general default arguments or overloading. A runtime value or wrong type/order combination is rejected.

**Wrapper methods.** An ordinary method parameter cannot be forwarded directly as an atomic ordering argument, even if every caller supplies a constant or the method is inlined. A wrapper may fix the ordering internally, provide separately named methods, or explicitly dispatch at runtime between operations whose individual order arguments are immediately compile-time evaluable. No automatic runtime ordering dispatch is generated.

| Order | load | store | read-modify-write (including compareExchange) | fence |
|---|---|---|---|---|
| relaxed | yes | yes | yes | no |
| acquire | yes | no | yes | yes |
| release | no | yes | yes | yes |
| acqRel | no | no | yes | yes |
| seqCst | yes | yes | yes | yes |

Relaxed operations preserve atomicity and coherence without independently establishing acquire/release synchronisation. An acquire read can synchronise with publication; a release write can publish prior effects; acqRel combines both. SeqCst supplies the applicable acquire/release semantics as well as the constraints of §14.3.2. A compareExchange takes one optional order; on success it uses that order and on failure it uses the derived read order:

| Requested | Failure |
|---|---|
| relaxed | relaxed |
| acquire | acquire |
| release | relaxed |
| acqRel | acquire |
| seqCst | seqCst |

No separate failure-order argument or weak compareExchange is supported. `Atomic.fence([order])` denotes a void-returning fence with zero or one order argument (square brackets here denote optional grammar, not source syntax). A fence designates no particular storage; acquire, release, acqRel and seqCst supply the corresponding fence effects. Relaxed fence is rejected.

The following rules apply to supported software contexts (§14.1), including tasks, interrupt activations (including nesting) and any future supported processor cores, independently of an OS. Peripheral and DMA agents have separate platform contracts. For a compatible atomic location, identity is the actual live scalar extent and exact type, not its designation. Aliases of that location participate in the same order. Conflicting unordered atomic accesses using incompatible types or partially overlapping extents are UB. The ordinary race/lifetime rules in §14.1 also apply: conflicting ordinary and atomic accesses require happens-before; ordinary concurrent reads alone do not conflict. No race detection is required.

The modifications of an eligible location have a single per-location total modification order. Ordinary initialisation and ordinary writes to that location ordered by happens-before against conflicting accesses are included as value sources (including a valid whole-value replacement of a containing aggregate); they are not atomic synchronisation operations and break a release sequence. Lifetime end terminates the location's order. A read takes its value from a valid modification, not from an invented value or an uninitialised representation. A successful read-modify-write reads the modification directly before its own modification; a failed compareExchange is a read only. A modification counts even if it writes the same bits. For one location, preserve write/write happens-before in modification order; a read happening after a write cannot observe an earlier modification; happens-before between reads cannot move their observed modifications backwards; a read happening before a write must observe a modification earlier than that write. A read cannot observe a write that it happens before. These coherence requirements apply with the existing ordinary storage visibility rules and do not impose a single order across different locations for relaxed accesses. Do not justify values solely by circular speculative data dependencies.

**Synchronisation and release sequences.** A release modification and consecutive atomic read-modify-write modifications following it in the location's modification order form a release sequence, ending before the first intervening non-RMW modification. A failed compareExchange does not modify and cannot terminate or extend that sequence. An acquire read observing a modification in the sequence synchronises with its release head, even when the observed RMW itself was relaxed. An acquire read observing the release directly is the single-element case. Equal values alone do not determine which modification was observed. Apply §14.1's transitive happens-before relation to this synchronisation, including ordinary preceding/following accesses.

Example (one-time publication with no unsynchronised reuse):

```typescript
// Producer: data and ready already established in shared storage.
data = 42;
Atomic<boolean>.store(ready, true, MemoryOrder.release);

// Consumer:
if (Atomic<boolean>.load(ready, MemoryOrder.acquire)) {
    var result = data;
}
```

**Sequential consistency.** The following coherence and sequential consistency model does not require a single interleaving of all weaker operations. Define strongly-happens-before as the transitive closure of sequenced-before, synchronises-with edges whose endpoints are both seqCst operations, and edges A to D for which A is sequenced before B, B happens before C, and C is sequenced before D. For atomic operations on one location, define coherence precedence by the following edges and their transitive consequences through modifications: a modification precedes a read observing it; earlier modifications precede later ones; a read precedes a modification later than the one observed, excluding an edge from a RMW to itself. There MUST exist one total order S of all seqCst operations and fences. Strongly-happens-before between such operations is respected by S. For coherence-preceding atomic operations A,B on one location: if both are seqCst, S orders A before B; if A is seqCst and B happens before a seqCst fence Y, S orders A before Y; if a seqCst fence X happens before A and B is seqCst, S orders X before B; if X happens before A and B happens before Y, S orders X before Y. This constrains seqCst observations, including fences, without promoting weaker operations to seqCst or requiring S to order all ordinary happens-before edges. A failed compareExchange participates using its failure ordering. These rules supply only the atomic ordering relation.

**Fence synchronisation.** Use atomic communication on the same location to connect fences: a release fence sequenced before an atomic modification X synchronises with an acquire operation reading X or a following contiguous RMW in X's hypothetical release sequence; a release operation synchronises with an acquire fence sequenced after an atomic read observing its release sequence; a release fence sequenced before X synchronises with an acquire fence sequenced after an atomic operation Y whose read observes the modification X or a modification in X’s hypothetical release sequence. Y may be a load, successful or failed compareExchange, or any other supported atomic read-modify-write operation, including the void-returning arithmetic and bitwise forms; returning the previous value is not a prerequisite for synchronisation. The hypothetical sequence is defined like an ordinary release sequence with X as its head regardless of X's ordering. Both fences may be acqRel/seqCst as appropriate. Fences without the necessary communication do not establish a synchronises-with edge. Apply these rules in addition to the global seqCst constraints.

Example (one-time flag handoff using a read-modify-write between fences):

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

The release fence synchronises with the acquire fence if the exchange observes the producer's modification; the example assumes valid initial shared storage and no unsynchronised reuse (§14.1).

Preserve all atomic and fence semantics through compiler optimisation, inlining, LTO, code generation and processor execution. Optimisation MAY remove proven unnecessary operations/barriers only where all required observations, coherence and synchronisation are preserved. In particular do not cache a shared polling load as an invariant ordinary value. Atomic operations are not implicitly volatile, and an unused result is not permission to eliminate a required effect. No fairness, bounded retry/latency, guaranteed progress, automatic yielding or deadlock prevention is promised. A fence is not cache maintenance, DMA completion, instruction synchronisation, peripheral completion or interrupt masking. Existing hardware mechanisms and their compiler-visible effects remain separate.

#### 14.3.3 Compiler Visibility and Ordering

In inline assembly, `clobber("memory")` establishes a compiler memory barrier (preserving prior visible writes and reloading subsequent reads across optimisation and LTO; empty `asm clobber("memory") {}` is valid). Processor ordering, completion, instruction synchronisation and cache maintenance outside the native atomic guarantees require the applicable explicit platform operations (`DMB`/`DSB`/`ISB` where appropriate). A memory clobber is a compiler barrier, not a native atomic fence. The compiler MUST preserve intentional nontermination (e.g., idle/polling loops).

### 14.4 Interrupts, Exclusion and Preemption

When platform exclusion is used to satisfy a synchronisation contract, it (e.g., `PRIMASK`/`BASEPRI` on Cortex-M7) MUST cover all conflicting participants requiring exclusion, save/restore prior state on nested use, and communicate memory effects at both boundaries. Interrupt handlers use eligible `native` static methods or standalone `asm` methods; V1 provides no special interrupt syntax or synthesised prologue/epilogue. Recoverable failure MUST NOT escape an interrupt boundary. Task suspension preserves live stacks and objects without running lexical cleanup.

**Note (Informative):** Publishing ordinary memory state before enabling an interrupt or starting a peripheral may require a compiler memory barrier (§14.3.3) and the applicable platform processor ordering/completion operations. Volatile access to an enable register alone does not supply these guarantees. A device register with documented independent write-one-to-set operations can permit accesses from both a task and an interrupt without additional exclusion; this does not imply that a read-modify-write of another register is indivisible.

### 14.5 External Agents and DMA Buffer Handoff

External agents (DMA/peripherals) require valid, accessible, suitably aligned storage with tracked ownership and cache-line isolation:

1. **Publication:** Finish CPU writes, expose buffer address and memory effects to the compiler (e.g., `asm input(location = addr buf) clobber("memory") {}`), and perform required platform ordering/cache clean before starting transfer.
2. **Ownership:** Preserve lifetime and exclude conflicting CPU access until confirmed completion or quiescence (cancellation request alone is insufficient).
3. **Consumption:** After confirmed completion, perform platform ordering/cache invalidation and communicate compiler memory effects before CPU reads or reuse. External writes establish only the contents actually written.

### 14.6 Initial Target Profile — Teensy 4.1 (Cortex-M7)

* **Architecture:** NXP i.MX RT1062, Cortex-M7, Armv7E-M Thumb, freestanding, little-endian, 8-bit bytes, two's complement signed integers.

| Type / Representation                                    |       Size |  Alignment | Stored Form                                                                                                           |
| -------------------------------------------------------- | ---------: | ---------: | --------------------------------------------------------------------------------------------------------------------- |
| `boolean`, `i8`, `u8`                                    |          1 |          1 | `boolean`: `0x00` / `0x01`                                                                                            |
| `i16`, `u16`                                             |          2 |          2 | 16-bit integer                                                                                                        |
| `i32`, `u32`, `char`, `f32`, `address`, `usize`, `isize` |          4 |          4 | 32-bit scalar / address                                                                                               |
| `i64`, `u64`, `f64`                                      |          8 |          8 | 64-bit scalar                                                                                                         |
| `enum`                                                   | Underlying | Underlying | Discriminant                                                                                                          |
| Object / static method reference / binding               |          4 |          4 | Thin address (Thumb bit 0 set for native callable addresses)                                                          |
| `Slice<T>`                                               |          8 |          4 | Data `address` at 0, `usize` count at 4                                                                               |
| `PanicInfo`                                              |         16 |          4 | `PanicReason` (`u32`) at 0, `location` (`address`) at 4, `message` (`address`) at 8, `messageLength` (`usize`) at 12. |

* **Native Calling Convention:** AAPCS32 with VFP hard-float (`FPv5-D16`): core args in `r0`–`r3` + stack (sign/zero-extended, doublewords aligned to even register pairs/8-byte stack); float args in `s0`–`s15` / `d0`–`d7`; results in `r0`/`r0`–`r1`/`s0`/`d0`; callee-saved `r4`–`r11` (including `r9`) and `d8`–`d15`; full descending stack aligned to 4 bytes always and 8 bytes at public interfaces.
* **Floating-Point Opt-Ins:** Strict IEEE defaults; three independent opt-ins for flush-to-zero (must document exact flushing policy; pure moves/reinterprets never flush), automatic contraction, and reassociation.
* **Freestanding Helpers:** The compiler/toolchain MUST supply required freestanding helpers (e.g., `compiler-rt` builtins, overlap-safe memory routines) with no hidden heap, OS, or hosted dependencies.

#### 14.6.1 Native Atomic Capabilities and Lowering

**Target capabilities.** A target profile defines supported operation/type combinations, required alignment and eligible memory regions. For Teensy V1, integers are `u8`, `u16`, `u32`, `i8`, `i16`, `i32`, `usize` and `isize`; the floating type is `f32`. Boolean and address are also supported. Reject `u64`, `i64`, `f64`, `char` and enum atomic operands on this profile. Teensy V1 requires natural width alignment: one byte for 8-bit, two bytes for 16-bit, four bytes for 32-bit (including the 32-bit address, usize/isize and f32; boolean is a byte). Reject unsupported operations or statically known invalid alignment/region; otherwise ensure actual valid alignment and region by the existing programmer storage contract, including mapping validity; violations are UB, with no new mandatory dynamic alignment checks. The platform profile must qualify ordinary CPU-accessible RAM for required atomic/exclusive guarantees, including verification of DTCM and OCRAM before claiming their support. A merely aligned address is insufficient; hardware registers, volatile paths and DMA participation have no implicit support. Future target capability extensions do not change the source form.

**Lowering.** Use LLVM atomic loads/stores, atomicrmw, cmpxchg and fence or semantically equivalent lowering. Map relaxed to LLVM monotonic and use applicable acquire/release/acq_rel/seq_cst; use full supported software synchronisation scope, no user scope argument. Match actual storage widths, including canonical one-byte boolean values, and do not widen a modification into unrelated storage. For integer RMWs the native Cortex-M7 paired byte/halfword/word exclusive accesses are suitable. Use matching address and width, handle failed attempts/abandoned reservations and barriers as required. Float load/store/exchange/compareExchange may operate on the integer bit representation; float RMW arithmetic may lower to atomicrmw fadd/fsub or a correct bitwise compare-exchange retry sequence preserving §4.7 semantics. No silent lock, interrupt mask, preemption suspension, scheduling, dynamic allocation, external atomic-runtime library or non-atomic fallback; compiler-generated hardware retry sequences are permitted. The general freestanding helper rules of §14.6 do not authorise those atomic fallbacks. Diagnose inability to lower a required atomic operation rather than emit weakened semantics. Platform/OS preserves the applicable execution and FPU context, including exclusive-monitor requirements; exceptions may invalidate reservations and retry must tolerate this. No language-supplied context switch hook.

Atomic operations do not change ordinary storage representation or the ABI (§14.3).

* **Verification:** Before claiming target conformance, verify accepted and rejected atomic forms, machine widths, alignment and barriers, absence of forbidden locks or helpers, interrupt preemption and supported RAM regions on the physical board, at multiple optimisation levels and with LTO where available. Review latency and performance against comparable Clang code; exact instruction counts are not normative. The existing AT conformance vectors in `CONFORMANCE.md` provide derivative test cases for these requirements (original atomic sections §14.3, §14.4 and §14.8 correspond to §14.3.1, §14.3.2 and §14.6.1 here; the original floating-point §4.5 corresponds to §4.7).

### 14.7 Assembly Integration

* **Observable Execution:** All executed inline assembly blocks and standalone assembly method calls are inherently volatile. They MUST NOT be eliminated because outputs are absent or unused, nor merged or reordered merely because effects are unknown. Preserve required execution count and sequencing relative to other observable assembly and volatile accesses; unreachable code may be eliminated. Unused inputs retain their evaluation and communication effects. Assembly volatility alone does not establish a compiler memory barrier, processor barrier or atomicity (§14.3.3).

* **Scanning & Substitution:** In both inline and standalone assembly, scan raw target text respecting target comments, quoted literals, and escapes, balancing raw braces (including register lists) outside those regions. Recognise `${name}` register substitution only in inline assembly outside comments/literals. Reject malformed/unknown substitutions, duplicate operand names, and reserved keywords as operand names.
* **Inline Assembly Grammar:**

  ```text
  inline-asm   ::= "asm" clause* raw-block
  clause       ::= ("input" | "output" | "inout") "(" binding ("," binding)* ")"
                 | "clobber" "(" quoted-name ("," quoted-name)* ")"
  binding      ::= identifier "=" expression
  ```
* **Initial Register Contract (Cortex-M7):**
  * Eligible inline operands: signed/unsigned integers up to 32 bits, `isize`, `usize`, `address` (core registers; sign/zero-extended on input, low bits on output), `f32` (`s` register), `f64` (`d` register). Reject direct `i64`/`u64` inline operands.
  * Distinct named operands MUST NOT overlap physical registers or aliases (`d` overlaps its two `s` registers) or declared clobbers. Recognised clobbers: `r0`–`r12`, `lr`, `s0`–`s31`, `d0`–`d15`, `flags`, `memory` (reject `sp`/`pc`).
  * The compiler MUST enforce the non-overlap contract during register allocation, including between input and output operands (e.g., LLVM earlyclobber constraints or equivalent lowering, with distinct register aliases respected). No source-level earlyclobber modifier is required. Volatile operand preparation and writeback follow §8.10.
  * Programmers MUST ensure inline assembly remains valid under duplication (e.g., use assembler-local numeric labels) and preserves ABI/clobbers/veneers for any calls inside the template.

### 14.8 Linking, Symbols and Startup

* **Linker Address Constants:** `const[extern: "symbol"] NAME: address;` (module scope or ordinary/static class; no initialiser) yields the symbol's resolved address without a load or storage reservation. Such a constant is a permitted relocatable address in static initialisers and other eligible relocation contexts (§7.3, §13.1), including vector-table data; immediately evaluable numerical contexts retain their existing restrictions.
* **Symbol Identity & Conflicts:** Native symbols are exact, case-sensitive, nonempty printable ASCII without whitespace or NUL. Reject detectable conflicts between callable declarations/definitions and native data definitions naming the same exact symbol across participating modules (even if unused).
* **Emission & Retention:** Emit required native definitions and explicitly placed items even without source references. For a final executable, every external dependency needed by a retained definition, relocation, or platform root MUST resolve.
* **Startup Contract:** Platform startup owns reset, boot records, memory setup, stacks, initial image copies/zeroing, and transfer to `__vyr_entry(): i32`. Explicitly `uninitialized` storage MUST NOT be implicitly cleared or initialised by startup. The compiler MUST place explicitly `uninitialized` static storage without an explicit section into a documented IMPLEMENTATION-DEFINED section or sections excluded from startup initialisation (e.g., `.vyr.noinit`). With an explicit section, the platform linker and startup configuration MUST preserve the same no-initialisation guarantee; a conflicting placement is not a conforming configuration (§10.4). Ordinary Vyr may run during early boot once all prerequisites of the executed path (stack, ABI, metadata, panic path, and any required floating-point environment) are established. Platform startup and the execution environment are responsible for establishing and preserving the selected floating-point conditions (§4.7); hardware control-register configuration and context preservation, where required, are platform/OS responsibilities.

### 14.9 Panic ABI, Text Boundaries and Volatile Widths

* **`PanicReason` (`enum : u32`) Stable Codes:** `0 = Unknown` (unrecognised native codes MUST translate to `Unknown`), `1 = Explicit`, `2 = DivisionByZero`, `3 = InvalidShift`, `4 = InvalidConversion`, `5 = IndexOutOfBounds`, `6 = InvalidRange`, `7 = InvalidSliceMapping`, `8 = StringCapacityExceeded`, `9 = SignalMutationDuringDispatch`, `10 = SignalDepthOverflow`.
* **Text at Compiler Boundaries:** Decode §6.2.2 escapes first; symbols and section names use printable ASCII without whitespace; retained diagnostic messages (including `Panic.raise`) encode as UTF-8 (preserving embedded `U+0000` with explicit lengths).
* **Initial Volatile Operation Widths (Teensy 4.1):** 8-bit (align 1), 16-bit (align 2), and 32-bit (align 4) are supported. **64-bit volatile reads and writes MUST be rejected at compile time** (declaring uninitialised `volatile u64` storage without accessing it remains valid; never split into two 32-bit accesses).
* **Panic Diagnostic Storage:** `Panic.raise` UTF-8 bytes MUST be emitted in static read-only storage with at least 1-byte alignment and are not NUL-terminated by contract (consumers MUST use `messageLength`).

### 14.10 Target Verification and Conformance

* **Verification Obligations:** Derive positive and negative compiler tests, runtime tests, native ABI and linker tests, and physical target tests from the normative requirements. Test required semantics and diagnostics across optimisation levels and LTO where supported; inspect the final linked image for incorrect representations, unexpected helpers, section/retention defects and prohibited dependencies. Verify hardware-specific guarantees on the physical target before claiming target conformance; the native atomic verification requirements of §14.6.1 apply independently.
* **Engineering Review:** Assess representative latency, code size and performance against comparable Clang/LLVM code where useful. Benchmark results, exact instruction counts and a particular optimisation strategy are not normative conformance thresholds.
* **Companion:** `CONFORMANCE.md` is a separate derivative suite of conformance vectors, not an alternative language contract. Derive or reconcile tests against the current specification if a vector or historical section number differs. A written specification or test vector is not evidence that a compiler or target conforms.

---

## Appendix A — Consolidated Formal Grammar (EBNF)

*Notation:* Quoted terminals are literal source tokens; `?` = optional (0 or 1); `*` = zero or more; `+` = one or more; `|` = alternatives; `(...)` = grouping. A recogniser written `? description ?` is defined by the applicable prose, not a source token. `EOF` denotes end of input. Lexical productions operate on Unicode scalar values after UTF-8 validation; syntactic productions operate on tokens.

Chapters 2–14 govern the contextual and semantic validity of these productions, including name resolution, type and access eligibility, placement, definition parameter compatibility, constant evaluation, mandatory diagnostics and execution semantics. Matching a grammar production is necessary but not sufficient for program validity. The grammar does not mandate a particular parser architecture.

### A.0 Lexical Structure

```ebnf
source               ::= bom? module
bom                  ::= ? UTF-8 BOM at byte offset zero ?
EOF                  ::= ? end of input ?
whitespace           ::= " " | HT | CR | LF
HT                   ::= ? U+0009 ?
CR                   ::= ? U+000D ?
LF                   ::= ? U+000A ?
line-comment         ::= "//" (? scalar other than CR or LF ?)*
block-comment        ::= "/*" (block-comment | comment-character)* "*/"
comment-character    ::= ? scalar not beginning an opener or closing delimiter ?
separator            ::= whitespace | line-comment | block-comment

letter               ::= ? ASCII A-Z or a-z ?
digit                ::= ? ASCII 0-9 ?
hex-digit            ::= digit | ? ASCII A-F or a-f ?
octal-digit          ::= ? ASCII 0-7 ?
binary-digit         ::= "0" | "1"
identifier-form      ::= (letter | "_") (letter | digit | "_")*
identifier           ::= ? longest identifier-form excluding reserved keywords (§2.4) ?
decimal-run          ::= digit ("_"? digit)*
hex-run              ::= hex-digit ("_"? hex-digit)*
octal-run            ::= octal-digit ("_"? octal-digit)*
binary-run           ::= binary-digit ("_"? binary-digit)*
integer-literal      ::= decimal-run | "0x" hex-run | "0o" octal-run | "0b" binary-run
exponent             ::= ("e" | "E") ("+" | "-")? decimal-run
float-literal        ::= decimal-run "." decimal-run exponent? | decimal-run exponent
number-literal       ::= integer-literal | float-literal
boolean-literal      ::= "true" | "false"
DQUOTE               ::= ? U+0022 double quote ?
BACKSLASH            ::= ? U+005C backslash ?
text-literal         ::= DQUOTE (text-character | escape)* DQUOTE
text-character       ::= ? Unicode scalar other than double quote, backslash, CR or LF, subject to §6.2.2 ?
escape               ::= BACKSLASH ("n" | "r" | "t" | "0" | BACKSLASH | DQUOTE
                         | "u" "{" unicode-digits "}")
unicode-digits       ::= hex-digit hex-digit? hex-digit? hex-digit? hex-digit? hex-digit?
literal              ::= number-literal | boolean-literal | text-literal
module-path          ::= text-literal
symbol-literal       ::= text-literal
section-literal      ::= text-literal
diagnostic-literal   ::= text-literal
clobber-name         ::= text-literal
```

Separators are discarded by tokenisation; comments nest, and documentation comments are block comments beginning with `/**`. Apply longest-token recognition, number-boundary checks and range/type-angle exceptions (§2.1–2.2). Forbidden compound assignments and increment/decrement are recognised for rejection, not accepted as expression/statement forms. Text aliases designate the same lexical form with distinct contextual checks, not additional runtime types. Unicode escapes must decode to valid scalars; signs remain separate tokens, and literals acquire types only from context. Raw assembly is scanned separately (§14.7, A.5).

### A.1 Modules and Top-Level Items

```ebnf
module               ::= import-decl* module-item* EOF
import-decl          ::= "import" "{" import-item ("," import-item)* ","? "}" "from" module-path ";"
import-item          ::= identifier ("as" identifier)?

module-item          ::= module-decl | static-assert
module-decl          ::= "export"? (class-decl | interface-decl | allocator-decl | aspect-decl
                                   | type-decl | layout-decl | enum-decl | error-decl
                                   | const-decl | external-const)
```

### A.2 Definition Parameters and Qualifiers

```ebnf
class-params         ::= "[" (class-flag ("," class-flag)*)? "]"
class-flag           ::= "static" | "abstract" | "final"
allocator-params     ::= "[" ("static" ("," "static")*)? "]"
var-params           ::= "[" (var-param ("," var-param)*)? "]"
var-param            ::= "static" | "voidable" | "replace" | "embedded"
                       | "alignment" ":" constant-expr
                       | "section" ":" section-literal | "native" ":" symbol-literal
new-params           ::= "[" (new-param ("," new-param)*)? "]"
new-param            ::= "section" ":" section-literal
method-params        ::= "[" (method-param ("," method-param)*)? "]"
method-param         ::= "static" | "inline" | "noinline" | "asm" | "entry" | "panic"
                       | "voidable" | "get" | "set" | "abstract" | "override" | "final"
                       | "native" ":" symbol-literal | "extern" ":" symbol-literal
                       | "section" ":" section-literal | "aspect" ":" aspect-value
                       | failure-param
interface-params     ::= "[" (interface-param ("," interface-param)*)? "]"
interface-param      ::= "get" | "set" | "voidable" | failure-param
callable-params      ::= "[" (callable-param ("," callable-param)*)? "]"
callable-param       ::= "voidable" | failure-param
failure-param        ::= "failable" ":" type-name
signal-params        ::= "[" signal-param ("," signal-param)* "]"
signal-param         ::= "static" | "capacity" ":" constant-expr
external-params      ::= "[" "extern" ":" symbol-literal "]"

accessibility        ::= "public" | "private" | "protected"
storage-qualifiers   ::= "readonly" "volatile"? | "volatile" "readonly"?
access-mode          ::= "view" | "writable"
```

Apply §2.3 and §11.1 for exact category-specific eligibility, duplicates, incompatibilities and required entries. Signal capacity is mandatory even if the token sequence otherwise matches the grammar. Section/native/extern values require their direct literal form. The lists are not generic declarations.

### A.3 Declarations

```ebnf
class-decl           ::= "class" class-params? identifier
                         ("extends" type-name)?
                         ("implements" type-name ("," type-name)*)?
                         "{" class-member* "}"
class-member         ::= static-assert
                       | accessibility (field-decl | const-decl | external-const
                                        | method-decl | constructor-decl | signal-decl)

interface-decl       ::= "interface" identifier "{" interface-member+ "}"
interface-member     ::= "function" interface-params? identifier parameters ":" return-type ";"

allocator-decl       ::= "allocator" allocator-params? identifier "{" allocator-member* "}"
allocator-member     ::= static-assert
                       | accessibility (field-decl | const-decl | method-decl | constructor-decl)

aspect-decl          ::= "aspect" identifier ("(" config-param-list? ")")? "{" aspect-member+ "}"
config-param-list    ::= config-param ("," config-param)*
config-param         ::= identifier ":" value-type
aspect-member        ::= const-decl
                       | "before" "(" ")" ":" ("void" | value-type) block
                       | "after" "(" (identifier ":" value-type)? ")" ":" "void" block
aspect-value         ::= aspect-app | "[" (aspect-app ("," aspect-app)*)? "]"
aspect-app           ::= identifier ("(" (constant-expr ("," constant-expr)*)? ")")?

type-decl            ::= "type" identifier "{" composite-member* "}"
layout-decl          ::= "layout" identifier "{" (composite-member | padding-decl)* "}"
composite-member     ::= static-assert | const-decl | storage-qualifiers? identifier
                         ":" type-expr ("=" expression)? ";"
padding-decl         ::= "padding" constant-expr ";"

enum-decl            ::= "enum" identifier ":" integer-type "{" enum-item ("," enum-item)* "}"
enum-item            ::= identifier "=" constant-expr
error-decl           ::= "error" identifier "{" error-item ("," error-item)* ","? "}"
error-item           ::= identifier ("=" constant-expr)?

var-head             ::= storage-qualifiers? "var" var-params? identifier
field-decl           ::= var-head ":" type-expr "=" init-expr ";"
                       | var-head ":" raw-storage-type ";"
                       | var-head ":" value-type ";"
const-decl           ::= "const" identifier (":" type-expr)? "=" constant-expr ";"
external-const       ::= "const" external-params identifier ":" "address" ";"
method-decl          ::= "function" method-params? identifier parameters ":" return-type
                         (block | raw-asm-block | ";")
constructor-decl     ::= "constructor" parameters block
signal-decl          ::= "signal" signal-params identifier parameters ";"

parameters           ::= "(" param-list? ")"
param-list           ::= param-decl ("," param-decl)*
param-decl           ::= identifier ":" param-contract
param-contract       ::= "voidable"? type-expr

static-assert        ::= "assert" "[" "static" "]" "(" constant-expr ("," diagnostic-literal)? ")" ";"
```

An ordinary class/allocator field requires an explicit initialiser; the no-initialiser typed field form applies only to eligible embedded declarations (§9.5), and raw reservations prohibit initialisers. Ordinary implemented methods use a Vyr block; eligible bodyless declarations use a semicolon; `asm` methods use a raw body. No constructor definition parameters, interface member accessibility modifiers, or allocator linker constants are admitted. Aspect configuration and hook state have the narrower eligibility in §12.1; at least one hook is required. Qualified state types and voidable configuration parameters are not admitted.

### A.4 Types

```ebnf
integer-type         ::= "u8" | "u16" | "u32" | "u64" | "i8" | "i16" | "i32" | "i64"
                       | "usize" | "isize"
floating-type        ::= "f32" | "f64"
primitive-type       ::= integer-type | floating-type | "boolean" | "char" | "address"
type-name            ::= identifier
named-type           ::= type-name ("." "ID")?
return-type          ::= "void" | "never" | type-expr
type-expr            ::= value-type | qualified-type
value-type           ::= primitive-type | named-type | array-type | string-type | callable-type
qualified-type       ::= access-mode "volatile"? (slice-type | value-type)
element-contract     ::= "voidable"? value-type
array-type           ::= "Array" "<" element-contract ">" extent+
extent               ::= "[" constant-expr "]"
slice-type           ::= "Slice" "<" element-contract ">"
string-type          ::= "String" extent
raw-storage-type     ::= "Storage" "[" expression "]"
callable-type        ::= "function" callable-params? "(" (param-contract ("," param-contract)*)? ")" ":" return-type
```

The named-type suffix `.ID` denotes an error identifier type only. A slice descriptor requires explicit access qualification in type positions; `Storage[N]` is a dedicated reservation form, not a value type. Apply §6, §7, §10 and §11 for element, parameter and return eligibility. Voidability qualifies eligible storage, element, parameter and callable contracts, rather than forming a general type. A cast must use an otherwise eligible type.

### A.5 Statements

```ebnf
block                ::= "{" statement* "}"
statement            ::= var-stmt | const-decl | static-assert | block | if-stmt | switch-stmt
                       | while-stmt | for-stmt | break-stmt | continue-stmt | return-stmt
                       | fail-stmt | yield-stmt | discard-stmt | construct-stmt | super-ctor-stmt
                       | release-stmt | defer-stmt | inline-asm-stmt | assign-stmt | expr-stmt
                       | collection-iteration

var-stmt             ::= var-core ";"
var-core             ::= var-head (":" type-expr)? "=" init-expr acquisition-clause?
                       | var-head ":" raw-storage-type acquisition-clause?
init-expr            ::= value-or-absence | "uninitialized"
acquisition-clause   ::= "on" acquisition-provider failed-handler?
acquisition-provider ::= intrinsic-provider | expression
intrinsic-provider   ::= "Memory" "." ("local" | "static")

if-stmt              ::= "if" "(" expression ")" block ("else" "if" "(" expression ")" block)* ("else" block)?
switch-stmt          ::= "switch" "(" expression ")" "{" switch-arm* "}"
switch-arm           ::= "case" constant-expr ("," constant-expr)* ":" block | "default" ":" block
while-stmt           ::= "while" "(" expression ")" block
for-stmt             ::= "for" "(" for-init ";" expression ";" for-update ")" block
for-init             ::= var-core | assign-no-semi
for-update           ::= assign-no-semi | "discard" expression | invocation-expr

break-stmt           ::= "break" ";"
continue-stmt        ::= "continue" ";"
return-stmt          ::= "return" value-or-absence ";"
fail-stmt            ::= "fail" expression ";"
yield-stmt           ::= "yield" expression ";"
discard-stmt         ::= "discard" expression ";"
construct-stmt       ::= "construct" "this" "." identifier arguments ";"
super-ctor-stmt      ::= "super" arguments ";"
release-core         ::= "release" expression "on" expression
release-stmt         ::= release-core ";"
defer-stmt           ::= "defer" (release-core | deferred-invocation) ";"
assign-stmt          ::= assign-no-semi ";"
assign-no-semi       ::= expression "=" value-or-absence
expr-stmt            ::= invocation-expr ";"
invocation-expr      ::= expression
deferred-invocation  ::= expression
collection-iteration ::= expression "." "forEach" "(" iteration-binding block ")" ";"
iteration-binding    ::= "(" (identifier ",")? access-mode? identifier ")"

inline-asm-stmt      ::= "asm" asm-clause* raw-asm-block
asm-clause           ::= ("input" | "output" | "inout") "(" asm-binding ("," asm-binding)* ")"
                       | "clobber" "(" clobber-name ("," clobber-name)* ")"
asm-binding          ::= identifier "=" expression
raw-asm-block        ::= "{" ? raw target assembly body, balanced according to §14.7 ? "}"
```

All three for-header clauses are mandatory. Statement and update aliases `invocation-expr` and `deferred-invocation` admit only their prescribed outer invocation shapes, not arbitrary value expressions; ordinary invocation statements require a void or never result (§8.5), and defer retains its own eligibility and capture rules (§10.7). An assignment is never a value expression. A handler block has no independent terminator. `.forEach` with a restricted iteration binding and block is a statement, not a general postfix expression or first-class callback argument; the receiver ends before its final iteration selector (§6.1.4, §6.2.3, §9.5). Apply constructor-specific eligibility to the construct and super statements. Release operands and providers obey §10.6–10.7, including grouping nested acquisitions; no general `on` operator exists. In `var-core`, an acquisition clause belonging to a `new-expr` is consumed as part of that construction expression, not as the enclosing variable declaration’s acquisition clause. A standalone declaration-level clause is restricted to eligible standalone acquisitions (§10.2); the same acquisition cannot have two provider clauses. Provider handler boundaries follow Appendix A.6.

### A.6 Expressions

```ebnf
expression           ::= conditional-expr
constant-expr        ::= expression
conditional-expr     ::= logical-or-expr ("?" expression ":" conditional-expr)?
logical-or-expr      ::= logical-and-expr ("||" logical-and-expr)*
logical-and-expr     ::= equality-expr ("&&" equality-expr)*
equality-expr        ::= relational-expr (equality-op (relational-expr | "void"))*
                       | "void" equality-op relational-expr (equality-op (relational-expr | "void"))*
equality-op          ::= "==" | "!="
relational-expr      ::= bit-or-expr (("<" | "<=" | ">" | ">=") bit-or-expr)*
bit-or-expr          ::= bit-xor-expr ("|" bit-xor-expr)*
bit-xor-expr         ::= bit-and-expr ("^" bit-and-expr)*
bit-and-expr         ::= shift-expr ("&" shift-expr)*
shift-expr           ::= additive-expr (("<<" | ">>") additive-expr)*
additive-expr        ::= multiplicative-expr (("+" | "-") multiplicative-expr)*
multiplicative-expr  ::= cast-expr (("*" | "/" | "%") cast-expr)*
cast-expr            ::= unary-expr ("as" type-expr)*

new-expr             ::= "new" new-params? type-name arguments acquisition-clause?
postfix-expr         ::= primary-expr postfix-op*
postfix-op           ::= "." identifier | selection | arguments | handler-suffix
selection            ::= "[" (expression | range) "]"
range                ::= expression? ".." expression?
handler-suffix       ::= void-handler failed-handler? | failed-handler
void-handler         ::= "void" block
failed-handler       ::= "failed" ("(" identifier ")")? block

value-or-absence     ::= expression | "void"
composite-literal    ::= "{" (identifier ":" expression ("," identifier ":" expression)*)? "}"
array-literal        ::= "[" (value-or-absence ("," value-or-absence)*)? "]"
arguments            ::= "(" arg-list? ")"
arg-list             ::= value-or-absence ("," value-or-absence)*

unary-expr           ::= ("-" | "+" | "!" | "~" | "addr" | access-mode) unary-expr
                       | mapping-expr | postfix-expr
mapping-expr         ::= access-mode "volatile"? value-type "at" mapping-address
                       | access-mode "volatile"? slice-type "at" mapping-address "length" expression
mapping-address      ::= expression

primary-expr         ::= literal | identifier | "this" | new-expr | composite-literal
                       | array-literal | "(" expression ")" | super-member
                       | type-qualified-expr | atomic-invocation | memory-order-release
                       | panic-invocation
super-member         ::= "super" "." identifier
type-qualified-expr  ::= type-qualifier "." identifier
type-qualifier       ::= primitive-type | named-type | array-type | string-type | "(" type-expr ")"
panic-invocation     ::= "Panic" "." "raise" "(" diagnostic-literal ")"

atomic-invocation    ::= "Atomic" "<" atomic-type ">" "." atomic-operation
                       | "Atomic" "." "fence" "(" constant-expr? ")"
atomic-type          ::= primitive-type
atomic-operation     ::= "load" "(" expression atomic-order? ")"
                       | atomic-one-value "(" expression "," expression atomic-order? ")"
                       | "compareExchange" "(" expression "," expression "," expression atomic-order? ")"
atomic-one-value     ::= "store" | "exchange" | "add" | "sub" | "fetchAdd" | "fetchSub"
                       | "and" | "or" | "xor" | "fetchAnd" | "fetchOr" | "fetchXor"
atomic-order         ::= "," constant-expr
memory-order-release ::= "MemoryOrder" "." "release"
```

* **Precedence & Qualification:** Binary operators, casts and postfix parts associate left; unary prefixes and conditional expressions associate right (§8.2). A type qualifier is not a first-class value; resolve overlapping name/member spellings in context. Parenthesised type qualifiers admit eligible representation queries; a bare `super` is not a value, and `super.member` is restricted to eligible invocation/accessor uses (§9.6–9.7).
* **Operand Boundaries:** A mapped address is a complete expression, not a unary operand. A slice count is a complete expression after contextual `length`. Group a complete mapping where needed to apply subsequent operators to its result. A provider clause belongs to the eligible acquisition; the intrinsic provider consumes precisely `Memory.local` or `Memory.static`. The trailing acquisition `failed` handler belongs to the acquisition, not its provider; group a provider's own handlers. These boundaries are contextual, not a mandate for specific parser backtracking (§7.9, §10.6–10.7).
* **Absence, Ranges & Handlers:** `void` is not a primary expression. Its direct positions are restricted by §2.2 and §11.4, including either operand of an eligible presence test and the eligible absence-aware array element, argument, initialisation, return or assignment contexts; a bare range is not a value. A handler attaches only to its immediately preceding eligible individual source (ignoring redundant grouping), with void before failed where both apply. A sequence of suffixes cannot grant a second handler or handle a compound expression (§11.4–11.5).
* **Intrinsic Forms:** `Panic.raise` requires the single direct diagnostic literal (§11.6). Atomic invocations are special native primary expressions, not generic values or ordinary method calls. The first operand designates a storage location; type, operation and target eligibility follow §14.3.1 and §14.6.1. An explicit order must be an immediately compile-time evaluable `MemoryOrder` value; omission selects `seqCst` (§14.3.2). `MemoryOrder.release` is specifically admitted despite the reserved word `release` (no general keyword-member exception). General name/member/invocation productions do not provide fallback syntax for malformed intrinsic invocations. Ordinary intrinsic member operations retain their category-specific rules.

---

## Appendix B — Language Vocabulary

Chapter 2 is authoritative for reserved vs. contextual classification.

| Category | Names |
| --- | --- |
| **Reserved Keywords** | `addr`, `allocator`, `as`, `asm`, `aspect`, `assert`, `at`, `break`, `case`, `class`, `const`, `construct`, `constructor`, `continue`, `default`, `defer`, `discard`, `else`, `enum`, `export`, `extends`, `fail`, `failed`, `false`, `for`, `function`, `if`, `implements`, `import`, `interface`, `layout`, `never`, `new`, `on`, `padding`, `private`, `protected`, `public`, `readonly`, `release`, `return`, `signal`, `super`, `switch`, `this`, `true`, `type`, `uninitialized`, `var`, `view`, `void`, `volatile`, `while`, `writable`, `yield` |
| **Contextual Keywords** | `abstract`, `after`, `alignment`, `before`, `capacity`, `clobber`, `embedded`, `entry`, `error`, `extern`, `failable`, `final`, `from`, `get`, `inline`, `inout`, `input`, `length`, `native`, `noinline`, `output`, `override`, `panic`, `replace`, `section`, `set`, `static`, `voidable` |
| **Protected Built-In Types & Namespaces** | `u8`, `u16`, `u32`, `u64`, `i8`, `i16`, `i32`, `i64`, `f32`, `f64`, `boolean`, `char`, `address`, `usize`, `isize`, `Array`, `Slice`, `String`, `Storage`, `Memory`, `Panic`, `PanicInfo`, `PanicReason`, `AllocationError`, `SignalError`, `Atomic`, `MemoryOrder` |
| **Intrinsic Properties & Operations** | `SIZE`, `ALIGNMENT`, `OBJECT_SIZE`, `OBJECT_ALIGNMENT`, `LENGTH`, `CAPACITY`, `offsetOf`, `reinterpret`, `truncate`, `canCast`, `fma`, `fill`, `forEach`, `equals`, `append`, `add`, `remove`, `removeAll`, `contains`, `clear`, `emit`, `count`, `MIN`, `MAX`, `MIN_POSITIVE`, `MIN_NORMAL`, `EPSILON`, `INFINITY`, `NAN`, `Panic.raise`, `Memory.local`, `Memory.static`, `allocate`, `deallocate`, `__vyr_entry`, `__vyr_panic` |
| **Native Atomic Operations (§14.3)** | `Atomic<T>`, `Atomic.fence`, `load`, `store`, `exchange`, `compareExchange`, `add`, `sub`, `fetchAdd`, `fetchSub`, `and`, `or`, `xor`, `fetchAnd`, `fetchOr`, `fetchXor` |
| **MemoryOrder Members (§14.3.2)** | `relaxed`, `acquire`, `release`, `acqRel`, `seqCst` |

---

## Appendix C — Deliberate V1 Exclusions and Deferred Features (Non-Normative)

Items listed here are outside Vyr V1. Deferred items carry no commitment to a particular future design or release.

### C.1 Permanently Excluded from the Language

* **Garbage collection, reference counting, destructors, implicit RAII cleanup, and implicit application startup.**
* **Multiple class inheritance, interface inheritance, friend declarations, partial/merged/open classes, runtime class objects/reflection, and standalone type aliases.**

### C.2 V2 Safety & Ergonomics Investigations

* **User-defined generics:** Excluded from Vyr V1 (§1.2); introduction in any future language revision requires a separate design decision. No future inclusion or timeline is committed.

* **Safety diagnostics:** Static-first diagnostics (and optional development instrumentation) for local/embedded object escapes, stale references, allocator and address provenance (including incompatible typed mappings), definite assignment, constructor initialisation/re-entrancy, subscription lifetimes, and interrupt-safety analysis.
* **Access & readonly extensions:** Observational object references, `readonly` instance methods, transitive `readonly`, direct reference-slot bindings/address extraction, and aligned layout member bindings.
* **Language ergonomics:** Destructuring, composite equality, tagged/untagged unions, switch expressions, anonymous functions/closures, shorthand failure/absence propagation, flow-sensitive presence refinement, operator overloading, composite literal shorthand/spread, newtype-style derived types, and enhanced unreachable-code warnings.

### C.3 V3+ Portability, Concurrency & Backend Roadmap

* **Concurrency & Targets:** Dedicated atomic storage types, additional atomic capabilities, multicore implementation and platform-specific guarantees, and additional targets (Cortex-M33/RP2350, x86-64, RISC-V).
* **Deferred Low-Level & Collection Features:** Explicit placement construction (`new ... at ...`), runtime allocator polymorphism/inheritance, embedded class objects in allocators / embedded allocators in classes, per-element embedded-array construction arguments, `do-while` / labelled loops, default/named/variadic parameters, method overloading, downcasts/runtime type tests, strided slices, bulk array copy, alternate string encodings, compiler field reordering, base tail-padding reuse, flattened interface dispatch profiles, explicit calling conventions, dedicated interrupt syntax, and explicit physical register bindings in inline assembly.
* **Standard Library & Tooling:** `Core` math/bit-manipulation/text-processing/dynamic-collection libraries, formatting, linting, and LSP/IDE support.
