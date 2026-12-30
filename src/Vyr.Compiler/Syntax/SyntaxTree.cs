// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

public abstract record SyntaxNode(SourceLocation Location)
{
    public TextSpan Span => Location.Span;
    public virtual IEnumerable<SyntaxNode> Children => [];
}

public abstract record DeclarationSyntax(SourceLocation Location) : SyntaxNode(Location);
public abstract record StatementSyntax(SourceLocation Location) : SyntaxNode(Location);
public abstract record ExpressionSyntax(SourceLocation Location) : SyntaxNode(Location);
public abstract record TypeSyntax(SourceLocation Location) : SyntaxNode(Location);

public sealed record SyntaxTree(
    SourceText Source,
    ModuleSyntax Root,
    ImmutableArray<SyntaxToken> Tokens,
    ImmutableArray<SyntaxToken> MissingTokens,
    ImmutableArray<SyntaxToken> SkippedTokens,
    ImmutableArray<SourceDiagnostic> Diagnostics)
{
    public static SyntaxTree Parse(SourceText source) => new Parser(source).Parse();
}
