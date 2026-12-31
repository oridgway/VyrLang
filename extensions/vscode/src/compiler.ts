// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

import * as fs from "node:fs";
import * as path from "node:path";

export type VyrCliCommand = "buildProject" | "buildFile" | "emitIr" | "doctor";

export interface CompilerExecutable {
    command: string;
    baseArgs: string[];
    source: "configured" | "path" | "dev-build";
    displayPath: string;
}

export interface CompilerDiscoveryOptions {
    explicitPath?: string;
    dotnetPath?: string;
    extensionPath: string;
    pathEnv?: string;
    platform?: NodeJS.Platform;
    existsSync?: (p: string) => boolean;
}

export interface ParsedCompilerDiagnostic {
    file?: string;
    line: number; // 0-based
    column: number; // 0-based
    code: string;
    category: string;
    severity: "Error" | "Warning" | "Info";
    message: string;
}

const SOURCE_DIAG_RE = /^(.+?):(\d+):(\d+)\s+(VYR\d+)\s+(\w+)\s+(Error|Warning|Info):\s*(.*)$/;
const BYTE_DIAG_RE = /^(.+?)\s+\(byte\s+(\d+)\)\s+(VYR\d+)\s+(\w+)\s+(Error|Warning|Info):\s*(.*)$/;
const DRIVER_DIAG_RE = /^(VYR\d+)\s+(\w+)\s+(Error|Warning|Info):\s*(.*)$/;
const INDENTED_LOC_RE = /^\s+(.+?)(?::(\d+):(\d+))?\s*$/;

/**
 * Discovers the Vyr compiler executable with precedence:
 * 1. Explicit `vyr.compiler.path` setting (error if missing; never falls back silently).
 * 2. `vyrc` executable found on `PATH`.
 * 3. Repository development build (`src/Vyr.Cli/bin/{Release,Debug}/net10.0/vyrc.dll`) via `dotnet`.
 */
export function resolveCompiler(options: CompilerDiscoveryOptions): {
    compiler?: CompilerExecutable;
    error?: string;
} {
    const exists = options.existsSync ?? fs.existsSync;
    const platform = options.platform ?? process.platform;
    const dotnet = (options.dotnetPath ?? "dotnet").trim() || "dotnet";
    const explicit = (options.explicitPath ?? "").trim();

    if (explicit.length > 0) {
        if (!exists(explicit)) {
            return {
                error: `Configured Vyr compiler path does not exist: '${explicit}'. Update 'vyr.compiler.path' or clear it to use automatic discovery.`,
            };
        }
        if (explicit.endsWith(".dll")) {
            return {
                compiler: {
                    command: dotnet,
                    baseArgs: [explicit],
                    source: "configured",
                    displayPath: explicit,
                },
            };
        }
        return {
            compiler: {
                command: explicit,
                baseArgs: [],
                source: "configured",
                displayPath: explicit,
            },
        };
    }

    const exeName = platform === "win32" ? "vyrc.exe" : "vyrc";
    const pathEnv = options.pathEnv ?? process.env.PATH ?? "";
    const sep = platform === "win32" ? ";" : ":";
    for (const dir of pathEnv.split(sep)) {
        const trimmed = dir.trim();
        if (!trimmed) {
            continue;
        }
        const candidate = path.join(trimmed, exeName);
        if (exists(candidate)) {
            return {
                compiler: {
                    command: candidate,
                    baseArgs: [],
                    source: "path",
                    displayPath: candidate,
                },
            };
        }
    }

    const devCandidates = [
        path.resolve(options.extensionPath, "../../src/Vyr.Cli/bin/Release/net10.0/vyrc.dll"),
        path.resolve(options.extensionPath, "../../src/Vyr.Cli/bin/Debug/net10.0/vyrc.dll"),
    ];
    for (const dll of devCandidates) {
        if (exists(dll)) {
            return {
                compiler: {
                    command: dotnet,
                    baseArgs: [dll],
                    source: "dev-build",
                    displayPath: dll,
                },
            };
        }
    }

    return {
        error: "Could not find the Vyr compiler ('vyrc'). Configure 'vyr.compiler.path', add 'vyrc' to PATH, or build src/Vyr.Cli.",
    };
}

