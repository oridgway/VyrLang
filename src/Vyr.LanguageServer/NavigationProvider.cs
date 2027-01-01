// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;

namespace Vyr.LanguageServer;

/// <summary>
/// Provides go-to-definition, find-references, hover, hierarchical document
/// symbols and full UTF-16 delta-encoded semantic tokens backed directly by
/// the compiler's <see cref="SemanticModel"/>.
/// </summary>
public static class NavigationProvider
{
    public static readonly string[] TokenTypes =
    [
        "class",       // 0
        "interface",   // 1
        "struct",      // 2
        "enum",        // 3
        "type",        // 4
        "method",      // 5
        "function",    // 6
        "property",    // 7
        "variable",    // 8
        "parameter",   // 9
        "event",       // 10
        "namespace",   // 11
    ];

    public static readonly string[] TokenModifiers =
    [
        "declaration", // bit 0 (1)
        "readonly",    // bit 1 (2)
        "static",      // bit 2 (4)
    ];

    public static readonly SemanticTokensLegend Legend = new(TokenTypes, TokenModifiers);

    public static LspLocation? GetDefinition(AnalysisSnapshot snapshot, string canonicalPath, int offset)
    {
        var symbol = snapshot.Semantics.Model?.GetSymbolAt(canonicalPath, offset);
        if (symbol is null)
            return null;
        var loc = symbol.SelectionLocation ?? symbol.DeclarationLocation;
        if (loc is not { } target || string.IsNullOrWhiteSpace(target.Source.Path))
            return null;
        return new LspLocation(DocumentPositionConverter.PathToUri(target.Source.Path), DocumentPositionConverter.ToRange(target));
    }

    public static IReadOnlyList<LspLocation> GetReferences(
        AnalysisSnapshot snapshot,
        string canonicalPath,
        int offset,
        bool includeDeclaration)
    {
        var model = snapshot.Semantics.Model;
        var symbol = model?.GetSymbolAt(canonicalPath, offset);
        if (model is null || symbol is null)
            return [];

        var seen = new HashSet<(string Uri, int Line, int Char, int EndLine, int EndChar)>();
        var result = new List<LspLocation>();
        foreach (var loc in model.GetReferences(symbol, includeDeclaration))
        {
            if (string.IsNullOrWhiteSpace(loc.Source.Path))
                continue;
            string uri = DocumentPositionConverter.PathToUri(loc.Source.Path);
            var range = DocumentPositionConverter.ToRange(loc);
            if (seen.Add((uri, range.Start.Line, range.Start.Character, range.End.Line, range.End.Character)))
                result.Add(new LspLocation(uri, range));
        }
        return result;
    }

    public static Hover? GetHover(AnalysisSnapshot snapshot, string canonicalPath, int offset)
    {
        var model = snapshot.Semantics.Model;
        if (model is null)
            return null;

        // Pick the narrowest occurrence under the cursor so hover range highlights the usage span.
        SymbolOccurrence? best = null;
        foreach (var occ in model.GetOccurrencesInFile(canonicalPath))
        {
            if (offset < occ.Location.Span.Start || offset > occ.Location.Span.End)
                continue;
            if (best is null || occ.Location.Span.Length <= best.Location.Span.Length)
                best = occ;
        }
        if (best is null)
            return null;

        var symbol = best.Symbol;
        string header = FormatHoverHeader(symbol);
        var sb = new System.Text.StringBuilder();
        sb.Append("```vyr\n").Append(header).Append("\n```");
        if (symbol.Documentation is { Length: > 0 } doc)
            sb.Append("\n\n").Append(doc);

        return new Hover(new MarkupContent("markdown", sb.ToString()), DocumentPositionConverter.ToRange(best.Location));
    }

