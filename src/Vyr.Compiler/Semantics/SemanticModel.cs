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
    object Identity,
    object? ContainingTypeIdentity = null,
    SourceLocation? SelectionLocation = null,
    bool IsReadonly = false,
    bool IsVolatile = false);

public sealed record SymbolOccurrence(
    SourceLocation Location,
    SemanticSymbolInfo Symbol,
    bool IsDeclaration);

public sealed record VisibleSymbol(string VisibleName, SemanticSymbolInfo Symbol);

internal sealed record TypeRange(SourceLocation Location, PrimitiveType Type);

internal sealed record ScopeSnapshot(
    SourceLocation Range,
    ImmutableArray<VisibleSymbol> Symbols,
    ClassSymbol? ContainingType,
    bool IsStaticContext = false);

/// <summary>
/// Read-only, editor-independent semantic query model recorded during the
/// existing <see cref="SemanticAnalysis.Bind"/> pass. Preserves canonical
/// symbol and nominal-type identity across imports and aliases and degrades
/// safely on incomplete or invalid syntax.
/// </summary>
public sealed class SemanticModel
{
    private readonly ImmutableArray<SemanticSymbolInfo> _symbols;
    private readonly ImmutableArray<SymbolOccurrence> _occurrences;
    private readonly ImmutableArray<TypeRange> _types;
    private readonly ImmutableArray<ScopeSnapshot> _scopes;
    private readonly Dictionary<object, ImmutableArray<SourceLocation>> _references;
    private readonly Dictionary<object, ImmutableArray<SemanticSymbolInfo>> _membersByType;

    internal SemanticModel(
        ImmutableArray<SemanticSymbolInfo> symbols,
        ImmutableArray<SymbolOccurrence> occurrences,
        ImmutableArray<TypeRange> types,
        ImmutableArray<ScopeSnapshot> scopes,
        Dictionary<object, ImmutableArray<SourceLocation>> references,
        Dictionary<object, ImmutableArray<SemanticSymbolInfo>> membersByType)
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

    /// <summary>Returns all symbols accessible in the narrowest enclosing lexical scope, preserving import aliases.</summary>
    public ImmutableArray<SemanticSymbolInfo> GetAccessibleSymbols(string canonicalPath, int offset) =>
        [.. GetAccessibleVisibleSymbols(canonicalPath, offset).Select(v => v.Symbol)];

    /// <summary>Returns visible name → symbol pairs in the narrowest enclosing lexical scope (aliases preserved).</summary>
    public ImmutableArray<VisibleSymbol> GetAccessibleVisibleSymbols(string canonicalPath, int offset)
    {
        var seen = new Dictionary<string, SemanticSymbolInfo>(StringComparer.Ordinal);
        var matching = _scopes
            .Where(scope => MatchesPath(scope.Range.Source, canonicalPath) && Contains(scope.Range.Span, offset))
            .OrderByDescending(scope => scope.Range.Span.Length);
        foreach (var scope in matching)
        {
            foreach (var entry in scope.Symbols)
                seen[entry.VisibleName] = entry.Symbol;
        }
        return [.. seen.OrderBy(kvp => kvp.Key, StringComparer.Ordinal).Select(kvp => new VisibleSymbol(kvp.Key, kvp.Value))];
    }

    /// <summary>Returns all resolved symbol occurrences in the given canonical file.</summary>
    public ImmutableArray<SymbolOccurrence> GetOccurrencesInFile(string canonicalPath) =>
        [.. _occurrences.Where(o => MatchesPath(o.Location.Source, canonicalPath))];

    /// <summary>
    /// Enumerates accessible members of <paramref name="type"/> using canonical nominal
    /// type identity, walking inheritance and respecting Vyr's instance-scoped
    /// public/protected/private accessibility and optional static-versus-instance filtering.
    /// </summary>
    public ImmutableArray<SemanticSymbolInfo> GetMembers(
        PrimitiveType type,
        string? contextPath = null,
        int? contextOffset = null,
        bool? staticOnly = null,
        bool isDirectInstanceReceiver = false)
    {
        if (type.Kind == PrimitiveKind.Error)
            return [];
        var effective = type.Kind == PrimitiveKind.Binding && type.Element is { } boundTarget ? boundTarget : type;
        if (effective.PresentType is { } present)
            effective = present.Kind == PrimitiveKind.Binding && present.Element is { } presentTarget ? presentTarget : present;
        object? ownerIdentity = (object?)effective.Class ?? effective.Nominal;
        return ownerIdentity is null
            ? []
            : GetMembersByIdentity(ownerIdentity, contextPath, contextOffset, staticOnly, isDirectInstanceReceiver);
    }

