// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import cp from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const require = createRequire(import.meta.url);
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const extRoot = path.resolve(__dirname, "..");

const {
    resolveCompiler,
    buildCliArguments,
    parseCompilerDiagnostics,
} = require(path.join(extRoot, "out", "compiler.js"));

test("compiler discovery respects explicit > PATH > dev-build precedence", () => {
    const extPath = "/repo/extensions/vscode";
    const devDll = path.resolve(extPath, "../../src/Vyr.Cli/bin/Release/net10.0/vyrc.dll");
    const pathExe = path.join("/usr/local/bin", process.platform === "win32" ? "vyrc.exe" : "vyrc");
    const explicitExe = "/opt/vyr/vyrc";

    // 1. Explicit wins over PATH and dev build.
    const fromExplicit = resolveCompiler({
        explicitPath: explicitExe,
        extensionPath: extPath,
        pathEnv: "/usr/local/bin",
        existsSync: (p) => p === explicitExe || p === pathExe || p === devDll,
    });
    assert.equal(fromExplicit.compiler?.source, "configured");
    assert.equal(fromExplicit.compiler?.command, explicitExe);

    // 2. Missing explicit path fails clearly rather than silently falling back.
    const missingExplicit = resolveCompiler({
        explicitPath: "/does/not/exist/vyrc",
        extensionPath: extPath,
        pathEnv: "/usr/local/bin",
        existsSync: (p) => p === pathExe || p === devDll,
    });
    assert.equal(missingExplicit.compiler, undefined);
    assert.match(missingExplicit.error ?? "", /does not exist/);

    // 3. Explicit .dll launches via dotnet.
    const fromExplicitDll = resolveCompiler({
        explicitPath: "/custom/vyrc.dll",
        dotnetPath: "/usr/bin/dotnet",
        extensionPath: extPath,
        existsSync: (p) => p === "/custom/vyrc.dll",
    });
    assert.equal(fromExplicitDll.compiler?.command, "/usr/bin/dotnet");
    assert.deepEqual(fromExplicitDll.compiler?.baseArgs, ["/custom/vyrc.dll"]);

    // 4. PATH wins over dev build.
    const fromPath = resolveCompiler({
        extensionPath: extPath,
        pathEnv: "/usr/local/bin",
        existsSync: (p) => p === pathExe || p === devDll,
    });
    assert.equal(fromPath.compiler?.source, "path");
    assert.equal(fromPath.compiler?.command, pathExe);

    // 5. Dev build fallback uses dotnet.
    const fromDev = resolveCompiler({
        extensionPath: extPath,
        pathEnv: "/empty/bin",
        existsSync: (p) => p === devDll,
    });
    assert.equal(fromDev.compiler?.source, "dev-build");
    assert.deepEqual(fromDev.compiler?.baseArgs, [devDll]);

    // 6. None available returns actionable error.
    const none = resolveCompiler({
        extensionPath: extPath,
        pathEnv: "/empty/bin",
        existsSync: () => false,
    });
    assert.equal(none.compiler, undefined);
    assert.match(none.error ?? "", /vyr\.compiler\.path/);
});

test("buildCliArguments matches vyrc syntax and preserves configured project sources", () => {
    assert.deepEqual(
        buildCliArguments("buildProject", { configPath: "/my project/vyr.config.json" }),
        ["build", "--config", "/my project/vyr.config.json"],
    );
    assert.deepEqual(
        buildCliArguments("buildFile", { inputPath: "/my project/main.vyr" }),
        ["build", "/my project/main.vyr"],
    );
    assert.deepEqual(
        buildCliArguments("emitIr", { configPath: "/my project/vyr.config.json" }),
        ["emit-ir", "--config", "/my project/vyr.config.json"],
    );
    assert.deepEqual(
        buildCliArguments("emitIr", { inputPath: "/my project/main.vyr" }),
        ["emit-ir", "/my project/main.vyr"],
    );
    assert.deepEqual(
        buildCliArguments("doctor", { configPath: "/my project/vyr.config.json" }),
        ["doctor", "--config", "/my project/vyr.config.json"],
    );
    assert.deepEqual(buildCliArguments("doctor", {}), ["doctor"]);
});

test("parseCompilerDiagnostics handles paths with spaces, byte offsets and driver errors", () => {
    const sample = [
        "/home/user/My Vyr Project/src/main.vyr:12:5 VYR2301 Semantic Error: Type mismatch.",
        "/home/user/My Vyr Project/src/lib.vyr:3:1 VYR2201 Syntax Warning: Unused token.",
        "/home/user/bad.vyr (byte 42) VYR2001 Source Error: Malformed UTF-8.",
        "VYR1001 Configuration Error: Invalid JSON manifest.",
        "  /home/user/My Vyr Project/vyr.config.json:2:10",
        "VYR1002 Toolchain Error: LLVM tool 'llc' not found.",
    ].join("\n");

    const parsed = parseCompilerDiagnostics(sample);
    assert.equal(parsed.length, 5);

    assert.equal(parsed[0].file, "/home/user/My Vyr Project/src/main.vyr");
    assert.equal(parsed[0].line, 11);
    assert.equal(parsed[0].column, 4);
    assert.equal(parsed[0].code, "VYR2301");
    assert.equal(parsed[0].severity, "Error");

    assert.equal(parsed[1].severity, "Warning");
    assert.equal(parsed[2].message, "Malformed UTF-8. (byte 42)");

    assert.equal(parsed[3].file, "/home/user/My Vyr Project/vyr.config.json");
    assert.equal(parsed[3].line, 1);
    assert.equal(parsed[3].column, 9);

    assert.equal(parsed[4].file, undefined);
    assert.equal(parsed[4].code, "VYR1002");
});

test("package.json problem matcher matches source diagnostics with spaces", () => {
    const pkg = JSON.parse(fs.readFileSync(path.join(extRoot, "package.json"), "utf8"));
    const matcher = pkg.contributes.problemMatchers.find((m) => m.name === "vyr");
    assert.ok(matcher);
    assert.equal(matcher.owner, "vyr-build");
    const re = new RegExp(matcher.pattern.regexp);
    const match = re.exec("/home/dev/Audio DSP/main.vyr:7:13 VYR2301 Semantic Error: Unknown identifier.");
    assert.ok(match);
    assert.equal(match[1], "/home/dev/Audio DSP/main.vyr");
    assert.equal(match[2], "7");
    assert.equal(match[3], "13");
    assert.equal(match[4], "VYR2301");
    assert.equal(match[6], "Error");
    assert.equal(match[7], "Unknown identifier.");
});

test("discovered repository Vyr.Cli executes --version cleanly", () => {
    const resolved = resolveCompiler({ extensionPath: extRoot, pathEnv: "" });
    assert.ok(resolved.compiler, resolved.error);
    const out = cp.execFileSync(resolved.compiler.command, [...resolved.compiler.baseArgs, "--version"], {
        encoding: "utf8",
    });
    assert.match(out.trim(), /^vyrc\s+/);
});