    public static IReadOnlyList<DocumentSymbol> GetDocumentSymbols(AnalysisSnapshot snapshot, string canonicalPath)
    {
        var model = snapshot.Semantics.Model;
        if (model is null)
            return [];

        var fileSymbols = model.GetDocumentSymbols(canonicalPath)
            .Where(s => s.DeclarationLocation is not null && s.Kind is not (SemanticSymbolKind.Parameter or SemanticSymbolKind.Variable))
            .ToList();

        var childrenByOwner = new Dictionary<object, List<SemanticSymbolInfo>>(ReferenceEqualityComparer.Instance);
        var roots = new List<SemanticSymbolInfo>();

        foreach (var sym in fileSymbols)
        {
            if (sym.ContainingTypeIdentity is { } owner)
            {
                if (!childrenByOwner.TryGetValue(owner, out var list))
                    childrenByOwner[owner] = list = [];
                list.Add(sym);
            }
            else
            {
                roots.Add(sym);
            }
        }

        DocumentSymbol ToDocSymbol(SemanticSymbolInfo sym)
        {
            var declLoc = sym.DeclarationLocation!.Value;
            var selLoc = sym.SelectionLocation ?? declLoc;
            var range = DocumentPositionConverter.ToRange(declLoc);
            var selRange = DocumentPositionConverter.ToRange(selLoc);
            List<DocumentSymbol>? children = null;
            if (childrenByOwner.TryGetValue(sym.Identity, out var rawChildren))
            {
                children = [.. rawChildren
                    .OrderBy(c => c.DeclarationLocation!.Value.Span.Start)
                    .Select(ToDocSymbol)];
            }
            return new DocumentSymbol(
                Name: sym.Name,
                Detail: sym.TypeName,
                Kind: MapSymbolKind(sym.Kind),
                Range: range,
                SelectionRange: selRange,
                Children: children);
        }

        return [.. roots
            .OrderBy(r => r.DeclarationLocation!.Value.Span.Start)
            .Select(ToDocSymbol)];
    }