/**
 * Constructs exact process arguments matching `src/Vyr.Cli/Program.cs` syntax
 * without shell quoting or command-string interpolation.
 */
export function buildCliArguments(
    command: VyrCliCommand,
    target: { configPath?: string; inputPath?: string },
): string[] {
    switch (command) {
        case "buildProject":
            if (!target.configPath) {
                throw new Error("A vyr.config.json path is required for 'buildProject'.");
            }
            return ["build", "--config", target.configPath];
        case "buildFile":
            if (!target.inputPath) {
                throw new Error("A .vyr source file path is required for 'buildFile'.");
            }
            return ["build", target.inputPath];
        case "emitIr":
            if (target.configPath) {
                return ["emit-ir", "--config", target.configPath];
            }
            if (target.inputPath) {
                return ["emit-ir", target.inputPath];
            }
            throw new Error("Either a vyr.config.json or a .vyr source file is required for 'emitIr'.");
        case "doctor":
            return target.configPath ? ["doctor", "--config", target.configPath] : ["doctor"];
    }
}

/**
 * Parses `SourceDiagnostic` and `DriverDiagnostic` lines emitted by `vyrc`
 * into structured diagnostic entries (handling paths with spaces and missing spans).
 */
export function parseCompilerDiagnostics(output: string): ParsedCompilerDiagnostic[] {
    const lines = output.split(/\r?\n/);
    const diagnostics: ParsedCompilerDiagnostic[] = [];

    for (let i = 0; i < lines.length; i++) {
        const line = lines[i];
        if (!line) {
            continue;
        }

        const srcMatch = SOURCE_DIAG_RE.exec(line);
        if (srcMatch) {
            diagnostics.push({
                file: srcMatch[1],
                line: Math.max(0, Number.parseInt(srcMatch[2], 10) - 1),
                column: Math.max(0, Number.parseInt(srcMatch[3], 10) - 1),
                code: srcMatch[4],
                category: srcMatch[5],
                severity: srcMatch[6] as "Error" | "Warning" | "Info",
                message: srcMatch[7],
            });
            continue;
        }

        const byteMatch = BYTE_DIAG_RE.exec(line);
        if (byteMatch) {
            diagnostics.push({
                file: byteMatch[1],
                line: 0,
                column: 0,
                code: byteMatch[3],
                category: byteMatch[4],
                severity: byteMatch[5] as "Error" | "Warning" | "Info",
                message: `${byteMatch[6]} (byte ${byteMatch[2]})`,
            });
            continue;
        }

        const driverMatch = DRIVER_DIAG_RE.exec(line);
        if (driverMatch) {
            let file: string | undefined;
            let diagLine = 0;
            let diagCol = 0;
            if (i + 1 < lines.length) {
                const locMatch = INDENTED_LOC_RE.exec(lines[i + 1]);
                if (locMatch && !DRIVER_DIAG_RE.test(lines[i + 1].trim())) {
                    file = locMatch[1];
                    if (locMatch[2]) {
                        diagLine = Math.max(0, Number.parseInt(locMatch[2], 10) - 1);
                    }
                    if (locMatch[3]) {
                        diagCol = Math.max(0, Number.parseInt(locMatch[3], 10) - 1);
                    }
                    i++;
                }
            }
            diagnostics.push({
                file,
                line: diagLine,
                column: diagCol,
                code: driverMatch[1],
                category: driverMatch[2],
                severity: driverMatch[3] as "Error" | "Warning" | "Info",
                message: driverMatch[4],
            });
        }
    }

    return diagnostics;
}