    /// <summary>
    /// Enumerates accessible members of a canonical owner symbol (including static classes
    /// that have no reference <see cref="PrimitiveType"/>).
    /// </summary>
    public ImmutableArray<SemanticSymbolInfo> GetMembersByIdentity(
        object ownerIdentity,
        string? contextPath = null,
        int? contextOffset = null,
        bool? staticOnly = null,
        bool isDirectInstanceReceiver = false)
    {
        var contextScope = FindContainingScope(contextPath, contextOffset);
        var containingType = contextScope?.ContainingType;
        bool isStaticContext = contextScope?.IsStaticContext ?? true;
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var byName = new Dictionary<string, SemanticSymbolInfo>(StringComparer.Ordinal);

        void Collect(object current)
        {
            if (!visited.Add(current))
                return;
            if (_membersByType.TryGetValue(current, out var members))
            {
                foreach (var member in members)
                {
                    if (staticOnly is { } req && member.IsStatic != req)
                        continue;
                    if (!IsAccessible(member, containingType, isStaticContext, isDirectInstanceReceiver))
                        continue;
                    byName.TryAdd(member.Name, member);
                }
            }
            if (current is ClassSymbol cls)
            {
                if (cls.Base is { } baseCls)
                    Collect(baseCls);
                foreach (var iface in cls.DirectInterfaces)
                    Collect(iface);
            }
        }

        Collect(ownerIdentity);
        return [.. byName.Values.OrderBy(m => m.Name, StringComparer.Ordinal)];
    }

    /// <summary>Returns the callable signature associated with <paramref name="symbol"/>, if any.</summary>
    public SemanticSignature? GetSignature(SemanticSymbolInfo symbol) => symbol.Signature;

    /// <summary>Returns recorded declaration and/or reference locations for the canonical symbol identity.</summary>
    public ImmutableArray<SourceLocation> GetReferences(SemanticSymbolInfo symbol, bool includeDeclaration = true)
    {
        if (!_references.TryGetValue(symbol.Identity, out var locations))
            return [];
        if (includeDeclaration)
            return locations;
        var decl = symbol.SelectionLocation ?? symbol.DeclarationLocation;
        if (decl is not { } d)
            return locations;
        return [.. locations.Where(loc => !(ReferenceEquals(loc.Source, d.Source) && loc.Span == d.Span))];
    }

    /// <summary>Returns leading documentation comment text associated with <paramref name="symbol"/>, if any.</summary>
    public string? GetDocumentation(SemanticSymbolInfo symbol) => symbol.Documentation;

    /// <summary>Returns the canonical symbol metadata for a raw <see cref="Symbol"/> identity, if recorded.</summary>
    public SemanticSymbolInfo? LookupByIdentity(object identity) =>
        _symbols.FirstOrDefault(s => ReferenceEquals(s.Identity, identity));

    private ScopeSnapshot? FindContainingScope(string? contextPath, int? contextOffset)
    {
        if (contextPath is null || contextOffset is not { } offset)
            return null;
        return _scopes
            .Where(scope => MatchesPath(scope.Range.Source, contextPath) && Contains(scope.Range.Span, offset) && scope.ContainingType is not null)
            .OrderBy(scope => scope.Range.Span.Length)
            .FirstOrDefault();
    }

    private static bool IsAccessible(
        SemanticSymbolInfo member,
        ClassSymbol? containingType,
        bool isStaticContext,
        bool isDirectInstanceReceiver)
    {
        if (member.Accessibility is null or "public")
            return true;
        if (containingType is null || member.ContainingTypeIdentity is not ClassSymbol declaringType)
            return false;
        // Instance-scoped private/protected access: non-static restricted members require
        // a direct `this`/`super` receiver inside an instance method of the class (or derived class).
        if (!member.IsStatic && (!isDirectInstanceReceiver || isStaticContext))
            return false;
        if (member.Accessibility == "private")
            return ReferenceEquals(containingType, declaringType);
        if (member.Accessibility == "protected")
            return IsSameOrDerived(containingType, declaringType);
        return false;
    }

