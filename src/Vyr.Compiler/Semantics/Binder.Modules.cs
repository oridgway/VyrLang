// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Modules;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private sealed class ModuleScope(SourceModule source, string linkPrefix)
    {
        internal SourceModule Source { get; } = source;
        internal string LinkPrefix { get; } = linkPrefix;
        internal Dictionary<string, Symbol> Names { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, Symbol> Exports { get; } = new(StringComparer.Ordinal);
    }

    private sealed record ConstantDeclaration(
        ConstantSymbol Symbol, ConstantSyntax Syntax, ClassSymbol? Owner, ModuleScope Module);

    private static bool HasSyntaxErrors(ModuleScope module) =>
        module.Source.Syntax.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private void BindImports()
    {
        var byPath = _modules.ToDictionary(module => module.Source.CanonicalPath, StringComparer.Ordinal);
        foreach (var module in _modules)
        {
            _cancellation.ThrowIfCancellationRequested();
            _current = module;
            foreach (var import in module.Source.Imports)
            {
                if (!byPath.TryGetValue(import.TargetPath, out var target))
                    continue;

                foreach (var item in import.Syntax.Items)
                {
                    if (item.Name.IsMissing)
                        continue;
                    var imported = Text(item.Name);
                    if (string.IsNullOrEmpty(imported))
                        continue;
                    var alias = item.Alias is { IsMissing: false } explicitAlias ? explicitAlias : item.Name;
                    string local = Text(alias);
                    var location = new SourceLocation(_tree.Source, alias.Span);
                    if (IsProtected(local))
                        Report(location, $"'{local}' is a protected type or intrinsic name.");
                    else if (!target.Exports.TryGetValue(imported, out var symbol))
                        Report(item.Location, $"Module '{import.TargetPath}' does not export '{imported}'.");
                    else if (!module.Names.TryAdd(local, symbol))
                        Report(location, $"Duplicate module binding '{local}'.");
                    else
                    {
                        _model.RecordReference(symbol, new SourceLocation(_tree.Source, item.Name.Span));
                        if (item.Alias is { IsMissing: false } aliasToken)
                            _model.RecordReference(symbol, new SourceLocation(_tree.Source, aliasToken.Span));
                    }
                }
            }
        }
    }

    private readonly HashSet<ConstantSymbol> _blockedConstants = [];

    private void BindModuleConstants()
    {
        // This subset's only module value dependencies are references to module
        // and class constants. Walk both sides of conditional and logical forms
        // before evaluating any value, including branches that will not execute.
        var declarations = _constantDeclarations.ToDictionary(declaration => declaration.Symbol);
        var dependents = new Dictionary<ConstantSymbol, List<ConstantDeclaration>>();
        var waiting = new Dictionary<ConstantSymbol, int>();
        var ready = new Queue<ConstantDeclaration>();

        foreach (var declaration in _constantDeclarations)
        {
            _current = declaration.Module;
            _owner = declaration.Owner;
            var dependencies = ConstantDependencies(declaration.Syntax.Value).Distinct().ToArray();
            waiting.Add(declaration.Symbol, dependencies.Length);
            if (dependencies.Length == 0)
                ready.Enqueue(declaration);
            foreach (var dependency in dependencies)
            {
                if (!dependents.TryGetValue(dependency, out var users))
                    dependents.Add(dependency, users = []);
                users.Add(declaration);
            }
        }

        while (ready.TryDequeue(out var declaration))
        {
            Resolve(declaration);
            if (!dependents.TryGetValue(declaration.Symbol, out var users))
                continue;
            foreach (var user in users)
                if (--waiting[user.Symbol] == 0)
                    ready.Enqueue(user);
        }

        _blockedConstants.UnionWith(waiting.Where(item => item.Value != 0).Select(item => item.Key));
        foreach (var declaration in _constantDeclarations)
        {
            if (!_blockedConstants.Contains(declaration.Symbol))
                continue;
            Report(declaration.Syntax.Location, $"Constant '{declaration.Symbol.Name}' has a cyclic dependency or depends on one.", "VYR2502");
            // Preserve normal initializer typing and declaration-order diagnostics.
            Resolve(declaration);
        }
        _constantPosition = null;

        void Resolve(ConstantDeclaration declaration)
        {
            ResolveConstant(declaration);
        }

        IEnumerable<ConstantSymbol> ConstantDependencies(ExpressionSyntax? value)
        {
            if (value is null)
                yield break;
            var stack = new Stack<SyntaxNode>();
            stack.Push(value);
            while (stack.TryPop(out var node))
            {
                ConstantSymbol? constant = node switch
                {
                    NameSyntax name => _module.GetValueOrDefault(Text(name.Name)) as ConstantSymbol,
                    MemberSyntax member when Unwrap(member.Receiver) is NameSyntax qualifier &&
                        _module.GetValueOrDefault(Text(qualifier.Name)) is ClassSymbol owner =>
                        FindMember(owner, Text(member.Name), member.Location, report: false) as ConstantSymbol,
                    MemberSyntax member when Unwrap(member.Receiver) is NameSyntax qualifier &&
                        _module.GetValueOrDefault(Text(qualifier.Name)) is NominalTypeSymbol owner =>
                        owner.Members.GetValueOrDefault(Text(member.Name)) as ConstantSymbol,
                    _ => null,
                };
                if (constant is not null && declarations.ContainsKey(constant))
                    yield return constant;
                foreach (var child in node.Children)
                    stack.Push(child);
            }
        }
    }
}
