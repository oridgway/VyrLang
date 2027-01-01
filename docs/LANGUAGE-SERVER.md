# Vyr Language Server (C-017D)

`src/Vyr.LanguageServer/` implements the Language Server Protocol (LSP) over
standard input/output using `Content-Length` framed JSON-RPC 2.0 (`System.Text.Json`,
zero external NuGet dependencies beyond `Vyr.Compiler`). All diagnostic logs go
to `stderr` and never contaminate the protocol stream.

## Capabilities advertised in C-017F

- `positionEncoding`: `"utf-16"` (exact 1:1 match with `SourceText.GetLinePosition`).
- `textDocumentSync`: open/close, full-document change (`1`), save with text.
- `workspace.workspaceFolders`: supported with change notifications.
- `completionProvider`: trigger characters `.`, `[`, `"`, `/`, `:`.
- `signatureHelpProvider`: trigger characters `(`, `,`.
- `definitionProvider`: `true`.
- `referencesProvider`: `true`.
- `hoverProvider`: `true`.
- `documentSymbolProvider`: `true`.
- `semanticTokensProvider`: full UTF-16 delta-encoded tokens with legend
  `class`, `interface`, `struct`, `enum`, `type`, `method`, `function`,
  `property`, `variable`, `parameter`, `event`, `namespace` and modifiers
  `declaration`, `readonly`, `static`.
- Server-to-client `textDocument/publishDiagnostics`.

## Navigation, hover and semantic highlighting (C-017F)

- **Go to definition (`textDocument/definition`)**: resolves symbols using
  canonical identity across participating modules and import aliases, returning
  the exact identifier `SelectionLocation` (falling back to
  `DeclarationLocation` only when no identifier span is available).
- **Find references (`textDocument/references`)**: follows canonical symbol
  identity across imports/aliases, deduplicates locations, distinguishes
  shadowed symbols and same-named nominal types, and honours
  `context.includeDeclaration`.
- **Hover (`textDocument/hover`)**: formats kind, accessibility, `static`,
  type or callable signature (`voidable`/`failable`) in a `vyr` Markdown fence
  plus leading `/** ... */` doc comments; returns `null` for unresolved positions.
- **Document outline (`textDocument/documentSymbol`)**: returns hierarchical
  `DocumentSymbol` trees with accurate declaration `range` and identifier
  `selectionRange`.
- **Semantic highlighting (`textDocument/semanticTokens/full`)**: supplements
  the TextMate grammar with compiler-derived, strictly ordered, non-overlapping
  UTF-16 delta-encoded tokens.
- **Infrastructure follow-ups resolved**:
  - **C-017B**: `SemanticModelBuilder` defers occurrence resolution to
    `Build()` so forward references recorded before declaration registration
    resolve through position-based queries.
  - **C-017E**: `SemanticModel.GetMembers` / `GetMembersByIdentity` enforce
    instance-scoped `private`/`protected` access (`isDirectInstanceReceiver`
    for `this`/`super`, excluded for static contexts and other instances);
    `GetOrAnalyzeSnapshotAsync` loops until `_workspace.IsCurrent(snapshot)`;
    `CompilerWorkspace.InvalidateProject` invalidates cached analysis on
    disk-backed `.vyr` changes; `DiagnosticPublisher` serializes async
    delivery behind a `SemaphoreSlim` so stale results can never reorder after
    newer ones.

## IntelliSense and signature help (C-017E)

- **Snapshot management**: `LanguageServer` caches the latest
  `AnalysisSnapshot` per project and reuses it whenever
  `CompilerWorkspace.IsCurrent(cached)` holds; otherwise it runs fresh
  non-blocking analysis with `$/cancelRequest` support.
- **Multi-project selection policy**: when a document participates in more
  than one project, configured projects take precedence over standalone
  projects, with ties broken lexicographically (`StringComparer.Ordinal`).
- **Canonical member identity (C-017B follow-up)**: `SemanticModel.GetMembers`
  and `GetMembersByIdentity` key members by canonical `ClassSymbol` /
  `NominalTypeSymbol` reference identity, walk inheritance (`Base` and
  `DirectInterfaces`), enforce `public`/`protected`/`private` visibility using
  canonical enclosing type identity, and support static-vs-instance filtering.
