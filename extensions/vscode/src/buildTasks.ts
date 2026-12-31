// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

import * as cp from "node:child_process";
import * as path from "node:path";
import * as vscode from "vscode";
import {
    buildCliArguments,
    parseCompilerDiagnostics,
    resolveCompiler,
    VyrCliCommand,
} from "./compiler";

interface VyrTaskDefinition extends vscode.TaskDefinition {
    type: "vyr";
    command: VyrCliCommand;
    configPath?: string;
    inputPath?: string;
}

const BUILD_DIAGNOSTICS_NAME = "Vyr Build";

export function registerBuildIntegration(context: vscode.ExtensionContext): void {
    const buildDiagnostics = vscode.languages.createDiagnosticCollection(BUILD_DIAGNOSTICS_NAME);
    const outputChannel = vscode.window.createOutputChannel("Vyr Build");
    context.subscriptions.push(buildDiagnostics, outputChannel);

    const provider: vscode.TaskProvider = {
        provideTasks: async () => provideDefaultTasks(context),
        resolveTask: (task) => resolveVyrTask(context, task),
    };
    context.subscriptions.push(vscode.tasks.registerTaskProvider("vyr", provider));

    context.subscriptions.push(
        vscode.commands.registerCommand("vyr.buildProject", () =>
            runCommand(context, buildDiagnostics, outputChannel, "buildProject")),
        vscode.commands.registerCommand("vyr.buildCurrentFile", () =>
            runCommand(context, buildDiagnostics, outputChannel, "buildFile")),
        vscode.commands.registerCommand("vyr.emitIr", () =>
            runCommand(context, buildDiagnostics, outputChannel, "emitIr")),
        vscode.commands.registerCommand("vyr.doctor", () =>
            runCommand(context, buildDiagnostics, outputChannel, "doctor")),
    );
}

async function provideDefaultTasks(context: vscode.ExtensionContext): Promise<vscode.Task[]> {
    if (!vscode.workspace.isTrusted) {
        return [];
    }
    const configs = await vscode.workspace.findFiles("**/vyr.config.json", "**/{node_modules,.git,bin,obj,build,out}/**");
    const tasks: vscode.Task[] = [];
    for (const cfg of configs) {
        const def: VyrTaskDefinition = {
            type: "vyr",
            command: "buildProject",
            configPath: cfg.fsPath,
        };
        const task = createTask(context, def, `Build ${path.basename(path.dirname(cfg.fsPath))}`, vscode.TaskGroup.Build);
        if (task) {
            tasks.push(task);
        }
    }
    return tasks;
}

function resolveVyrTask(context: vscode.ExtensionContext, task: vscode.Task): vscode.Task | undefined {
    if (!vscode.workspace.isTrusted) {
        return undefined;
    }
    const def = task.definition as VyrTaskDefinition;
    if (def.type !== "vyr" || !def.command) {
        return undefined;
    }
    return createTask(context, def, task.name, task.group);
}

function createTask(
    context: vscode.ExtensionContext,
    def: VyrTaskDefinition,
    label: string,
    group?: vscode.TaskGroup,
): vscode.Task | undefined {
    const resolved = getCompiler(context);
    if (!resolved.compiler) {
        return undefined;
    }

    let args: string[];
    try {
        args = [...resolved.compiler.baseArgs, ...buildCliArguments(def.command, def)];
    } catch {
        return undefined;
    }

    const cwd = def.configPath
        ? path.dirname(def.configPath)
        : def.inputPath
            ? path.dirname(def.inputPath)
            : vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;

    const execution = new vscode.ProcessExecution(resolved.compiler.command, args, cwd ? { cwd } : undefined);
    const task = new vscode.Task(
        def,
        vscode.TaskScope.Workspace,
        label,
        "vyr",
        execution,
        ["$vyr"],
    );
    if (group) {
        task.group = group;
    }
    return task;
}

