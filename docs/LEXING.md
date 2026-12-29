# Source and lexical analysis

C-002 implements LANGUAGE.md §§2.1–2.4, 4.4, 6.2.2, 7.5 and Appendix A.0
at the lexical level, plus the raw-text scanning portion of §14.7.
The library lexer can be used independently of the CLI and LLVM.

## Source coordinates

`SourceText.Decode` validates the entire byte sequence as UTF-8 before returning
a source snapshot, including bytes inside comments and raw assembly.
`SourceText.ReadFile` uses the same decoder. A malformed UTF-8 diagnostic has a
zero-based byte offset in the original input. Decoded text coordinates are
available only after successful decoding.

A single BOM at byte offset zero is consumed and exposed through `HasUtf8Bom`.
Every subsequent scalar stays in the snapshot. An additional BOM outside a
comment, text literal or raw assembly body is an unexpected character.
Source identity is a reference separate from the path. Callers can pass the
same identity for multiple snapshots of one logical source.

Offsets and lengths count UTF-16 code units in the decoded text after the
optional BOM. Spans are half-open. `SourceText.GetLinePosition` returns
zero-based lines and columns, with columns also measured in UTF-16 code
units. A tab occupies one column. A CRLF starts a new line after the LF, so
the offset at its LF still belongs to the previous line. CR and LF alone
each start a new line. EOF can be mapped, including the empty line after a
final line break. Source text preserves the original code units and line endings.

## Tokens, trivia, and recovery

`Lexer.Lex` returns an immutable snapshot of tokens and diagnostics for ordinary
Vyr text. `Lexer.ReadToken` provides the cursor interface for parser-directed
modes. Each token's leading trivia precedes its spelling. EOF owns any
trailing trivia. Concatenating the source slices yields the decoded snapshot.
Documentation comments are identified at their outer opener and preserve all
nested content. Unterminated block comments remain visible as trivia.

Reserved keywords have their own token kinds. Contextual words remain
identifiers and carry a contextual hint. Protected intrinsic and type names
also lex as identifiers. Longest match preserves shifts and prohibited
punctuation as individual tokens. Splitting a shift token into closing angle
brackets belongs to parsing in a type-argument context. Numeric literal tokens
distinguish decimal-point/exponent forms from integer forms and preserve
their source spelling for later binding. Text tokens carry the decoded string
only after successful escape validation.

Diagnostics carry a severity, category and source location. The lexer retains
malformed literal spans, prohibited punctuation and unknown characters.
Ordinary quoted-text recovery stops at a physical line break or EOF, so the
next line can still be tokenized.

## Raw assembly cursor

Call `ReadAssemblyBody` immediately after consuming its opening brace. The
caller selects inline or standalone mode. The method returns the body span,
the closing brace span when present, and the source spans of inline substitution
references. The next ordinary token is read after the closing brace. A mixed
stream can reconstruct the assembly by concatenating the opening token, body
slice and closing brace slice.

For the initial Arm target the raw scanner shields braces and substitution
lookalikes inside assembler comments and quoted text. It recognizes `@`,
`//`, block comments, and line-leading `#`; an immediate such as `#1` within an
instruction remains raw operand text. Single quotes delimit assembler character
literals and double quotes delimit assembler strings. These rules apply only in
raw mode. [Arm integrated assembler comment syntax](https://documentation-service.arm.com/static/63ea82fb8e13d11599a929ff#page=196)

Inline references require a non-reserved ASCII identifier. The lexer preserves
the spelling and reports malformed substitutions. Operand declaration, duplicate
and unknown-name checks need the surrounding grammar and belong to parser or
binding integration. Standalone mode preserves substitution-like text verbatim.
Instruction and directive validity remain the target assembler's responsibility.

## Conformance traceability

| Vectors | Lexical evidence |
|---|---|
| CV-01 L-001, AUD-08.078 | Nested, documentation and unterminated comments, including a line comment ending at EOF. |
| AUD-08.001–002 | Single leading BOM, rejection of a consecutive BOM, and malformed UTF-8 in comments and raw assembly. |
| AUD-08.003–005, CV-01 L-002.29 | Numeric suffix, base and separator rejection, valid exponent separators, comments as separators, and whole-identifier keyword boundaries. |
| CV-03 L-001.1, AUD-01.09/.18 | Contextual names stay identifiers, ASCII identifier spellings are accepted, and non-ASCII identifiers produce lexical errors. Intrinsic-name protection belongs to binding. |
| CV-01 L-002.17a, L-008.26 and L-009.5 | Embedded NUL, Unicode scalar escapes, invalid escapes and rejection of single-quoted Vyr text. Literal type and capacity checks belong to binding. |
| L-003.14–15 | Prohibited compound assignments and increment/decrement retained and diagnosed. |
| AUD-08.082, HW-ASM-01 | Malformed substitutions and unbalanced braces, quoted and commented text retention, and standalone substitution shielding. Operand resolution remains open. |

**AUD-08.005 discrepancy.** The vector requests rejection of `1._5`.
LANGUAGE.md §4.4 and Appendix A.0 require a decimal digit after the point
for it to join a floating token. Section 2.2 allows a separate dot delimiter
and `_5` matches the identifier production. The lexer yields `1`, `.`, and
`_5`; it does not diagnose them as a malformed float. The vector's
whole-expression rejection is pending grammar/semantic verification or formal
clarification of the intended lexical rule.
