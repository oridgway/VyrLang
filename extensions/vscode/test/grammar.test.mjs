// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const require = createRequire(import.meta.url);
const oniguruma = require("vscode-oniguruma");
const tm = require("vscode-textmate");

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, "..");
const grammarPath = path.join(rootDir, "syntaxes", "vyr.tmLanguage.json");
const fixturesDir = path.join(__dirname, "fixtures");

let grammarPromise;

async function loadGrammar() {
    if (!grammarPromise) {
        grammarPromise = (async () => {
            const wasmPath = require.resolve("vscode-oniguruma/release/onig.wasm");
            const wasmBin = fs.readFileSync(wasmPath).buffer;
            await oniguruma.loadWASM(wasmBin);

            const registry = new tm.Registry({
                onigLib: Promise.resolve({
                    createOnigScanner: (sources) => new oniguruma.OnigScanner(sources),
                    createOnigString: (str) => new oniguruma.OnigString(str),
                }),
                loadGrammar: async (scopeName) => {
                    if (scopeName === "source.vyr") {
                        const raw = fs.readFileSync(grammarPath, "utf8");
                        return tm.parseRawGrammar(raw, grammarPath);
                    }
                    return null;
                },
            });
            return registry.loadGrammar("source.vyr");
        })();
    }
    return grammarPromise;
}

async function tokenizeLines(text) {
    const grammar = await loadGrammar();
    const lines = text.split(/\r?\n/);
    let ruleStack = tm.INITIAL;
    return lines.map((line) => {
        const result = grammar.tokenizeLine(line, ruleStack);
        ruleStack = result.ruleStack;
        return result.tokens.map((tok) => ({
            text: line.slice(tok.startIndex, tok.endIndex),
            scopes: tok.scopes,
        }));
    });
}

function findToken(tokenizedLines, needle) {
    for (const line of tokenizedLines) {
        for (const tok of line) {
            if (tok.text === needle) {
                return tok;
            }
        }
    }
    return undefined;
}

function findTokens(tokenizedLines, needle) {
    const found = [];
    for (const line of tokenizedLines) {
        for (const tok of line) {
            if (tok.text === needle) {
                found.push(tok);
            }
        }
    }
    return found;
}

function hasScope(token, prefix) {
    assert.ok(token, `Expected token to exist when checking scope '${prefix}'`);
    assert.ok(
        token.scopes.some((s) => s === prefix || s.startsWith(`${prefix}.`)),
        `Expected token '${token.text}' to have scope '${prefix}', got: [${token.scopes.join(", ")}]`,
    );
}

test("grammar loads with scopeName source.vyr", async () => {
    const grammar = await loadGrammar();
    assert.ok(grammar);
    const raw = JSON.parse(fs.readFileSync(grammarPath, "utf8"));
    assert.equal(raw.scopeName, "source.vyr");
});

test("nested block comments and documentation comments", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "comments-strings.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    // Line inside outer block comment after nested /* ... */ must still be a comment.
    const stillComment = lines.find((line) => line.some((t) => t.text.includes("Still inside outer block comment")));
    assert.ok(stillComment);
    hasScope(stillComment[0], "comment.block.vyr");

    // Declaration immediately after closed nested comment must return to normal code.
    const afterNested = findToken(lines, "AfterNested");
    hasScope(afterNested, "variable.other.constant.vyr");

    // Documentation comment remains doc-scoped across nested /* ... */.
    const stillDoc = lines.find((line) => line.some((t) => t.text.includes("Still documentation")));
    assert.ok(stillDoc);
    hasScope(stillDoc[0], "comment.block.documentation.vyr");

    // /**/ is an empty block comment, not a doc comment opener swallowing the rest of the file.
    const afterDoc = findToken(lines, "AfterDoc");
    hasScope(afterDoc, "variable.other.constant.vyr");
    const emptyBlock = findToken(lines, "EmptyBlock");
    hasScope(emptyBlock, "variable.other.constant.vyr");
});

test("string escapes and prohibited single quotes", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "comments-strings.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    for (const esc of ["\\n", "\\r", "\\t", "\\0", "\\\\", "\\\"", "\\u{0041}", "\\u{1F600}"]) {
        hasScope(findToken(lines, esc), "constant.character.escape.vyr");
    }
    hasScope(findToken(lines, "\\q"), "invalid.illegal.escape.vyr");
    const badSingle = lines.find((l) => l.some((t) => t.text.includes("x") && t.scopes.some((s) => s.includes("single-quote"))));
    assert.ok(badSingle, "Expected single-quoted literal to be marked invalid.illegal.single-quote.vyr");
});

