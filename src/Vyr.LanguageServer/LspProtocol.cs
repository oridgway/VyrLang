// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace Vyr.LanguageServer;

public sealed record LspPosition(
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("character")] int Character);

public sealed record LspRange(
    [property: JsonPropertyName("start")] LspPosition Start,
    [property: JsonPropertyName("end")] LspPosition End);

public sealed record LspLocation(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("range")] LspRange Range);

public sealed record LspDiagnosticRelatedInformation(
    [property: JsonPropertyName("location")] LspLocation Location,
    [property: JsonPropertyName("message")] string Message);

public sealed record LspDiagnostic(
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("severity")] int Severity,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("relatedInformation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<LspDiagnosticRelatedInformation>? RelatedInformation = null);

public sealed record PublishDiagnosticsParams(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("diagnostics")] IReadOnlyList<LspDiagnostic> Diagnostics);

public sealed record LogMessageParams(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("message")] string Message);

public sealed record LspWorkspaceFolder(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("name")] string? Name = null);

public sealed record InitializeParams(
    [property: JsonPropertyName("rootUri")] string? RootUri = null,
    [property: JsonPropertyName("rootPath")] string? RootPath = null,
    [property: JsonPropertyName("workspaceFolders")] IReadOnlyList<LspWorkspaceFolder>? WorkspaceFolders = null);

public sealed record TextDocumentSyncOptions(
    [property: JsonPropertyName("openClose")] bool OpenClose,
    [property: JsonPropertyName("change")] int Change,
    [property: JsonPropertyName("save")] SaveOptions Save);

public sealed record SaveOptions(
    [property: JsonPropertyName("includeText")] bool IncludeText);

public sealed record WorkspaceFoldersServerCapabilities(
    [property: JsonPropertyName("supported")] bool Supported,
    [property: JsonPropertyName("changeNotifications")] bool ChangeNotifications);

public sealed record WorkspaceServerCapabilities(
    [property: JsonPropertyName("workspaceFolders")] WorkspaceFoldersServerCapabilities WorkspaceFolders);

public sealed record CompletionOptions(
    [property: JsonPropertyName("triggerCharacters")] IReadOnlyList<string> TriggerCharacters,
    [property: JsonPropertyName("resolveProvider")] bool ResolveProvider = false);

public sealed record SignatureHelpOptions(
    [property: JsonPropertyName("triggerCharacters")] IReadOnlyList<string> TriggerCharacters);

public sealed record SemanticTokensLegend(
    [property: JsonPropertyName("tokenTypes")] IReadOnlyList<string> TokenTypes,
    [property: JsonPropertyName("tokenModifiers")] IReadOnlyList<string> TokenModifiers);

public sealed record SemanticTokensOptions(
    [property: JsonPropertyName("legend")] SemanticTokensLegend Legend,
    [property: JsonPropertyName("full")] bool Full);

public sealed record ServerCapabilities(
    [property: JsonPropertyName("textDocumentSync")] TextDocumentSyncOptions TextDocumentSync,
    [property: JsonPropertyName("positionEncoding")] string PositionEncoding,
    [property: JsonPropertyName("workspace")] WorkspaceServerCapabilities Workspace,
    [property: JsonPropertyName("completionProvider")] CompletionOptions CompletionProvider,
    [property: JsonPropertyName("signatureHelpProvider")] SignatureHelpOptions SignatureHelpProvider,
    [property: JsonPropertyName("definitionProvider")] bool DefinitionProvider,
    [property: JsonPropertyName("referencesProvider")] bool ReferencesProvider,
    [property: JsonPropertyName("hoverProvider")] bool HoverProvider,
    [property: JsonPropertyName("documentSymbolProvider")] bool DocumentSymbolProvider,
    [property: JsonPropertyName("semanticTokensProvider")] SemanticTokensOptions SemanticTokensProvider);

public sealed record ServerInfo(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string Version);

public sealed record InitializeResult(
    [property: JsonPropertyName("capabilities")] ServerCapabilities Capabilities,
    [property: JsonPropertyName("serverInfo")] ServerInfo ServerInfo);

public sealed record TextDocumentItem(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("languageId")] string LanguageId,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("text")] string Text);

public sealed record VersionedTextDocumentIdentifier(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("version")] int Version);

public sealed record TextDocumentIdentifier(
    [property: JsonPropertyName("uri")] string Uri);

public sealed record TextDocumentContentChangeEvent(
    [property: JsonPropertyName("text")] string Text);

public sealed record DidOpenTextDocumentParams(
    [property: JsonPropertyName("textDocument")] TextDocumentItem TextDocument);

public sealed record DidChangeTextDocumentParams(
    [property: JsonPropertyName("textDocument")] VersionedTextDocumentIdentifier TextDocument,
    [property: JsonPropertyName("contentChanges")] IReadOnlyList<TextDocumentContentChangeEvent> ContentChanges);

public sealed record DidSaveTextDocumentParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument,
    [property: JsonPropertyName("text")] string? Text = null);

public sealed record DidCloseTextDocumentParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument);

public sealed record FileEvent(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("type")] int Type);

public sealed record DidChangeWatchedFilesParams(
    [property: JsonPropertyName("changes")] IReadOnlyList<FileEvent> Changes);

