// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

import * as vscode from "vscode";

/**
 * C-017C extension foundation.
 * Language server integration and LSP client activation are deferred to C-017D.
 */
export function activate(_context: vscode.ExtensionContext): void {
    // Baseline language registration and TextMate highlighting are declarative
    // via package.json, language-configuration.json and syntaxes/vyr.tmLanguage.json.
}

export function deactivate(): void {
    // Nothing to dispose yet.
}
