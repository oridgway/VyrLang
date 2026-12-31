# Vyr VS Code Extension (`extensions/vscode`)

Language support, TextMate grammar, bundled self-contained language server,
IntelliSense, navigation, semantic highlighting and build integration for the
**Vyr** systems programming language (`.vyr`).

Editor functionality requires **no** separate .NET SDK, .NET runtime or LLVM
installation when using the packaged Linux x64 VSIX. Native builds require a
separately available `vyrc` compiler and compatible LLVM toolchain.

## Installation (local VSIX)

```bash
code --install-extension extensions/vscode/vyr-vscode-0.0.1-linux-x64.vsix
```

To install in an isolated profile for testing:

```bash
code --user-data-dir /tmp/vyr-vscode-data --extensions-dir /tmp/vyr-vscode-ext \
  --install-extension extensions/vscode/vyr-vscode-0.0.1-linux-x64.vsix
```

## Packaging from a clean checkout

```bash
cd extensions/vscode
npm ci
npm test
npm run package:linux-x64
```

Produces `extensions/vscode/vyr-vscode-0.0.1-linux-x64.vsix` (uses local
publisher identifier `oridgway`; not published to the Marketplace).

## Manual acceptance checklist (interactive VS Code)

1. Install the VSIX into an isolated VS Code profile (outside the repo checkout).
2. Open a standalone `.vyr` file and a configured `vyr.config.json` multi-module project.
3. Verify:
   - Status bar shows **Vyr** and TextMate highlighting works on standard themes.
   - Bundled language server starts cleanly (check **Vyr Language Server** output channel).
   - Live diagnostics appear on errors and clear without saving once fixed.
   - Completion works for scope, aliases, static/instance members, modifiers, types and imports (and stays quiet inside comments/strings).
   - Signature help highlights the active parameter in nested calls.
   - Hover shows signature/doc comments and highlights the usage span.
   - **F12** (Go to Definition) and **Shift+F12** (Find References) work across aliases.
   - **Outline** view displays hierarchical declarations.
   - Semantic highlighting supplements TextMate colours.
   - `Ctrl+Shift+B` and Command Palette build commands work with a configured `vyrc`, and prompt/abort cleanly on unsaved/failed saves.
   - Untrusted workspaces disable both the language server and build tasks while keeping TextMate highlighting.

## Organisation

```
extensions/vscode/
├── package.json                 # Extension manifest (language id `vyr`, scope `source.vyr`)
├── package-lock.json            # Committed lockfile for reproducible installs
├── tsconfig.json                # Strict TypeScript config
├── language-configuration.json  # Comments, brackets, auto-close, indentation, folding
├── syntaxes/
│   └── vyr.tmLanguage.json      # TextMate grammar (`source.vyr`)
├── src/
│   └── extension.ts             # Minimal activation entry point (LSP deferred to C-017D)
├── test/
│   ├── fixtures/                # Representative Vyr V1 syntax fixtures
│   └── grammar.test.mjs         # Automated grammar tests via vscode-textmate/oniguruma
└── .vscode/
    ├── launch.json              # F5 Extension Development Host launch configuration
    └── tasks.json               # Default `npm: compile` build task
```

## Development setup

Prerequisites: Node.js 22+ and npm.

```bash
cd extensions/vscode
npm ci
npm test
```

Scripts:
- `npm run compile` — compile `src/extension.ts` to `out/extension.js`
- `npm run watch` — incremental TypeScript watch build
- `npm run check:grammar` — validate grammar and language configuration JSON
- `npm run test:grammar` — run automated TextMate tokenisation tests
- `npm test` — compile, validate JSON and execute grammar tests

## Manual testing in VS Code (F5)

1. Open `extensions/vscode` as a folder in VS Code.
2. Run `npm ci` once if `node_modules/` is not installed.
3. Press **F5** to launch the **Run Vyr Extension** configuration in a new
   Extension Development Host window.
4. Open any `.vyr` file (for example, `test/fixtures/complete.vyr`,
   `test/fixtures/comments-strings.vyr`, `test/fixtures/assembly.vyr`, or
   `test/fixtures/incomplete.vyr`).
5. Confirm:
   - Status bar shows language mode **Vyr**.
   - Line comments (`//`), nested block comments (`/* /* ... */ */`), and
     doc comments (`/** ... */`) highlight and toggle properly.
   - Standard VS Code colour themes render keywords, types, literals,
     escapes, definition parameters and assembly blocks clearly.
   - Bracket matching, auto-closing quotes/brackets and indentation behave
     as expected.

