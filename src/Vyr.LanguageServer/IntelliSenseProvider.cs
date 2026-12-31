// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Modules;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;
using Vyr.Compiler.Workspace;

namespace Vyr.LanguageServer;

/// <summary>
/// Provides context-aware completion and signature help backed by the compiler's
/// <see cref="SemanticModel"/> (no separate IntelliSense parser or binder).
/// </summary>
public static class IntelliSenseProvider
{
    private static readonly string[] ReservedKeywords =
    [
        "import", "export", "var", "const", "class", "interface", "allocator", "aspect",
        "signal", "type", "layout", "enum", "readonly", "volatile", "public", "private",
        "protected", "padding", "function", "constructor", "this", "extends", "implements",
        "super", "new", "construct", "on", "release", "defer", "asm", "if", "else", "switch",
        "case", "default", "while", "for", "break", "continue", "return", "fail", "failed",
        "yield", "discard", "assert", "view", "writable", "addr", "at", "as", "void", "never",
        "uninitialized", "true", "false",
    ];

    private static readonly string[] DefinitionModifiers =
    [
        "static", "abstract", "final", "inline", "noinline", "native", "extern", "entry",
        "panic", "voidable", "get", "set", "override", "error", "failable", "alignment",
        "section", "replace", "embedded", "capacity", "length", "asm",
    ];

    private static readonly string[] PrimitiveTypes =
    [
        "i8", "i16", "i32", "i64", "u8", "u16", "u32", "u64", "isize", "usize",
        "f32", "f64", "boolean", "char", "address", "void", "never",
    ];

    private static readonly string[] BuiltinTypes =
    [
        "Array", "Slice", "String", "Storage", "Panic", "PanicReason", "PanicInfo",
        "Memory", "Atomic", "MemoryOrder", "AllocationError", "SignalError",
    ];

    public static CompletionList GetCompletions(
        AnalysisSnapshot snapshot,
        string canonicalPath,
        int offset,
        string? triggerCharacter = null)
    {
        var model = snapshot.Semantics.Model;
        var module = snapshot.Graph.Modules.FirstOrDefault(m =>
            string.Equals(m.Syntax.Source.Path, canonicalPath, StringComparison.Ordinal));
        if (model is null || module is null)
            return new(false, []);

        string text = module.Syntax.Source.Text;
        offset = Math.Clamp(offset, 0, text.Length);

        var items = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);
        void Add(CompletionItem item) => items.TryAdd(item.Label, item);