test("keyword and identifier boundaries", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "comments-strings.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    for (const ident of ["classification", "returnValue", "my_function_name"]) {
        const tok = findToken(lines, ident);
        assert.ok(tok, `Expected identifier '${ident}'`);
        assert.ok(
            !tok.scopes.some((s) => s.startsWith("keyword.") || s.startsWith("storage.")),
            `Identifier '${ident}' must not be scoped as keyword/storage: [${tok.scopes.join(", ")}]`,
        );
    }

    // Contextual keyword 'length' outside a definition list must remain an ordinary identifier.
    const lengthTok = findToken(lines, "length");
    assert.ok(lengthTok);
    assert.ok(
        !lengthTok.scopes.some((s) => s.startsWith("storage.modifier.definition")),
        `Contextual word 'length' outside [...] must not get definition modifier scope: [${lengthTok.scopes.join(", ")}]`,
    );
});

test("numeric literals including separators and non-float dot boundary", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "comments-strings.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    hasScope(findToken(lines, "123_456"), "constant.numeric.integer.decimal.vyr");
    hasScope(findToken(lines, "0xDEAD_BEEF"), "constant.numeric.hex.vyr");
    hasScope(findToken(lines, "0b0101_1010"), "constant.numeric.binary.vyr");
    hasScope(findToken(lines, "0o77_00"), "constant.numeric.octal.vyr");
    hasScope(findToken(lines, "3.14_15e+2"), "constant.numeric.float.vyr");
    hasScope(findToken(lines, "1e6"), "constant.numeric.float.vyr");

    // 1._5 must not be tokenized as a single float literal (AUD-08.005).
    assert.equal(findToken(lines, "1._5"), undefined);
});

test("definition parameters, modifiers and generic intrinsic types", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "complete.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    hasScope(findToken(lines, "static"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "entry"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "panic"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "failable"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "voidable"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "section"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "alignment"), "storage.modifier.definition.vyr");
    hasScope(findToken(lines, "capacity"), "storage.modifier.definition.vyr");

    for (const builtin of ["Atomic", "Array", "Slice"]) {
        const matches = findTokens(lines, builtin);
        assert.ok(matches.length > 0, `Expected builtin '${builtin}'`);
        hasScope(matches[0], "support.type.builtin.vyr");
    }

    hasScope(findToken(lines, "import"), "keyword.control.import.vyr");
    hasScope(findToken(lines, "from"), "keyword.control.import.vyr");
    hasScope(findToken(lines, "defer"), "keyword.control.flow.vyr");
    hasScope(findToken(lines, "fail"), "keyword.control.flow.vyr");
    hasScope(findToken(lines, "uninitialized"), "keyword.other.vyr");
});

test("inline and standalone assembly regions", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "assembly.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    // Inline substitution ${c} highlighted as placeholder.
    hasScope(findToken(lines, "${c}"), "variable.other.placeholder.vyr");
    hasScope(findToken(lines, "${a}"), "variable.other.placeholder.vyr");
    hasScope(findToken(lines, "${b}"), "variable.other.placeholder.vyr");

    // Malformed substitution ${123} flagged invalid.
    hasScope(findToken(lines, "${123}"), "invalid.illegal.substitution.vyr");

    // Standalone assembly body preserves ${not_a_substitution} as comment/raw, never placeholder.
    const standaloneLine = lines.find((line) => line.some((t) => t.text.includes("${not_a_substitution}")));
    assert.ok(standaloneLine);
    assert.ok(!standaloneLine.some((t) => t.scopes.some((s) => s.includes("placeholder"))));

    // Arm comment styles inside raw asm.
    const atComment = lines.find((line) => line.some((t) => t.text.includes("Arm at-comment")));
    assert.ok(atComment);
    assert.ok(atComment.some((t) => t.scopes.some((s) => s.includes("comment.line.at-sign.asm.vyr"))));

    const hashComment = lines.find((line) => line.some((t) => t.text.includes("Line-leading hash comment")));
    assert.ok(hashComment);
    assert.ok(hashComment.some((t) => t.scopes.some((s) => s.includes("comment.line.number-sign.asm.vyr"))));
});

test("operators and prohibited compound assignment/increment", async () => {
    const lines = await tokenizeLines("const a = 1..4; var b = a << 2; b += 1; b++;");
    hasScope(findToken(lines, ".."), "keyword.operator.range.vyr");
    hasScope(findToken(lines, "<<"), "keyword.operator.shift.vyr");
    hasScope(findToken(lines, "+="), "invalid.illegal.operator.vyr");
    hasScope(findToken(lines, "++"), "invalid.illegal.operator.vyr");
});

test("incomplete and malformed source recovers cleanly across lines", async () => {
    const fixture = fs.readFileSync(path.join(fixturesDir, "incomplete.vyr"), "utf8");
    const lines = await tokenizeLines(fixture);

    // Unterminated string on line 4 must not swallow line 5!
    const okVar = findToken(lines, "ok");
    hasScope(okVar, "variable.other.constant.vyr");
    hasScope(findToken(lines, "123"), "constant.numeric.integer.decimal.vyr");

    // Unterminated block comment at EOF stays commented.
    const eofLine = lines.find((line) => line.some((t) => t.text.includes("StillCommented")));
    assert.ok(eofLine);
    hasScope(eofLine[0], "comment.block.vyr");
});