## Manual testing live diagnostics in VS Code (F5)

1. Build the language server from the repository root:
   ```bash
   dotnet build src/Vyr.LanguageServer/Vyr.LanguageServer.csproj -c Release
   ```
2. Open `extensions/vscode` in VS Code and run `npm ci` once if needed.
3. Press **F5** to launch **Run Vyr Extension** in a trusted Extension
   Development Host window (in untrusted workspaces, only TextMate highlighting
   is active).
4. Open a `.vyr` file with an error (e.g. `test/fixtures/incomplete.vyr`):
   verify compiler-generated diagnostics appear in the editor and Problems panel.
5. Fix the error without saving: verify the diagnostic clears automatically.
6. Check the **Vyr Language Server** output channel if startup issues occur.
   If the server DLL is absent or `dotnet` fails, a warning is shown and
   baseline TextMate highlighting remains active.

Settings:
- `vyr.compiler.path`: optional explicit path to `vyrc` or `Vyr.Cli.dll` (highest precedence; fails clearly if missing).
- `vyr.languageServer.dotnetPath`: path to the `dotnet` executable (default: `"dotnet"`).
- `vyr.languageServer.path`: optional explicit path to `Vyr.LanguageServer.dll`.

## Build integration and developer commands (C-017G)

Commands (Command Palette, disabled in untrusted workspaces):
- **Vyr: Build Project** (`vyr.buildProject`): runs `vyrc build --config <vyr.config.json>`, preserving the manifest's source list.
- **Vyr: Build Current File** (`vyr.buildCurrentFile`): runs `vyrc build <file.vyr>`.
- **Vyr: Emit LLVM IR** (`vyr.emitIr`): runs `vyrc emit-ir` for the active `.vyr` file or selected project.
- **Vyr: Toolchain Doctor** (`vyr.doctor`): runs `vyrc doctor [--config <vyr.config.json>]`.

Compiler discovery precedence:
1. Explicit `vyr.compiler.path` (errors clearly if missing; never silently falls back).
2. `vyrc` (or `vyrc.exe` on Windows) on `PATH`.
3. Repository development build (`src/Vyr.Cli/bin/{Release,Debug}/net10.0/vyrc.dll`) via `dotnet`.

Build diagnostics are published to the separate `Vyr Build` collection (via the
`$vyr` problem matcher for tasks and `parseCompilerDiagnostics` for commands),
so they never clobber live language server diagnostics. Unsaved `.vyr` /
`vyr.config.json` files trigger a prompt before invoking native builds.

Example `.vscode/tasks.json` for `Ctrl+Shift+B`:

```json
{
  "version": "2.0.0",
  "tasks": [
    {
      "label": "Build Vyr Project",
      "type": "vyr",
      "command": "buildProject",
      "configPath": "${workspaceFolder}/vyr.config.json",
      "group": {
        "kind": "build",
        "isDefault": true
      },
      "problemMatcher": ["$vyr"]
    }
  ]
}
```

## Grammar conventions and known limitations

- Uses standard TextMate scopes (`comment.*`, `string.*`, `constant.*`,
  `storage.*`, `keyword.*`, `support.type.*`, `entity.name.*`,
  `variable.*`, `invalid.illegal.*`) so built-in and third-party VS Code
  themes work without a custom Vyr theme.
- **Contextual keywords**: TextMate cannot perform full grammar or symbol
  resolution. Vyr's contextual keywords (`static`, `entry`, `panic`,
  `failable`, `voidable`, `section`, `alignment`, etc.) are highlighted
  inside definition lists `[...]`, `from` before quoted paths, aspect
  `before`/`after`/`replace` hooks and `asm` clauses, and left as ordinary
  identifiers elsewhere.
- **Mixed-mode assembly**: Raw assembly regions highlight Arm-style comments
  (`@`, `//`, nested `/* ... */`, line-leading `#`), literals, common
  registers, labels, directives and inline `${name}` substitutions.
  Standalone `function[asm]` bodies preserve `${...}` verbatim. Full
  instruction/operand validation remains the target assembler's job.
- **Semantic classification**: Distinguishing user-defined types, methods,
  properties, constants, parameters and locals outside declaration headers
  requires the compiler semantic model and is deferred to **C-017F** LSP
  semantic highlighting.
- **Single-line definition lists**: Regex-based declaration captures handle
  single-line `[...]` lists; multiline definition lists on declaration
  headers still receive full highlighting via `#definition-list` and
  `#keywords`.
- No publisher identity is configured and the extension is not published to
  the VS Code Marketplace.
