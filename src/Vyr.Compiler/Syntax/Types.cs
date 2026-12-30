// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

public sealed record PrimitiveTypeSyntax(SourceLocation Location, SyntaxToken Keyword)
    : TypeSyntax(Location);

public sealed record NamedTypeSyntax(SourceLocation Location, SyntaxToken Name, SyntaxToken? Id)
    : TypeSyntax(Location);

public sealed record ReturnMarkerTypeSyntax(SourceLocation Location, SyntaxToken Keyword)
    : TypeSyntax(Location);

public sealed record QualifiedTypeSyntax(SourceLocation Location, SyntaxToken Mode, SyntaxToken? Volatile, TypeSyntax Target)
    : TypeSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Target;
        }
    }
}

public sealed record CollectionTypeSyntax(SourceLocation Location, SyntaxToken Name, ParameterSyntax? Element, ImmutableArray<ExpressionSyntax> Extents)
    : TypeSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Element is not null)
                yield return Element;
            foreach (var child in Extents)
                yield return child;
        }
    }
}

public sealed record CallableTypeSyntax(SourceLocation Location, DefinitionListSyntax? Parameters, ImmutableArray<ParameterSyntax> Arguments, TypeSyntax ReturnType)
    : TypeSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Parameters is not null)
                yield return Parameters;
            foreach (var child in Arguments)
                yield return child;
            yield return ReturnType;
        }
    }
}

public sealed record MissingTypeSyntax(SourceLocation Location)
    : TypeSyntax(Location);
