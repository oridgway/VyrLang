// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;

namespace Vyr.LanguageServer;

/// <summary>
/// Converts between LSP <c>file://</c> URIs, canonical compiler paths and
/// zero-based UTF-16 <see cref="SourceLocation"/> ranges.
/// </summary>
public static class DocumentPositionConverter
{
    public static readonly LspRange OriginRange = new(new(0, 0), new(0, 0));

    public static string? UriToPath(string? uriText)
    {
        if (string.IsNullOrWhiteSpace(uriText))
            return null;
        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri))
            return null;
        if (!uri.IsFile)
            return null;
        string localPath = uri.LocalPath;
        return localPath.EndsWith(".vyr", StringComparison.Ordinal)
            ? OverlaySourceProvider.NormalizeKey(localPath)
            : Path.GetFullPath(localPath);
    }

    public static string PathToUri(string canonicalPath)
    {
        string full = Path.GetFullPath(canonicalPath);
        return new Uri(full).AbsoluteUri;
    }

    /// <summary>
    /// Converts a compiler <see cref="SourceLocation"/> to an LSP UTF-16 range.
    /// Falls back to <see cref="OriginRange"/> when no valid source span exists.
    /// </summary>
    public static LspRange ToRange(SourceLocation? location)
    {
        if (location is not { } loc)
            return OriginRange;
        var start = loc.Start;
        var end = loc.End;
        return new(new(start.Line, start.Column), new(end.Line, end.Column));
    }

    /// <summary>
    /// Converts a 1-based <see cref="DriverDiagnostic"/> line/column (when present)
    /// into a zero-based LSP UTF-16 range. Falls back to <see cref="OriginRange"/>.
    /// </summary>
    public static LspRange ToRange(DriverDiagnostic diagnostic)
    {
        if (diagnostic.Line is not { } line || line < 1)
            return OriginRange;
        int zeroLine = line - 1;
        int zeroCol = diagnostic.Column is { } col && col >= 1 ? col - 1 : 0;
        return new(new(zeroLine, zeroCol), new(zeroLine, zeroCol));
    }

    public static int ToLspSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => LspConstants.DiagnosticSeverityError,
        DiagnosticSeverity.Warning => LspConstants.DiagnosticSeverityWarning,
        _ => LspConstants.DiagnosticSeverityInformation,
    };

    public static LspDiagnostic ToLspDiagnostic(SourceDiagnostic diagnostic) =>
        new(
            Range: ToRange(diagnostic.Location),
            Severity: ToLspSeverity(diagnostic.Severity),
            Code: diagnostic.Code,
            Source: "vyr",
            Message: diagnostic.Message);

    public static LspDiagnostic ToLspDiagnostic(DriverDiagnostic diagnostic) =>
        new(
            Range: ToRange(diagnostic),
            Severity: ToLspSeverity(diagnostic.Severity),
            Code: diagnostic.Code,
            Source: "vyr",
            Message: diagnostic.Detail is { Length: > 0 } detail
                ? $"{diagnostic.Message} ({detail})"
                : diagnostic.Message);
}