- **C-017D follow-ups**:
  - `didSave` preserves client-supplied document versions without inventing
    synthetic versions.
  - `DiagnosticPublisher` rejects out-of-order stale snapshot publications
    (`version < lastPublishedVersion`).
  - `CompilerWorkspace` tracks discovered participating paths per project and
    only invalidates projects that include the changed document (or whose
    participants have not yet been discovered).
- **Completion contexts**: import paths & source roots, import exported symbol
  lists, member access (static qualifiers, instance receivers, array/slice/string
  intrinsics), definition modifier lists (`[...]`), type annotations, and
  general lexical scope (preserving import aliases).
- **Signature help**: static/instance/interface methods and constructors with
  parameter names/types, return type, `voidable`/`failable` flags, leading
  `/** ... */` doc comments, and active parameter tracking across nested and
  incomplete calls.

## Qualification and performance (C-017H)

Measured on Linux x64 (Node v22.22.2, .NET 10.0.115):

| Metric | Observed |
|---|---|
| Cold startup (`server/linux-x64/Vyr.LanguageServer`, self-contained) | **64.5 ms** |
| Initial analysis (11-module project) | **79 ms** |
| Edit re-analysis | **3 ms** |
| Completion latency | **6 ms** |
| Signature-help latency | **1 ms** |
| Semantic tokens generation (`full`) | **6 ms** |
| Process working set (test host incl. compiler + xUnit) | **78 MB** |

Additional integration fixes verified in C-017H:
- Import completion rejects `..`/`.` traversal and symlinks resolving outside the configured source root.
- Ordinary completion is suppressed inside line comments, nested block comments and string literals.
- Hover ranges highlight the exact **usage** span under the cursor rather than the declaration span elsewhere.
- `DiagnosticPublisher` serializes `ClearProjectAsync` and `ReplaceConfigurationDiagnosticAsync` through the same `SemaphoreSlim` as `ReplaceProjectDiagnosticsAsync`.

## C-017 follow-up — Aggregate fields, binding unwrapping and assignment tokens

- **Composite field registration**: `Binder.RecordNominalMembers` registers
  `CompositeField` declarations for `type` and `layout` definitions with
  exact identifier `SelectionLocation`, leading doc comments, `IsReadonly` and
  `IsVolatile` metadata, keyed by canonical `NominalTypeSymbol` identity.
- **Aggregate field references**: `BindStoredField`, `BindOffsetOf` and
  `BindCompositeLiteral` record field references at their exact identifier
  spans so reads, writes, nested accesses, hover, Go to Definition, Find
  References and semantic tokens all resolve accurately.
- **Binding unwrapping**: `SemanticModel.GetMembers` unwraps
  `PrimitiveKind.Binding` (`writable T` and `view T`) to `T`'s canonical
  nominal identity so member completion works seamlessly on bindings, ordinary
  types, layouts, nested accesses, partial names and incomplete `x.` sites.
- **Local assignments & declaration spans**: `Binder` records the LHS
  `VariableSymbol` reference on local slot assignments (`index = index + 1`)
  and passes exact identifier `SelectionLocation` spans for local `var` and
  `const` declarations (`DeclareLocal`).
- **Modifier presentation**: `NavigationProvider` renders `volatile` and
  `readonly` in hover headers and sets the LSP `readonly` semantic token
  modifier on readonly fields.

## Distribution and packaging

- Self-contained Linux x64 binary: `dotnet publish src/Vyr.LanguageServer/Vyr.LanguageServer.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o extensions/vscode/server/linux-x64`
- Local VSIX package: `cd extensions/vscode && npm run package:linux-x64`
- Output: `extensions/vscode/vyr-vscode-0.0.1-linux-x64.vsix` (32.18 MB, 333 files, stripped x86-64 ELF `-rwxr-xr-x`).
- System requirements: standard Linux x64 glibc (`libstdc++`/ICU/OpenSSL standard desktop libs); **no** separate .NET runtime, SDK or LLVM required for editor functionality.

## Known limitations

- Full-document synchronization (`TextDocumentSyncKind.Full`).
- Linux x64 VSIX packaging only; other host platforms are out of scope for C-017.
- Interactive VS Code UI acceptance (Extension Host & installed VSIX) remains pending user verification in a graphical environment.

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