    public static SemanticTokens GetSemanticTokensFull(AnalysisSnapshot snapshot, string canonicalPath)
    {
        var model = snapshot.Semantics.Model;
        if (model is null)
            return new SemanticTokens([]);

        var candidates = model.GetOccurrencesInFile(canonicalPath)
            .Select(o =>
            {
                var start = o.Location.Start;
                var end = o.Location.End;
                int length = end.Line == start.Line ? end.Column - start.Column : 0;
                return (
                    Line: start.Line,
                    Column: start.Column,
                    Length: length,
                    TypeIndex: MapSemanticTokenType(o.Symbol.Kind),
                    Modifiers: MapSemanticTokenModifiers(o.Symbol, o.IsDeclaration));
            })
            .Where(t => t.Length > 0 && t.TypeIndex >= 0)
            .OrderBy(t => t.Line)
            .ThenBy(t => t.Column)
            .ThenBy(t => t.Length)
            .ToList();

        // Sort and keep narrowest non-overlapping tokens so a declaration span never swallows inner type tokens.
        var accepted = new List<(int Line, int Column, int Length, int TypeIndex, int Modifiers)>();
        foreach (var tok in candidates.OrderBy(t => t.Length).ThenBy(t => t.Line).ThenBy(t => t.Column))
        {
            bool overlaps = accepted.Any(a => a.Line == tok.Line && tok.Column < a.Column + a.Length && a.Column < tok.Column + tok.Length);
            if (!overlaps)
                accepted.Add(tok);
        }
        accepted.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));

        var data = new List<int>(accepted.Count * 5);
        int prevLine = 0;
        int prevCol = 0;
        foreach (var tok in accepted)
        {
            int deltaLine = tok.Line - prevLine;
            int deltaCol = deltaLine == 0 ? tok.Column - prevCol : tok.Column;
            data.Add(deltaLine);
            data.Add(deltaCol);
            data.Add(tok.Length);
            data.Add(tok.TypeIndex);
            data.Add(tok.Modifiers);

            prevLine = tok.Line;
            prevCol = tok.Column;
        }

        return new SemanticTokens(data);
    }

    private static string FormatHoverHeader(SemanticSymbolInfo symbol)
    {
        var parts = new List<string>();
        if (symbol.Accessibility is { Length: > 0 } access)
            parts.Add(access);
        if (symbol.IsStatic && symbol.Kind is SemanticSymbolKind.Method or SemanticSymbolKind.Field or SemanticSymbolKind.Property or SemanticSymbolKind.Signal)
            parts.Add("static");
        if (symbol.IsVolatile)
            parts.Add("volatile");
        if (symbol.IsReadonly && symbol.Kind == SemanticSymbolKind.Field)
            parts.Add("readonly");

        if (symbol.Signature is { } sig)
        {
            var flags = new List<string>();
            if (sig.IsVoidable)
                flags.Add("voidable");
            if (sig.FailureTypeName is { } fail)
                flags.Add($"failable: {fail}");
            string flagText = flags.Count > 0 ? $"[{string.Join(", ", flags)}]" : "";
            string parameters = string.Join(", ", sig.Parameters.Select(p => $"{p.Name}: {p.TypeName}"));
            string kind = symbol.Kind == SemanticSymbolKind.Constructor ? "constructor" : "function";
            parts.Add($"{kind}{flagText} {symbol.Name}({parameters}): {sig.ReturnTypeName}");
            return string.Join(" ", parts);
        }

        string keyword = symbol.Kind switch
        {
            SemanticSymbolKind.Class => "class",
            SemanticSymbolKind.Interface => "interface",
            SemanticSymbolKind.Allocator => "allocator",
            SemanticSymbolKind.Type => "type",
            SemanticSymbolKind.Layout => "layout",
            SemanticSymbolKind.Enum => "enum",
            SemanticSymbolKind.Error => "enum[error]",
            SemanticSymbolKind.Aspect => "aspect",
            SemanticSymbolKind.Property => "property",
            SemanticSymbolKind.Signal => "signal",
            SemanticSymbolKind.Constant => "const",
            SemanticSymbolKind.Parameter => "param",
            _ => "var",
        };
        parts.Add(keyword);
        parts.Add(symbol.TypeName is { Length: > 0 } t ? $"{symbol.Name}: {t}" : symbol.Name);
        return string.Join(" ", parts);
    }

    private static int MapSymbolKind(SemanticSymbolKind kind) => kind switch
    {
        SemanticSymbolKind.Class => LspConstants.SymbolKindClass,
        SemanticSymbolKind.Interface => LspConstants.SymbolKindInterface,
        SemanticSymbolKind.Allocator => LspConstants.SymbolKindClass,
        SemanticSymbolKind.Type => LspConstants.SymbolKindStruct,
        SemanticSymbolKind.Layout => LspConstants.SymbolKindStruct,
        SemanticSymbolKind.Enum => LspConstants.SymbolKindEnum,
        SemanticSymbolKind.Error => LspConstants.SymbolKindEnum,
        SemanticSymbolKind.Aspect => LspConstants.SymbolKindModule,
        SemanticSymbolKind.Method => LspConstants.SymbolKindMethod,
        SemanticSymbolKind.Constructor => LspConstants.SymbolKindConstructor,
        SemanticSymbolKind.Property => LspConstants.SymbolKindProperty,
        SemanticSymbolKind.Field => LspConstants.SymbolKindField,
        SemanticSymbolKind.Signal => LspConstants.SymbolKindEvent,
        SemanticSymbolKind.Constant => LspConstants.SymbolKindConstant,
        _ => LspConstants.SymbolKindVariable,
    };

    private static int MapSemanticTokenType(SemanticSymbolKind kind) => kind switch
    {
        SemanticSymbolKind.Class or SemanticSymbolKind.Allocator => 0,
        SemanticSymbolKind.Interface => 1,
        SemanticSymbolKind.Type or SemanticSymbolKind.Layout => 2,
        SemanticSymbolKind.Enum or SemanticSymbolKind.Error => 3,
        SemanticSymbolKind.Aspect => 11,
        SemanticSymbolKind.Method or SemanticSymbolKind.Constructor => 5,
        SemanticSymbolKind.Property => 7,
        SemanticSymbolKind.Field or SemanticSymbolKind.Variable or SemanticSymbolKind.Constant => 8,
        SemanticSymbolKind.Parameter => 9,
        SemanticSymbolKind.Signal => 10,
        _ => -1,
    };

    private static int MapSemanticTokenModifiers(SemanticSymbolInfo symbol, bool isDeclaration)
    {
        int mask = 0;
        if (isDeclaration)
            mask |= 1; // declaration
        if (symbol.Kind == SemanticSymbolKind.Constant || symbol.IsReadonly)
            mask |= 2; // readonly
        if (symbol.IsStatic)
            mask |= 4; // static
        return mask;
    }
}
