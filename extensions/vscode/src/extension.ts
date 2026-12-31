// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

import * as fs from "node:fs";
import * as path from "node:path";
import * as vscode from "vscode";
import {
    LanguageClient,
    LanguageClientOptions,
    ServerOptions,
    TransportKind,
} from "vscode-languageclient/node";

import { registerBuildIntegration } from "./buildTasks";

let client: LanguageClient | undefined;

function resolveServerDll(context: vscode.ExtensionContext): string | undefined {
    const config = vscode.workspace.getConfiguration("vyr");
    const explicit = config.get<string>("languageServer.path", "").trim();
    if (explicit.length > 0) {
        return fs.existsSync(explicit) ? explicit : undefined;
    }

    const candidates = [
        path.resolve(context.extensionPath, "../../src/Vyr.LanguageServer/bin/Release/net10.0/Vyr.LanguageServer.dll"),
        path.resolve(context.extensionPath, "../../src/Vyr.LanguageServer/bin/Debug/net10.0/Vyr.LanguageServer.dll"),
    ];
    return candidates.find((candidate) => fs.existsSync(candidate));
}

export async function activate(context: vscode.ExtensionContext): Promise<void> {
    // Register build commands and task provider independently of language server availability.
    registerBuildIntegration(context);

    // Respect VS Code workspace trust; baseline TextMate highlighting remains active.
    if (!vscode.workspace.isTrusted) {
        return;
    }

    const serverDll = resolveServerDll(context);
    if (!serverDll) {
        void vscode.window.showWarningMessage(
            "Vyr language server was not found. Build src/Vyr.LanguageServer or configure 'vyr.languageServer.path'. Syntax highlighting remains active.",
        );
        return;
    }

    const config = vscode.workspace.getConfiguration("vyr");
    const dotnetPath = config.get<string>("languageServer.dotnetPath", "dotnet").trim() || "dotnet";

    const serverOptions: ServerOptions = {
        command: dotnetPath,
        args: [serverDll],
        transport: TransportKind.stdio,
    };

    const configWatcher = vscode.workspace.createFileSystemWatcher("**/vyr.config.json");
    const sourceWatcher = vscode.workspace.createFileSystemWatcher("**/*.vyr");
    context.subscriptions.push(configWatcher, sourceWatcher);

    const clientOptions: LanguageClientOptions = {
        documentSelector: [{ scheme: "file", language: "vyr" }],
        synchronize: {
            fileEvents: [configWatcher, sourceWatcher],
        },
        outputChannelName: "Vyr Language Server",
    };

    const instance = new LanguageClient(
        "vyrLanguageServer",
        "Vyr Language Server",
        serverOptions,
        clientOptions,
    );

    try {
        await instance.start();
        client = instance;
        context.subscriptions.push({
            dispose: () => {
                void instance.stop();
            },
        });
    } catch (error) {
        const message = error instanceof Error ? error.message : String(error);
        void vscode.window.showWarningMessage(
            `Failed to start Vyr language server: ${message}. Syntax highlighting remains active.`,
        );
    }
}

export async function deactivate(): Promise<void> {
    const active = client;
    client = undefined;
    if (active) {
        await active.stop();
    }
}
