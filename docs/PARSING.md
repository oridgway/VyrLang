# Syntax analysis

C-003 implements the syntax stage for LANGUAGE.md Appendix A.1–A.6
and the corresponding normative prose. The compiler library entry point
is `SyntaxTree.Parse(SourceText)`. Syntax validity is one prerequisite for
binding. It gives no guarantee of type correctness, valid names or execution.

## Tree and token retention

The tree owns the source snapshot, module root, token stream, diagnostics
and separately indexed missing and skipped tokens. Nodes are immutable
records with typed children. `Children` enumerates those nodes in source
order. Each node has a location in the original snapshot, using the
[lexer coordinate conventions](LEXING.md#source-coordinates). Leaves keep
the tokens needed to interpret a form. The full token stream retains all
punctuation, trivia and erroneous source, including tokens the AST did not use.
Inserted tokens are zero-width and stay separate from this physical stream.

The parser requests ordinary tokens on demand. When it consumes an
assembly opening brace, it switches the lexer to raw mode and records an
opaque raw body token plus the closing brace when present. Raw assembly
nodes expose substitution spans. The parser checks duplicate declarations and
unknown substitutions against the statement's inline operands. Standalone
assembly retains substitution lookalikes as text. Instructions, constraints and
target register eligibility remain for later stages.

In type-argument contexts, a `>>` token supplies two closing delimiters
with separate source positions. The physical stream still contains the
original shift token. Shifts remain ordinary binary operators elsewhere.

## Parser and binding contract

Recursive descent drives declarations, type forms, statements, prefixes and
postfixes. Precedence climbing implements the Appendix A.6 binary ladder, with
conditional expressions parsed separately for right associativity. Assignment
has a statement node and does not participate in the expression ladder.
A bounded type lookahead distinguishes `view`/`writable` mappings from
ordinary access operands. A failed trial restores the cursor, token stream
and diagnostics, including any raw assembly scanned during the trial.
Plain identifier qualifiers and ambiguous grouped name/access forms retain
their expression shape so binding can resolve their role.

The parser checks declaration and definition-list shapes, method flag
compatibility, required delimiters, intrinsic invocation shapes, direct
absence positions and handler order. Acquisition nodes keep the provider
separate from the enclosing failure handler. The intrinsic provider path ends
at `Memory.local` or `Memory.static`, so later suffixes can apply to the new
object. Iteration has its own statement node. A normally spelled member call
can remain an unresolved invocation when it lacks the iteration binding and
block form.

Missing expressions and types have explicit nodes. Bad declarations and
statements can retain an erroneous token. Delimiter recovery preserves
following statements and declarations where practical, and progress checks
discard a token when a repeating production stalls. Recursive parsing has
an implementation limit of 128 active nesting entries and reports
`VYR2202` at the limit. Left-associative operator, postfix and else-if
chains are read iteratively.

Binding can traverse the tree without rewriting it. It owns name, import,
type and qualifier resolution, literal typing and constant evaluation,
modifier eligibility that depends on the declaration or type, protected
intrinsic redeclarations, access and storage checks, invocation eligibility,
control flow, and later target assembly validation. Driver stages that emit
code must require an error-free compilation.

## Conformance traceability

| Normative coverage | Syntax checks and related vectors |
|---|---|
| §§2.3–2.5, 3 and Appendix A.1–A.3 | Module/import ordering, named import aliases, contextual identifiers, definition value shapes and trailing commas, accessibility, module and member forms. CV-03 L-001.1 and AUD-08.006–009. |
| §§4.8, 6, 11.1 and Appendix A.4 | Primitive and unresolved types, repeated extents, callable contracts, qualified slices and type-context angle splitting. AUD-01.04/.21 and AUD-08.009. |
| §§7.9, 8.2, 10.6–10.7, 11.4–11.5 and Appendix A.6 | Operator grouping, casts, ranges, literals, absence comparison, mappings, provider and handler boundaries. AUD-08.005, .013, .014. |
| §§6.1.4, 8, 10.7 and Appendix A.5 | Collection iteration, statement delimiters, for-header clauses, switch arms, assignment and defer shapes. AUD-08.012, L-003.13 and L-006.19. |
| §§11.6, 14.3, 14.7 and Appendix A.5–A.6 | Direct panic literals, atomic forms, inline and standalone raw scanning, duplicate and unknown inline operands. CV-59 AT-01 and AT-12 syntax portions, HW-ASM-01, AUD-08.082. |
| COMPILER.md §§3.1 and 7 | Missing syntax, multiple independent diagnostics, malformed input, UTF-16 spans and lossless mixed-mode source. |

The complete-file fixtures exercise syntax only. The clarified AUD-08.005
vector covers a dedicated tree assertion for `1._5`; rejecting that member
access is a semantic obligation.
