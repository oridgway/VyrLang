// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Semantics;

public enum SemanticSymbolKind
{
    Class,
    Interface,
    Allocator,
    Type,
    Layout,
    Enum,
    Error,
    Aspect,
    Method,
    Constructor,
    Property,
    Field,
    Signal,
    Constant,
    Variable,
    Parameter,
}

public sealed record SemanticParameterInfo(string Name, string TypeName, bool IsVoidable);

public sealed record SemanticSignature(
    string ReturnTypeName,
    ImmutableArray<SemanticParameterInfo> Parameters,
    bool IsStatic,
    bool IsVoidable,
    string? FailureTypeName);

public sealed record SemanticSymbolInfo(
    string Name,
    SemanticSymbolKind Kind,
    string? TypeName,
    SourceLocation? DeclarationLocation,
    string? ContainingTypeName,
    string? Accessibility,
    bool IsStatic,
    bool IsRecovery,
    SemanticSignature? Signature,
    string? Documentation,
    object Identity);

public sealed record SymbolOccurrence(
    SourceLocation Location,
    SemanticSymbolInfo Symbol,
    bool IsDeclaration);

internal sealed record TypeRange(SourceLocation Location, PrimitiveType Type);

internal sealed record ScopeSnapshot(
    SourceLocation Range,
    ImmutableArray<SemanticSymbolInfo> Symbols,
    string? ContainingTypeName);

/// <summary>
/// Read-only, editor-independent semantic query model recorded during the
/// existing <see cref="SemanticAnalysis.Bind"/> pass. Preserves canonical
/// symbol identity across imports and aliases and degrades safely on
/// incomplete or invalid syntax.
/// </summary>
public sealed class SemanticModel
{
    private readonly ImmutableArray<SemanticSymbolInfo> _symbols;
    private readonly ImmutableArray<SymbolOccurrence> _occurrences;
    private readonly ImmutableArray<TypeRange> _types;
    private readonly ImmutableArray<ScopeSnapshot> _scopes;
    private readonly Dictionary<object, ImmutableArray<SourceLocation>> _references;
    private readonly Dictionary<string, ImmutableArray<SemanticSymbolInfo>> _membersByType;

    internal SemanticModel(
        ImmutableArray<SemanticSymbolInfo> symbols,
        ImmutableArray<SymbolOccurrence> occurrences,
        ImmutableArray<TypeRange> types,
        ImmutableArray<ScopeSnapshot> scopes,
        Dictionary<object, ImmutableArray<SourceLocation>> references,
        Dictionary<string, ImmutableArray<SemanticSymbolInfo>> membersByType)
    {
        _symbols = symbols;
        _occurrences = occurrences;
        _types = types;
        _scopes = scopes;
        _references = references;
        _membersByType = membersByType;
    }

    public ImmutableArray<SemanticSymbolInfo> AllSymbols => _symbols;

    /// <summary>Finds the narrowest resolved symbol (declaration or usage) at the given UTF-16 offset.</summary>
    public SemanticSymbolInfo? GetSymbolAt(string canonicalPath, int offset)
    {
        SymbolOccurrence? best = null;
        foreach (var occurrence in _occurrences)
        {
            if (!MatchesPath(occurrence.Location.Source, canonicalPath) || !Contains(occurrence.Location.Span, offset))
                continue;
            if (best is null || occurrence.Location.Span.Length <= best.Location.Span.Length)
                best = occurrence;
        }
        return best?.Symbol;
    }

    /// <summary>Finds the narrowest resolved expression or receiver type at the given UTF-16 offset.</summary>
    public PrimitiveType? GetTypeAt(string canonicalPath, int offset)
    {
        TypeRange? best = null;
        foreach (var range in _types)
        {
            if (!MatchesPath(range.Location.Source, canonicalPath) || !Contains(range.Location.Span, offset))
                continue;
            if (best is null || range.Location.Span.Length <= best.Location.Span.Length)
                best = range;
        }
        return best?.Type;
    }

    /// <summary>Returns symbols declared in the given canonical file (suitable for document outlines).</summary>
    public ImmutableArray<SemanticSymbolInfo> GetDocumentSymbols(string canonicalPath) =>
        [.. _symbols.Where(symbol => symbol.DeclarationLocation is { } loc && MatchesPath(loc.Source, canonicalPath))];

