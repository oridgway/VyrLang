# Vyr Language Server (C-017D)

`src/Vyr.LanguageServer/` implements the Language Server Protocol (LSP) over
standard input/output using `Content-Length` framed JSON-RPC 2.0 (`System.Text.Json`,
zero external NuGet dependencies beyond `Vyr.Compiler`). All diagnostic logs go
to `stderr` and never contaminate the protocol stream.

## Capabilities advertised in C-017D

- `positionEncoding`: `"utf-16"` (exact 1:1 match with `SourceText.GetLinePosition`).
- `textDocumentSync`: open/close, full-document change (`1`), save with text.
- `workspace.workspaceFolders`: supported with change notifications.
- Server-to-client `textDocument/publishDiagnostics`.

Autocomplete, signature help, hover, navigation, find references and semantic
highlighting are intentionally **not** advertised until **C-017E/F**.

## Architecture

| File | Responsibility |
|---|---|
| `Program.cs` | Stdio entry point, `stderr` logging, LSP exit code propagation |
| `JsonRpcTransport.cs` | Serialized `Content-Length` framed JSON-RPC 2.0 transport |
| `LspProtocol.cs` | Typed LSP request/notification/capability records |
| `DocumentPositionConverter.cs` | `file://` URI ↔ canonical path and zero-based UTF-16 range conversion (origin `(0,0)–(0,0)` fallback for spanless diagnostics) |
| `ProjectDiscoveryService.cs` | Discovers `vyr.config.json` manifests, tracks workspace folders and maps files to isolated `CompilerWorkspace` projects |
| `DiagnosticPublisher.cs` | Tracks diagnostics per `(projectId, canonicalPath)` and merges per URI so independent projects never clobber one another |
| `LanguageServer.cs` | Lifecycle, document sync, watched-file handling, per-project debounced scheduling (`150ms`), cancellation and stale snapshot suppression |

## Project association policy

1. On `initialize` (and `workspace/didChangeWorkspaceFolders`), workspace
   folders are scanned for `vyr.config.json` manifests (ignoring `.git`,
   `node_modules`, `bin`, `obj`, `build`, `out`, `TestResults`).
2. Each valid manifest is loaded via `ProjectConfiguration.Load` into an
   isolated `CompilerWorkspace` project, preserving target, floating-point and
   firmware-specific (`OutputKind.Firmware`) semantic checks. Invalid manifests
   publish a `VYR1001` diagnostic against the manifest URI without crashing.
3. `.vyr` files that do not participate in any configured project's compilation
   graph are registered as isolated check-only standalone projects. When a file
   later joins a configured project (via config reload or import discovery), its
   standalone project is removed to avoid duplicate/conflicting diagnostics.
4. Closing a document calls `CompilerWorkspace.CloseDocument`. Standalone
   projects are removed and their diagnostics cleared; configured projects are
   reanalysed against disk contents.

## Analysis scheduling and diagnostics

- Edits are debounced per project (`150ms`); opening, saving, closing and
  watched-file changes trigger immediate analysis.
- Each new run cancels any in-flight `CancellationTokenSource` for that project
  and discards results where `CompilerWorkspace.IsCurrent(snapshot)` is false.
- Analysis runs strictly through `CompilerWorkspace.AnalyzeProjectAsync` and
  never invokes lowering, LLVM emission, native compilation or external tools.
- Diagnostics lacking a valid `SourceLocation` fall back to `(0,0)–(0,0)`.
  `DriverDiagnostic` 1-based line/column values (such as JSON parse errors in
  `vyr.config.json`) are converted to zero-based LSP coordinates.

## Known limitations

- Full-document synchronization is used initially (`TextDocumentSyncKind.Full`).
- `$/cancelRequest` is accepted as a no-op until long-running pull requests
  (completion/references/etc.) are introduced in C-017E/F.
- Development launches use `dotnet src/Vyr.LanguageServer/bin/Release/net10.0/Vyr.LanguageServer.dll`;
  self-contained distribution and VSIX packaging remain assigned to **C-017H**.