function getCompiler(context: vscode.ExtensionContext) {
    const cfg = vscode.workspace.getConfiguration("vyr");
    return resolveCompiler({
        explicitPath: cfg.get<string>("compiler.path", ""),
        dotnetPath: cfg.get<string>("languageServer.dotnetPath", "dotnet"),
        extensionPath: context.extensionPath,
    });
}

async function ensureSavedFiles(): Promise<boolean> {
    const dirty = vscode.workspace.textDocuments.filter(
        (doc) => doc.isDirty && (doc.languageId === "vyr" || path.basename(doc.fileName) === "vyr.config.json"),
    );
    if (dirty.length === 0) {
        return true;
    }
    const choice = await vscode.window.showWarningMessage(
        `There are ${dirty.length} unsaved Vyr file(s). Native compilation reads saved files from disk.`,
        { modal: true },
        "Save All & Build",
        "Build Saved Files",
    );
    if (choice === "Save All & Build") {
        const results = await Promise.all(dirty.map((doc) => doc.save()));
        if (results.some((ok) => !ok)) {
            void vscode.window.showErrorMessage("One or more Vyr files failed to save. Build aborted.");
            return false;
        }
        return true;
    }
    return choice === "Build Saved Files";
}

async function pickConfigPath(): Promise<string | undefined> {
    const configs = await vscode.workspace.findFiles("**/vyr.config.json", "**/{node_modules,.git,bin,obj,build,out}/**");
    if (configs.length === 0) {
        return undefined;
    }
    const sorted = [...configs].sort((a, b) => a.fsPath.localeCompare(b.fsPath));
    if (sorted.length === 1) {
        return sorted[0].fsPath;
    }
    const picked = await vscode.window.showQuickPick(
        sorted.map((uri) => ({
            label: path.basename(path.dirname(uri.fsPath)),
            description: uri.fsPath,
            uri,
        })),
        { placeHolder: "Select a Vyr project (vyr.config.json)" },
    );
    return picked?.uri.fsPath;
}

async function runCommand(
    context: vscode.ExtensionContext,
    buildDiagnostics: vscode.DiagnosticCollection,
    outputChannel: vscode.OutputChannel,
    command: VyrCliCommand,
): Promise<void> {
    if (!vscode.workspace.isTrusted) {
        void vscode.window.showErrorMessage("Vyr build commands are disabled in untrusted workspaces.");
        return;
    }

    const discovered = getCompiler(context);
    if (!discovered.compiler) {
        void vscode.window.showErrorMessage(discovered.error ?? "Vyr compiler could not be found.");
        return;
    }

    if (command !== "doctor" && !(await ensureSavedFiles())) {
        return;
    }

    let configPath: string | undefined;
    let inputPath: string | undefined;
    if (command === "buildProject") {
        configPath = await pickConfigPath();
        if (!configPath) {
            void vscode.window.showErrorMessage("No vyr.config.json project found in the workspace.");
            return;
        }
    } else if (command === "buildFile") {
        const active = vscode.window.activeTextEditor?.document;
        if (!active || active.languageId !== "vyr" || active.uri.scheme !== "file") {
            void vscode.window.showErrorMessage("Open a saved .vyr file to run 'Vyr: Build Current File'.");
            return;
        }
        inputPath = active.uri.fsPath;
    } else if (command === "emitIr") {
        const active = vscode.window.activeTextEditor?.document;
        if (active && active.languageId === "vyr" && active.uri.scheme === "file") {
            inputPath = active.uri.fsPath;
        } else {
            configPath = await pickConfigPath();
        }
        if (!configPath && !inputPath) {
            void vscode.window.showErrorMessage("Open a .vyr file or have a vyr.config.json project in the workspace.");
            return;
        }
    } else if (command === "doctor") {
        configPath = await pickConfigPath();
    }

    const args = [...discovered.compiler.baseArgs, ...buildCliArguments(command, { configPath, inputPath })];
    const cwd = configPath
        ? path.dirname(configPath)
        : inputPath
            ? path.dirname(inputPath)
            : vscode.workspace.workspaceFolders?.[0]?.uri.fsPath ?? process.cwd();

    buildDiagnostics.clear();
    outputChannel.clear();
    outputChannel.show(true);
    outputChannel.appendLine(`> ${discovered.compiler.command} ${args.join(" ")}`);

    await vscode.window.withProgress(
        {
            location: vscode.ProgressLocation.Notification,
            title: `Vyr: ${command}`,
            cancellable: true,
        },
        async (_progress, token) => {
            const { exitCode, stdout, stderr, cancelled } = await executeProcess(
                discovered.compiler!.command,
                args,
                cwd,
                outputChannel,
                token,
            );

            if (cancelled) {
                outputChannel.appendLine("Build cancelled.");
                void vscode.window.showWarningMessage("Vyr build cancelled.");
                return;
            }

            const parsed = parseCompilerDiagnostics(`${stdout}\n${stderr}`);
            publishBuildDiagnostics(buildDiagnostics, parsed, configPath ?? inputPath);

            if (exitCode === 0) {
                const artifactLine = stdout.split(/\r?\n/).find((l) => l.trim().length > 0 && command === "buildProject");
                const suffix = artifactLine ? ` Output: ${artifactLine.trim()}` : "";
                void vscode.window.showInformationMessage(`Vyr ${command} succeeded.${suffix}`);
            } else {
                void vscode.window.showErrorMessage(`Vyr ${command} failed (exit code ${exitCode}). See 'Vyr Build' output and Problems panel.`);
            }
        },
    );
}