        // 1. Import path completion: import { ... } from "Root/sub..."
        if (TryGetImportPathPrefix(text, offset, out string pathPrefix))
        {
            AddImportPathCompletions(snapshot, pathPrefix, Add);
            return new(false, [.. items.Values.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal).ThenBy(i => i.Label, StringComparer.Ordinal)]);
        }

        // Suppress ordinary completions inside comments or string literals.
        if (IsInsideCommentOrString(text, offset))
            return new(false, []);

        // 2. Import exported symbol list: import { <cursor> } from "Root/file.vyr"
        if (TryGetImportTargetModule(snapshot, text, offset, out var targetModule))
        {
            foreach (var sym in model.GetDocumentSymbols(targetModule.CanonicalPath))
            {
                if (sym.ContainingTypeIdentity is null && sym.Accessibility == "public")
                    Add(ToCompletionItem(sym.Name, sym, "0_"));
            }
            return new(false, [.. items.Values.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal).ThenBy(i => i.Label, StringComparer.Ordinal)]);
        }

        // 3. Member access completion: <receiver>.<partial>
        if (TryGetMemberReceiver(text, offset, out int receiverEnd, out string receiverIdent))
        {
            AddMemberCompletions(model, canonicalPath, offset, receiverEnd, receiverIdent, Add);
            return new(false, [.. items.Values.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal).ThenBy(i => i.Label, StringComparer.Ordinal)]);
        }

        // 4. Definition parameter list: [ ... ]
        if (IsInsideDefinitionList(text, offset))
        {
            foreach (string mod in DefinitionModifiers)
                Add(new CompletionItem(mod, LspConstants.CompletionKindKeyword, "definition modifier", SortText: $"0_{mod}"));
            foreach (var entry in model.GetAccessibleVisibleSymbols(canonicalPath, offset))
            {
                if (entry.Symbol.Kind is SemanticSymbolKind.Error or SemanticSymbolKind.Aspect or SemanticSymbolKind.Constant)
                    Add(ToCompletionItem(entry.VisibleName, entry.Symbol, "1_"));
            }
            return new(false, [.. items.Values.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal).ThenBy(i => i.Label, StringComparer.Ordinal)]);
        }

        // 5. Type annotation context (after ':', 'as', 'extends', 'implements')
        if (IsTypeContext(text, offset))
        {
            foreach (var entry in model.GetAccessibleVisibleSymbols(canonicalPath, offset))
            {
                if (entry.Symbol.Kind is SemanticSymbolKind.Class or SemanticSymbolKind.Interface or SemanticSymbolKind.Allocator
                    or SemanticSymbolKind.Type or SemanticSymbolKind.Layout or SemanticSymbolKind.Enum or SemanticSymbolKind.Error)
                {
                    Add(ToCompletionItem(entry.VisibleName, entry.Symbol, "0_"));
                }
            }
            foreach (string t in PrimitiveTypes)
                Add(new CompletionItem(t, LspConstants.CompletionKindTypeParameter, "primitive type", SortText: $"1_{t}"));
            foreach (string b in BuiltinTypes)
                Add(new CompletionItem(b, LspConstants.CompletionKindClass, "built-in type", SortText: $"2_{b}"));
            return new(false, [.. items.Values.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal).ThenBy(i => i.Label, StringComparer.Ordinal)]);
        }

        // 6. General lexical scope completion (aliases preserved) + keywords + types.
        foreach (var entry in model.GetAccessibleVisibleSymbols(canonicalPath, offset))
            Add(ToCompletionItem(entry.VisibleName, entry.Symbol, "0_"));

        foreach (string t in PrimitiveTypes)
            Add(new CompletionItem(t, LspConstants.CompletionKindTypeParameter, "primitive type", SortText: $"1_{t}"));
        foreach (string b in BuiltinTypes)
            Add(new CompletionItem(b, LspConstants.CompletionKindClass, "built-in type", SortText: $"2_{b}"));
        foreach (string kw in ReservedKeywords)
            Add(new CompletionItem(kw, LspConstants.CompletionKindKeyword, "keyword", SortText: $"3_{kw}"));

        return new(false, [.. items.Values.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal).ThenBy(i => i.Label, StringComparer.Ordinal)]);
    }

    public static SignatureHelp? GetSignatureHelp(
        AnalysisSnapshot snapshot,
        string canonicalPath,
        int offset)
    {
        var model = snapshot.Semantics.Model;
        var module = snapshot.Graph.Modules.FirstOrDefault(m =>
            string.Equals(m.Syntax.Source.Path, canonicalPath, StringComparison.Ordinal));
        if (model is null || module is null)
            return null;

        string text = module.Syntax.Source.Text;
        offset = Math.Clamp(offset, 0, text.Length);

        if (!TryFindCallContext(text, offset, out int calleeEnd, out int activeParameter))
            return null;

        int calleeStart = calleeEnd;
        while (calleeStart > 0 && IsIdentPart(text[calleeStart - 1]))
            calleeStart--;
        string calleeName = text[calleeStart..calleeEnd];

        int probeOffset = Math.Max(0, calleeEnd - 1);
        SemanticSymbolInfo? target = model.GetSymbolAt(canonicalPath, probeOffset);
        if (target?.Signature is null || !string.Equals(target.Name, calleeName, StringComparison.Ordinal))
        {
            // Prefer exact callee resolution over an enclosing method declaration whose body span covers the call.
            target = ResolveCalleeFallback(model, text, canonicalPath, calleeEnd, offset);
        }

        if (target?.Signature is not { } sig)
            return null;

        string label = FormatSignature(target.Name, sig);
        var parameters = sig.Parameters
            .Select(p => new ParameterInformation($"{p.Name}: {(p.IsVoidable ? "voidable " : "")}{p.TypeName}"))
            .ToList();
        var doc = target.Documentation is { Length: > 0 } d ? new MarkupContent("plaintext", d) : null;
        int clampedActive = parameters.Count == 0 ? 0 : Math.Min(activeParameter, parameters.Count - 1);

        return new SignatureHelp(
            [new SignatureInformation(label, parameters, doc)],
            ActiveSignature: 0,
            ActiveParameter: clampedActive);
    }

    private static void AddMemberCompletions(
        SemanticModel model,
        string canonicalPath,
        int offset,
        int receiverEnd,
        string receiverIdent,
        Action<CompletionItem> add)
    {
        int probe = Math.Max(0, receiverEnd - 1);

        // First try static type qualifier (e.g., MathOps. or an imported class alias).
        var receiverSym = model.GetSymbolAt(canonicalPath, probe);
        if (receiverSym is null && !string.IsNullOrEmpty(receiverIdent))
        {
            receiverSym = model.GetAccessibleVisibleSymbols(canonicalPath, offset)
                .FirstOrDefault(v => string.Equals(v.VisibleName, receiverIdent, StringComparison.Ordinal))?.Symbol;
        }

        if (receiverSym is { Kind: SemanticSymbolKind.Class or SemanticSymbolKind.Interface or SemanticSymbolKind.Allocator })
        {
            foreach (var member in model.GetMembersByIdentity(receiverSym.Identity, canonicalPath, offset, staticOnly: true))
                add(ToCompletionItem(member.Name, member, "0_"));
            return;
        }

        // Next try resolved expression/receiver type (instance members).
        PrimitiveType? receiverType = model.GetTypeAt(canonicalPath, probe);
        if (receiverType is null && receiverSym is not null && receiverSym.Kind is SemanticSymbolKind.Variable or SemanticSymbolKind.Parameter or SemanticSymbolKind.Field or SemanticSymbolKind.Property)
        {
            // Look for recorded type at the receiver span inside the current scope.
            receiverType = model.GetTypeAt(canonicalPath, receiverEnd);
        }

        if (receiverType is not null)
        {
            if (receiverType.Kind is PrimitiveKind.Array)
            {
                add(new CompletionItem("LENGTH", LspConstants.CompletionKindProperty, "usize (array length)", SortText: "1_LENGTH"));
                add(new CompletionItem("SIZE", LspConstants.CompletionKindProperty, "usize (storage bytes)", SortText: "1_SIZE"));
                add(new CompletionItem("ALIGNMENT", LspConstants.CompletionKindProperty, "usize (alignment bytes)", SortText: "1_ALIGNMENT"));
            }
            else if (receiverType.Kind is PrimitiveKind.Slice or PrimitiveKind.String)
            {
                add(new CompletionItem("LENGTH", LspConstants.CompletionKindProperty, "usize (element length)", SortText: "1_LENGTH"));
            }
            else
            {
                bool isDirectThisOrSuper = receiverIdent is "this" or "super";
                foreach (var member in model.GetMembers(receiverType, canonicalPath, offset, staticOnly: false, isDirectInstanceReceiver: isDirectThisOrSuper))
                    add(ToCompletionItem(member.Name, member, "0_"));
            }
        }
    }

    private static void AddImportPathCompletions(AnalysisSnapshot snapshot, string prefix, Action<CompletionItem> add)
    {
        if (!prefix.Contains('/'))
        {
            foreach (string root in snapshot.Configuration.SourceRoots.Keys.OrderBy(k => k, StringComparer.Ordinal))
                add(new CompletionItem($"{root}/", LspConstants.CompletionKindModule, "source root", InsertText: $"{root}/", SortText: $"0_{root}"));
            return;
        }

        int slash = prefix.IndexOf('/');
        string rootName = prefix[..slash];
        string rest = prefix[(slash + 1)..];
        if (!snapshot.Configuration.SourceRoots.TryGetValue(rootName, out string? rootDir))
            return;

        string subDir = rest.Contains('/') ? rest[..(rest.LastIndexOf('/'))] : "";
        if (subDir.Split('/').Any(seg => seg is ".." or "."))
            return;

        string canonicalRoot = ResolveCanonicalDirectory(rootDir);
        string searchDir = string.IsNullOrEmpty(subDir) ? canonicalRoot : Path.GetFullPath(Path.Combine(canonicalRoot, subDir));
        if (!Directory.Exists(searchDir) || !IsUnderRoot(ResolveCanonicalDirectory(searchDir), canonicalRoot))
            return;

        try
        {
            foreach (string file in Directory.EnumerateFiles(searchDir, "*.vyr"))
            {
                string resolvedFile = ResolveCanonicalFile(file);
                if (!IsUnderRoot(resolvedFile, canonicalRoot))
                    continue;
                string name = Path.GetFileName(file);
                add(new CompletionItem(name, LspConstants.CompletionKindFile, "Vyr module", SortText: $"0_{name}"));
            }
            foreach (string dir in Directory.EnumerateDirectories(searchDir))
            {
                string resolvedDir = ResolveCanonicalDirectory(dir);
                if (!IsUnderRoot(resolvedDir, canonicalRoot))
                    continue;
                string name = Path.GetFileName(dir);
                if (!name.StartsWith('.'))
                    add(new CompletionItem($"{name}/", LspConstants.CompletionKindModule, "directory", SortText: $"1_{name}"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore unreadable directories.
        }
    }

    private static string ResolveCanonicalDirectory(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return Path.GetFullPath(target?.FullName ?? path);
        }
        catch (IOException)
        {
            return Path.GetFullPath(path);
        }
    }

    private static string ResolveCanonicalFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return Path.GetFullPath(target?.FullName ?? path);
        }
        catch (IOException)
        {
            return Path.GetFullPath(path);
        }
    }

    private static bool IsInsideCommentOrString(string text, int offset)
    {
        bool inLineComment = false;
        int blockDepth = 0;
        bool inString = false;
        for (int i = 0; i < offset; i++)
        {
            char c = text[i];
            char next = i + 1 < offset ? text[i + 1] : '\0';
            if (inLineComment)
            {
                if (c is '\n' or '\r')
                    inLineComment = false;
            }
            else if (blockDepth > 0)
            {
                if (c == '/' && next == '*') { blockDepth++; i++; }
                else if (c == '*' && next == '/') { blockDepth--; i++; }
            }
            else if (inString)
            {
                if (c == '\\') { i++; }
                else if (c is '"' or '\n' or '\r') { inString = false; }
            }
            else
            {
                if (c == '/' && next == '/') { inLineComment = true; i++; }
                else if (c == '/' && next == '*') { blockDepth = 1; i++; }
                else if (c == '"') { inString = true; }
            }
        }
        return inLineComment || blockDepth > 0 || inString;
    }

    private static bool IsUnderRoot(string path, string root)
    {
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullPath = Path.GetFullPath(path);
        return string.Equals(fullPath, fullRoot, StringComparison.Ordinal) ||
               fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static SemanticSymbolInfo? ResolveCalleeFallback(
        SemanticModel model,
        string text,
        string canonicalPath,
        int calleeEnd,
        int contextOffset)
    {
        int start = calleeEnd;
        while (start > 0 && IsIdentPart(text[start - 1]))
            start--;
        string name = text[start..calleeEnd];
        if (string.IsNullOrEmpty(name))
            return null;

        int before = start;
        while (before > 0 && char.IsWhiteSpace(text[before - 1]))
            before--;

        if (before > 0 && text[before - 1] == '.')
        {
            int recEnd = before - 1;
            while (recEnd > 0 && char.IsWhiteSpace(text[recEnd - 1]))
                recEnd--;
            int recStart = recEnd;
            while (recStart > 0 && IsIdentPart(text[recStart - 1]))
                recStart--;
            string recName = text[recStart..recEnd];
            int recProbe = Math.Max(0, recEnd - 1);

            var recSym = model.GetSymbolAt(canonicalPath, recProbe);
            if (recSym is null || !string.Equals(recSym.Name, recName, StringComparison.Ordinal))
            {
                recSym = model.GetAccessibleVisibleSymbols(canonicalPath, contextOffset)
                    .FirstOrDefault(v => string.Equals(v.VisibleName, recName, StringComparison.Ordinal))?.Symbol;
            }

            if (recSym is { Kind: SemanticSymbolKind.Class or SemanticSymbolKind.Interface or SemanticSymbolKind.Allocator })
            {
                return model.GetMembersByIdentity(recSym.Identity, canonicalPath, contextOffset, staticOnly: true)
                    .FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal) && m.Signature is not null);
            }

            if (model.GetTypeAt(canonicalPath, recProbe) is { } recType)
            {
                return model.GetMembers(recType, canonicalPath, contextOffset, staticOnly: false)
                    .FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal) && m.Signature is not null);
            }
            return null;
        }

        // Check for constructor call: `new ClassName(...)`
        var visible = model.GetAccessibleVisibleSymbols(canonicalPath, contextOffset)
            .FirstOrDefault(v => string.Equals(v.VisibleName, name, StringComparison.Ordinal))?.Symbol;
        if (visible is { Kind: SemanticSymbolKind.Class })
        {
            var ctor = model.GetMembersByIdentity(visible.Identity, canonicalPath, contextOffset, staticOnly: true)
                .FirstOrDefault(m => m.Kind == SemanticSymbolKind.Constructor && m.Signature is not null);
            if (ctor is not null)
                return ctor;
        }

        return visible?.Signature is not null ? visible : null;
    }

    private static bool TryGetImportPathPrefix(string text, int offset, out string prefix)
    {
        prefix = "";
        int lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        string lineBefore = text[lineStart..offset];
        if (!lineBefore.Contains("import", StringComparison.Ordinal) || !lineBefore.Contains("from", StringComparison.Ordinal))
            return false;
        int quote = lineBefore.LastIndexOf('"');
        if (quote < 0)
            return false;
        prefix = lineBefore[(quote + 1)..];
        return true;
    }

    private static bool TryGetImportTargetModule(
        AnalysisSnapshot snapshot,
        string text,
        int offset,
        out SourceModule module)
    {
        module = null!;
        int lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        int lineEnd = text.IndexOf('\n', offset);
        if (lineEnd < 0)
            lineEnd = text.Length;
        string line = text[lineStart..lineEnd];
        int relOffset = offset - lineStart;
        int openBrace = line.IndexOf('{');
        int closeBrace = line.IndexOf('}');
        if (openBrace < 0 || relOffset <= openBrace || (closeBrace >= 0 && relOffset > closeBrace))
            return false;
        int fromIdx = line.IndexOf("from", StringComparison.Ordinal);
        if (fromIdx < 0)
            return false;
        int q1 = line.IndexOf('"', fromIdx);
        int q2 = q1 >= 0 ? line.IndexOf('"', q1 + 1) : -1;
        if (q1 < 0 || q2 <= q1 + 1)
            return false;
        string spec = line[(q1 + 1)..q2];
        int slash = spec.IndexOf('/');
        if (slash <= 0)
            return false;
        string rootName = spec[..slash];
        string relPath = spec[(slash + 1)..];
        if (!snapshot.Configuration.SourceRoots.TryGetValue(rootName, out string? rootDir))
            return false;
        string full = Path.GetFullPath(Path.Combine(rootDir, relPath));
        var found = snapshot.Graph.Modules.FirstOrDefault(m =>
            string.Equals(m.CanonicalPath, full, StringComparison.Ordinal));
        if (found is null)
            return false;
        module = found;
        return true;
    }

    private static bool TryGetMemberReceiver(string text, int offset, out int receiverEnd, out string receiverIdent)
    {
        receiverEnd = -1;
        receiverIdent = "";
        int i = offset;
        while (i > 0 && IsIdentPart(text[i - 1]))
            i--;
        while (i > 0 && char.IsWhiteSpace(text[i - 1]))
            i--;
        if (i <= 0 || text[i - 1] != '.')
            return false;
        int end = i - 1;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
            end--;
        if (end <= 0)
            return false;
        receiverEnd = end;
        int start = end;
        while (start > 0 && IsIdentPart(text[start - 1]))
            start--;
        receiverIdent = text[start..end];
        return true;
    }

    private static bool IsInsideDefinitionList(string text, int offset)
    {
        int depth = 0;
        for (int i = offset - 1; i >= 0; i--)
        {
            char c = text[i];
            if (c == '\n' && depth == 0)
                return false;
            if (c == ']')
                depth++;
            else if (c == '[')
            {
                if (depth == 0)
                    return true;
                depth--;
            }
            else if (c is ';' or '{' or '}')
            {
                return false;
            }
        }
        return false;
    }

    private static bool IsTypeContext(string text, int offset)
    {
        int i = offset;
        while (i > 0 && IsIdentPart(text[i - 1]))
            i--;
        while (i > 0 && char.IsWhiteSpace(text[i - 1]))
            i--;
        if (i <= 0)
            return false;
        if (text[i - 1] == ':')
            return true;
        int wEnd = i;
        while (i > 0 && IsIdentPart(text[i - 1]))
            i--;
        string prevWord = text[i..wEnd];
        return prevWord is "as" or "extends" or "implements";
    }

    private static bool TryFindCallContext(string text, int offset, out int calleeEnd, out int activeParameter)
    {
        calleeEnd = -1;
        activeParameter = 0;
        int parenDepth = 0;
        int bracketDepth = 0;
        int braceDepth = 0;

        for (int i = offset - 1; i >= 0; i--)
        {
            char c = text[i];
            switch (c)
            {
                case ')': parenDepth++; break;
                case ']': bracketDepth++; break;
                case '}': braceDepth++; break;
                case '{':
                    if (braceDepth == 0)
                        return false;
                    braceDepth--;
                    break;
                case '[':
                    if (bracketDepth > 0)
                        bracketDepth--;
                    break;
                case ',' when parenDepth == 0 && bracketDepth == 0 && braceDepth == 0:
                    activeParameter++;
                    break;
                case '(':
                    if (parenDepth > 0)
                    {
                        parenDepth--;
                        break;
                    }
                    int end = i;
                    while (end > 0 && char.IsWhiteSpace(text[end - 1]))
                        end--;
                    if (end <= 0 || !IsIdentPart(text[end - 1]))
                        return false;
                    calleeEnd = end;
                    return true;
            }
        }
        return false;
    }

    private static CompletionItem ToCompletionItem(string label, SemanticSymbolInfo symbol, string sortPrefix)
    {
        string? detail = symbol.Signature is { } sig
            ? FormatSignature(symbol.Name, sig)
            : symbol.TypeName;
        var doc = symbol.Documentation is { Length: > 0 } d ? new MarkupContent("plaintext", d) : null;
        return new CompletionItem(
            Label: label,
            Kind: MapKind(symbol.Kind),
            Detail: detail,
            Documentation: doc,
            SortText: $"{sortPrefix}{label}");
    }

    private static string FormatSignature(string name, SemanticSignature sig)
    {
        var flags = new List<string>();
        if (sig.IsVoidable)
            flags.Add("voidable");
        if (sig.FailureTypeName is { } fail)
            flags.Add($"failable: {fail}");
        string flagText = flags.Count > 0 ? $"[{string.Join(", ", flags)}]" : "";
        string parameters = string.Join(", ", sig.Parameters.Select(p => $"{p.Name}: {p.TypeName}"));
        return $"{name}{flagText}({parameters}): {sig.ReturnTypeName}";
    }

    private static int MapKind(SemanticSymbolKind kind) => kind switch
    {
        SemanticSymbolKind.Class => LspConstants.CompletionKindClass,
        SemanticSymbolKind.Interface => LspConstants.CompletionKindInterface,
        SemanticSymbolKind.Allocator => LspConstants.CompletionKindClass,
        SemanticSymbolKind.Type => LspConstants.CompletionKindStruct,
        SemanticSymbolKind.Layout => LspConstants.CompletionKindStruct,
        SemanticSymbolKind.Enum => LspConstants.CompletionKindEnum,
        SemanticSymbolKind.Error => LspConstants.CompletionKindEnum,
        SemanticSymbolKind.Aspect => LspConstants.CompletionKindModule,
        SemanticSymbolKind.Method => LspConstants.CompletionKindMethod,
        SemanticSymbolKind.Constructor => LspConstants.CompletionKindConstructor,
        SemanticSymbolKind.Property => LspConstants.CompletionKindProperty,
        SemanticSymbolKind.Field => LspConstants.CompletionKindField,
        SemanticSymbolKind.Signal => LspConstants.CompletionKindEvent,
        SemanticSymbolKind.Constant => LspConstants.CompletionKindConstant,
        SemanticSymbolKind.Variable => LspConstants.CompletionKindVariable,
        SemanticSymbolKind.Parameter => LspConstants.CompletionKindVariable,
        _ => LspConstants.CompletionKindVariable,
    };

    private static bool IsIdentPart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
}