    private static bool IsSameOrDerived(ClassSymbol candidate, ClassSymbol target)
    {
        var seen = new HashSet<ClassSymbol>(ReferenceEqualityComparer.Instance);
        for (ClassSymbol? cur = candidate; cur is not null && seen.Add(cur); cur = cur.Base)
        {
            if (ReferenceEquals(cur, target))
                return true;
        }
        return false;
    }

    private static bool MatchesPath(SourceText source, string canonicalPath) =>
        string.Equals(source.Path ?? "", canonicalPath, StringComparison.Ordinal);

    private static bool Contains(TextSpan span, int offset) =>
        offset >= span.Start && offset <= span.End;
}

internal sealed class SemanticModelBuilder
{
    private readonly Dictionary<object, SemanticSymbolInfo> _symbols = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Symbol Symbol, SourceLocation Location, bool IsDeclaration)> _pendingOccurrences = [];
    private readonly List<TypeRange> _types = [];
    private readonly List<ScopeSnapshot> _scopes = [];
    private readonly Dictionary<object, List<SourceLocation>> _references = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<SemanticSymbolInfo>> _membersByType = new(ReferenceEqualityComparer.Instance);

    public SemanticSymbolInfo RecordDeclaration(Symbol symbol, SemanticSymbolInfo info, object? ownerIdentity = null)
    {
        var recorded = ownerIdentity is not null && info.ContainingTypeIdentity is null
            ? info with { ContainingTypeIdentity = ownerIdentity }
            : info;
        _symbols[symbol] = recorded;
        var declLocation = recorded.SelectionLocation ?? recorded.DeclarationLocation;
        if (declLocation is { } location)
            RecordReference(symbol, location, isDeclaration: true);
        if (recorded.ContainingTypeIdentity is { } owner)
        {
            if (!_membersByType.TryGetValue(owner, out var list))
                _membersByType[owner] = list = [];
            if (!list.Any(existing => ReferenceEquals(existing.Identity, symbol)))
                list.Add(recorded);
        }
        return recorded;
    }

    public void RecordReference(Symbol symbol, SourceLocation location, bool isDeclaration = false)
    {
        if (!_references.TryGetValue(symbol, out var list))
            _references[symbol] = list = [];
        if (!list.Any(existing => ReferenceEquals(existing.Source, location.Source) && existing.Span == location.Span))
            list.Add(location);
        _pendingOccurrences.Add((symbol, location, isDeclaration));
    }

    public void RecordType(SourceLocation location, PrimitiveType type)
    {
        if (type.Kind != PrimitiveKind.Error)
            _types.Add(new(location, type));
    }

    public void RecordScope(SourceLocation range, IEnumerable<KeyValuePair<string, Symbol>> entries, ClassSymbol? containingType, bool isStaticContext = false)
    {
        var infos = ImmutableArray.CreateBuilder<VisibleSymbol>();
        foreach (var (name, symbol) in entries)
        {
            if (_symbols.TryGetValue(symbol, out var info))
                infos.Add(new(name, info));
        }
        _scopes.Add(new(range, infos.ToImmutable(), containingType, isStaticContext));
    }

    public SemanticSymbolInfo? Lookup(Symbol symbol) => _symbols.GetValueOrDefault(symbol);

    public SemanticModel Build()
    {
        // Resolve ALL recorded occurrences (including forward references recorded before declaration registration).
        var resolvedOccurrences = new List<SymbolOccurrence>(_pendingOccurrences.Count);
        var seen = new HashSet<(object Symbol, SourceText Source, TextSpan Span)>();
        foreach (var (symbol, location, isDeclaration) in _pendingOccurrences)
        {
            if (!_symbols.TryGetValue(symbol, out var info))
                continue;
            if (seen.Add((symbol, location.Source, location.Span)))
                resolvedOccurrences.Add(new(location, info, isDeclaration));
        }
        var refs = new Dictionary<object, ImmutableArray<SourceLocation>>(ReferenceEqualityComparer.Instance);
        foreach (var (identity, locations) in _references)
            refs[identity] = [.. locations];
        var members = _membersByType.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToImmutableArray(),
            ReferenceEqualityComparer.Instance);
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