function publishBuildDiagnostics(
    collection: vscode.DiagnosticCollection,
    parsed: ReturnType<typeof parseCompilerDiagnostics>,
    fallbackFile?: string,
): void {
    const byUri = new Map<string, vscode.Diagnostic[]>();
    for (const d of parsed) {
        const filePath = d.file ?? fallbackFile;
        if (!filePath) {
            continue;
        }
        const key = vscode.Uri.file(filePath).toString();
        let list = byUri.get(key);
        if (!list) {
            list = [];
            byUri.set(key, list);
        }
        const severity = d.severity === "Error"
            ? vscode.DiagnosticSeverity.Error
            : d.severity === "Warning"
                ? vscode.DiagnosticSeverity.Warning
                : vscode.DiagnosticSeverity.Information;
        const range = new vscode.Range(d.line, d.column, d.line, d.column);
        const diag = new vscode.Diagnostic(range, d.message, severity);
        diag.code = d.code;
        diag.source = BUILD_DIAGNOSTICS_NAME;
        list.push(diag);
    }

    for (const [uriStr, list] of byUri) {
        collection.set(vscode.Uri.parse(uriStr), list);
    }
}

function executeProcess(
    command: string,
    args: string[],
    cwd: string,
    outputChannel: vscode.OutputChannel,
    token: vscode.CancellationToken,
): Promise<{ exitCode: number; stdout: string; stderr: string; cancelled: boolean }> {
    return new Promise((resolve) => {
        let stdout = "";
        let stderr = "";
        let cancelled = false;
        const child = cp.spawn(command, args, { cwd, shell: false });

        const cancelSub = token.onCancellationRequested(() => {
            cancelled = true;
            child.kill();
        });

        child.stdout?.on("data", (chunk: Buffer) => {
            const text = chunk.toString("utf8");
            stdout += text;
            outputChannel.append(text);
        });
        child.stderr?.on("data", (chunk: Buffer) => {
            const text = chunk.toString("utf8");
            stderr += text;
            outputChannel.append(text);
        });
        child.on("error", (err) => {
            cancelSub.dispose();
            stderr += err.message;
            outputChannel.appendLine(err.message);
            resolve({ exitCode: -1, stdout, stderr, cancelled });
        });
        child.on("close", (code) => {
            cancelSub.dispose();
            resolve({ exitCode: code ?? -1, stdout, stderr, cancelled });
        });
    });
}