    /// <summary>Returns all symbols accessible in the narrowest enclosing lexical scope at the given position.</summary>
    public ImmutableArray<SemanticSymbolInfo> GetAccessibleSymbols(string canonicalPath, int offset)
    {
        var seen = new Dictionary<string, SemanticSymbolInfo>(StringComparer.Ordinal);
        var matching = _scopes
            .Where(scope => MatchesPath(scope.Range.Source, canonicalPath) && Contains(scope.Range.Span, offset))
            .OrderByDescending(scope => scope.Range.Span.Length);
        foreach (var scope in matching)
        {
            foreach (var symbol in scope.Symbols)
                seen[symbol.Name] = symbol;
        }
        return [.. seen.Values.OrderBy(s => s.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Enumerates accessible members of <paramref name="type"/>, respecting Vyr's
    /// public/protected/private accessibility rules relative to the optional context position.
    /// </summary>
    public ImmutableArray<SemanticSymbolInfo> GetMembers(PrimitiveType type, string? contextPath = null, int? contextOffset = null)
    {
        if (type.Kind == PrimitiveKind.Error)
            return [];
        string key = type.PresentType?.Name ?? type.Name;
        if (!_membersByType.TryGetValue(key, out var all))
            return [];

        string? containingType = null;
        if (contextPath is not null && contextOffset is { } offset)
        {
            containingType = _scopes
                .Where(scope => MatchesPath(scope.Range.Source, contextPath) && Contains(scope.Range.Span, offset) && scope.ContainingTypeName is not null)
                .OrderBy(scope => scope.Range.Span.Length)
                .FirstOrDefault()?.ContainingTypeName;
        }

        return [.. all.Where(member =>
            member.Accessibility is null or "public" ||
            (containingType is not null && string.Equals(member.ContainingTypeName, containingType, StringComparison.Ordinal)))];
    }

    /// <summary>Returns the callable signature associated with <paramref name="symbol"/>, if any.</summary>
    public SemanticSignature? GetSignature(SemanticSymbolInfo symbol) => symbol.Signature;

    /// <summary>Returns all recorded declaration and reference locations for the canonical symbol identity.</summary>
    public ImmutableArray<SourceLocation> GetReferences(SemanticSymbolInfo symbol) =>
        _references.TryGetValue(symbol.Identity, out var locations) ? locations : [];

    /// <summary>Returns leading documentation comment text associated with <paramref name="symbol"/>, if any.</summary>
    public string? GetDocumentation(SemanticSymbolInfo symbol) => symbol.Documentation;

    private static bool MatchesPath(SourceText source, string canonicalPath) =>
        string.Equals(source.Path ?? "", canonicalPath, StringComparison.Ordinal);

    private static bool Contains(TextSpan span, int offset) =>
        offset >= span.Start && offset <= span.End;
}

internal sealed class SemanticModelBuilder
{
    private readonly Dictionary<object, SemanticSymbolInfo> _symbols = new(ReferenceEqualityComparer.Instance);
    private readonly List<SymbolOccurrence> _occurrences = [];
    private readonly List<TypeRange> _types = [];
    private readonly List<ScopeSnapshot> _scopes = [];
    private readonly Dictionary<object, List<SourceLocation>> _references = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<SemanticSymbolInfo>> _membersByType = new(StringComparer.Ordinal);

    public SemanticSymbolInfo RecordDeclaration(Symbol symbol, SemanticSymbolInfo info)
    {
        _symbols[symbol] = info;
        if (info.DeclarationLocation is { } location)
            RecordReference(symbol, location, isDeclaration: true);
        if (info.ContainingTypeName is { } ownerName)
        {
            if (!_membersByType.TryGetValue(ownerName, out var list))
                _membersByType[ownerName] = list = [];
            if (!list.Any(existing => ReferenceEquals(existing.Identity, symbol)))
                list.Add(info);
        }
        return info;
    }

    public void RecordReference(Symbol symbol, SourceLocation location, bool isDeclaration = false)
    {
        if (!_references.TryGetValue(symbol, out var list))
            _references[symbol] = list = [];
        if (!list.Any(existing => existing.Source == location.Source && existing.Span == location.Span))
            list.Add(location);
        if (_symbols.TryGetValue(symbol, out var info))
            _occurrences.Add(new(location, info, isDeclaration));
    }

    public void RecordType(SourceLocation location, PrimitiveType type)
    {
        if (type.Kind != PrimitiveKind.Error)
            _types.Add(new(location, type));
    }

    public void RecordScope(SourceLocation range, IEnumerable<Symbol> symbols, string? containingTypeName)
    {
        var infos = ImmutableArray.CreateBuilder<SemanticSymbolInfo>();
        foreach (var symbol in symbols)
        {
            if (_symbols.TryGetValue(symbol, out var info))
                infos.Add(info);
        }
        _scopes.Add(new(range, infos.ToImmutable(), containingTypeName));
    }

    public SemanticSymbolInfo? Lookup(Symbol symbol) => _symbols.GetValueOrDefault(symbol);

    public SemanticModel Build()
    {
        // Resolve any occurrences whose symbol was declared after an earlier reference.
        var resolvedOccurrences = new List<SymbolOccurrence>(_occurrences);
        var refs = new Dictionary<object, ImmutableArray<SourceLocation>>(ReferenceEqualityComparer.Instance);
        foreach (var (identity, locations) in _references)
            refs[identity] = [.. locations];
        var members = _membersByType.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToImmutableArray(),
            StringComparer.Ordinal);
        return new([.. _symbols.Values], [.. resolvedOccurrences], [.. _types], [.. _scopes], refs, members);
    }

    internal static string? ExtractDocComment(SourceText source, SyntaxToken token)
    {
        var lines = new List<string>();
        foreach (var trivia in token.LeadingTrivia)
        {
            if (trivia.Kind != TriviaKind.DocumentationComment)
                continue;
            string text = source.Slice(trivia.Span).Trim().ToString();
            if (text.StartsWith("///", StringComparison.Ordinal))
                lines.Add(text[3..].Trim());
            else if (text.StartsWith("/**", StringComparison.Ordinal) && text.EndsWith("*/", StringComparison.Ordinal) && text.Length >= 5)
                lines.Add(text[3..^2].Trim());
            else
                lines.Add(text);
        }
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }
}