public sealed record WorkspaceFoldersChangeEvent(
    [property: JsonPropertyName("added")] IReadOnlyList<LspWorkspaceFolder> Added,
    [property: JsonPropertyName("removed")] IReadOnlyList<LspWorkspaceFolder> Removed);

public sealed record DidChangeWorkspaceFoldersParams(
    [property: JsonPropertyName("event")] WorkspaceFoldersChangeEvent Event);

public sealed record CompletionContext(
    [property: JsonPropertyName("triggerKind")] int TriggerKind,
    [property: JsonPropertyName("triggerCharacter")] string? TriggerCharacter = null);

public sealed record CompletionParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument,
    [property: JsonPropertyName("position")] LspPosition Position,
    [property: JsonPropertyName("context")] CompletionContext? Context = null);

public sealed record SignatureHelpParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument,
    [property: JsonPropertyName("position")] LspPosition Position);

public sealed record MarkupContent(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("value")] string Value);

public sealed record CompletionItem(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("kind")] int Kind,
    [property: JsonPropertyName("detail"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Detail = null,
    [property: JsonPropertyName("documentation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    MarkupContent? Documentation = null,
    [property: JsonPropertyName("insertText"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? InsertText = null,
    [property: JsonPropertyName("sortText"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? SortText = null);

public sealed record CompletionList(
    [property: JsonPropertyName("isIncomplete")] bool IsIncomplete,
    [property: JsonPropertyName("items")] IReadOnlyList<CompletionItem> Items);

public sealed record ParameterInformation(
    [property: JsonPropertyName("label")] string Label);

public sealed record SignatureInformation(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("parameters")] IReadOnlyList<ParameterInformation> Parameters,
    [property: JsonPropertyName("documentation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    MarkupContent? Documentation = null);

public sealed record SignatureHelp(
    [property: JsonPropertyName("signatures")] IReadOnlyList<SignatureInformation> Signatures,
    [property: JsonPropertyName("activeSignature")] int ActiveSignature,
    [property: JsonPropertyName("activeParameter")] int ActiveParameter);

public sealed record TextDocumentPositionParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument,
    [property: JsonPropertyName("position")] LspPosition Position);

public sealed record ReferenceContext(
    [property: JsonPropertyName("includeDeclaration")] bool IncludeDeclaration);

public sealed record ReferenceParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument,
    [property: JsonPropertyName("position")] LspPosition Position,
    [property: JsonPropertyName("context")] ReferenceContext Context);

public sealed record DocumentSymbolParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument);

public sealed record SemanticTokensParams(
    [property: JsonPropertyName("textDocument")] TextDocumentIdentifier TextDocument);

public sealed record Hover(
    [property: JsonPropertyName("contents")] MarkupContent Contents,
    [property: JsonPropertyName("range"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    LspRange? Range = null);

public sealed record DocumentSymbol(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("detail"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Detail,
    [property: JsonPropertyName("kind")] int Kind,
    [property: JsonPropertyName("range")] LspRange Range,
    [property: JsonPropertyName("selectionRange")] LspRange SelectionRange,
    [property: JsonPropertyName("children"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<DocumentSymbol>? Children = null);

public sealed record SemanticTokens(
    [property: JsonPropertyName("data")] IReadOnlyList<int> Data);

public static class LspConstants
{
    public const int SymbolKindModule = 2;
    public const int SymbolKindClass = 5;
    public const int SymbolKindMethod = 6;
    public const int SymbolKindProperty = 7;
    public const int SymbolKindField = 8;
    public const int SymbolKindConstructor = 9;
    public const int SymbolKindEnum = 10;
    public const int SymbolKindInterface = 11;
    public const int SymbolKindVariable = 13;
    public const int SymbolKindConstant = 14;
    public const int SymbolKindStruct = 23;
    public const int SymbolKindEvent = 24;
    public const int CompletionKindMethod = 2;
    public const int CompletionKindFunction = 3;
    public const int CompletionKindConstructor = 4;
    public const int CompletionKindField = 5;
    public const int CompletionKindVariable = 6;
    public const int CompletionKindClass = 7;
    public const int CompletionKindInterface = 8;
    public const int CompletionKindModule = 9;
    public const int CompletionKindProperty = 10;
    public const int CompletionKindEnum = 13;
    public const int CompletionKindKeyword = 14;
    public const int CompletionKindFile = 17;
    public const int CompletionKindConstant = 21;
    public const int CompletionKindStruct = 22;
    public const int CompletionKindEvent = 23;
    public const int CompletionKindTypeParameter = 25;
    public const int TextDocumentSyncFull = 1;
    public const int DiagnosticSeverityError = 1;
    public const int DiagnosticSeverityWarning = 2;
    public const int DiagnosticSeverityInformation = 3;
    public const int MessageTypeError = 1;
    public const int MessageTypeWarning = 2;
    public const int MessageTypeInfo = 3;
    public const int FileChangeCreated = 1;
    public const int FileChangeChanged = 2;
    public const int FileChangeDeleted = 3;
    public const int ErrorServerNotInitialized = -32002;
    public const int ErrorInvalidParams = -32602;
    public const int ErrorInternalError = -32603;
    public const int ErrorRequestCancelled = -32800;
}
