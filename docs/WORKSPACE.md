# Compiler Workspace Infrastructure (C-017A)

This document records the accepted C-017 architectural decisions and the
compiler-side workspace infrastructure introduced in **C-017A**. The compiler
library (`Vyr.Compiler`) remains completely independent of VS Code, LSP and
JSON-RPC.

## Accepted C-017 architectural decisions

| Decision | Accepted direction |
|---|---|
| C-017.01 — B | TypeScript VS Code extension communicating with a C# language server through LSP, reusing `Vyr.Compiler`. |
| C-017.02 — B | Keep the VS Code extension and language server in the VyrLang repository. |
| C-017.03 — A | JSON-RPC communication over standard input/output. |
| C-017.04 — A | Reanalyse participating projects using versioned snapshots, debouncing and cancellation; defer full incremental compilation until justified. |
| C-017.05 — B | Extend the existing semantic binder for partial semantic recovery from recoverable syntax (C-017B). Invalid compilations never reach code generation. |
| C-017.06 — B | Reusable source provider prioritising unsaved editor snapshots with disk fallback, preserving module resolution semantics. |
| C-017.07 — B | Support configured `vyr.config.json` projects and standalone `.vyr` files as isolated project contexts. |
| C-017.08 — C | TextMate grammar for baseline syntax highlighting supplemented by LSP semantic highlighting. |
| C-017.09 — B | Bundle a self-contained Linux x64 language server with the extension (local VSIX). LLVM remains an external build dependency. |

## Source provider and multi-snapshot discovery

- [`ISourceProvider`](../src/Vyr.Compiler/Source/SourceProvider.cs) loads
  `SourceText` by canonical path.
- `FileSystemSourceProvider.Instance` provides the default disk-backed behavior.
- `OverlaySourceProvider` holds an immutable point-in-time
  `ImmutableDictionary<string, SourceText>` keyed by canonical path, taking
  precedence over its fallback provider (default `FileSystemSourceProvider`).
- `OverlaySourceProvider.NormalizeKey(path)` matches
  `ModulePathResolver.ResolveSource` for existing files and falls back to
  `Path.GetFullPath(path)` for unsaved virtual paths.
- [`ModuleGraph.Discover`](../src/Vyr.Compiler/Modules/ModuleGraph.cs) now
  accepts an `ISourceProvider` so multiple unsaved root and imported modules
  can participate in one analysis while preserving exact canonical identity,
  symlink containment, case sensitivity and self-import rejection.
  Cancellation is checked before each source, dequeue and import iteration.

## Analysis-only entry points

[`CompilationDriver`](../src/Vyr.Compiler/CompilationDriver.cs) provides:

- `AnalyzeProjectAsync(ISourceProvider? sourceProvider = null, CancellationToken cancellationToken = default)`
- `AnalyzeSourceAsync(SourceText source, ISourceProvider? sourceProvider = null, CancellationToken cancellationToken = default)`

Both run module discovery and `SemanticAnalysis.Bind` **without** invoking
lowering, LLVM emission or any external toolchain, while preserving target,
floating-point and firmware-specific `executable` checks
(`configuration.Output == OutputKind.Firmware`). Existing CLI and native build
entry points are unchanged.

## Isolated workspace and versioned snapshots

[`CompilerWorkspace`](../src/Vyr.Compiler/Workspace/CompilerWorkspace.cs)
manages:

- Open/unsaved document snapshots (`OpenOrUpdateDocument`, `CloseDocument`,
  `CreateSourceSnapshot`).
- Isolated project contexts via `AddProjectFromConfiguration` (reusing
  `ProjectConfiguration.Load`), `AddProject`, `AddStandaloneDocument`,
  `RemoveProject` and `GetProjects`.
- Coherent, versioned analysis via `AnalyzeProjectAsync(projectId, cancellationToken)`
  returning an immutable `AnalysisSnapshot(ProjectId, Version, Graph, Semantics, Configuration)`.
- Supersession checks via `IsCurrent(snapshot)` so future language server
  consumers can discard stale or cancelled results cleanly.

## C-017B — Partial semantic recovery and symbol query APIs

### Partial semantic recovery

- Removed the blanket `HasSyntaxErrors` module skips in `Binder.Bind()` and
  `Binder.BindImports()`, preserving unaffected declarations, imports, class
  members, method signatures and local scopes when a module contains
  recoverable syntax errors.
- Guarded missing/empty declaration and import names (`IsMissing` / empty
  text) so malformed input does not crash or poison symbol tables.
- Added targeted recovery for incomplete member access (`receiver.`): binds
  and records the receiver expression's type and returns `BoundError` without
  emitting noisy secondary errors.
- Invalid compilations remain strictly barred from lowering and code
  generation (`SemanticLowering.Lower` rejects invalid results).

### Semantic query model (`SemanticModel`)

[`SemanticModel`](../src/Vyr.Compiler/Semantics/SemanticModel.cs) is attached
to `SemanticResult.Model` and recorded directly during the existing
`SemanticAnalysis.Bind` pass (no separate IntelliSense parser or binder):

- `AllSymbols`: all recorded declarations across the module graph.
- `GetSymbolAt(canonicalPath, offset)`: narrowest resolved declaration or
  usage at a UTF-16 offset.
- `GetTypeAt(canonicalPath, offset)`: narrowest resolved expression or
  receiver type at a UTF-16 offset.
- `GetDocumentSymbols(canonicalPath)`: declarations in a file for outlines.
- `GetAccessibleSymbols(canonicalPath, offset)`: lexical scope symbols
  (module declarations, imports, parameters, locals, local constants).
- `GetMembers(type, contextPath?, contextOffset?)`: accessible members
  respecting `public` / `protected` / `private` visibility relative to the
  enclosing type.
- `GetSignature(symbol)`: callable return type, parameters, static/voidable
  and failable metadata.
- `GetReferences(symbol)`: canonical declaration and reference locations
  across imports and aliases.
- `GetDocumentation(symbol)`: leading `/** ... */` documentation comments
  (`TriviaKind.DocumentationComment`).

### C-017A follow-ups

- `SemanticAnalysis.Bind` now accepts a `CancellationToken` and checks
  cancellation at module, class, method and statement boundaries.
- `CompilerWorkspace` uses a monotonic `_nextVersion` counter so removing and
  recreating a project with the same project ID never allows a stale
  `AnalysisSnapshot` to report `IsCurrent == true`.

## Known limitations (deferred to later C-017 phases)

- VS Code extension, TextMate grammar, LSP/JSON-RPC, hover formatting,
  completion ranking and navigation UI are deferred to **C-017C–H**.
- Unsaved imported modules that do not yet exist on disk are intentionally not
  matched by `ModulePathResolver`, preserving existing disk-backed import
  containment guarantees.
- Instance-level property/signal/constructor signature metadata and deep
  expression-local recovery inside severely malformed statements can be
  expanded as needed during **C-017E/F**.
