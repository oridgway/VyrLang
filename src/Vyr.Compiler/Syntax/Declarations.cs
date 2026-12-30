// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

public sealed record ModuleSyntax(SourceLocation Location, ImmutableArray<ImportSyntax> Imports, ImmutableArray<SyntaxNode> Items, SyntaxToken Eof)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Imports)
                yield return child;
            foreach (var child in Items)
                yield return child;
        }
    }
}

public sealed record ImportSyntax(SourceLocation Location, ImmutableArray<ImportItemSyntax> Items, SyntaxToken Path)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Items)
                yield return child;
        }
    }
}

public sealed record ImportItemSyntax(SourceLocation Location, SyntaxToken Name, SyntaxToken? Alias)
    : SyntaxNode(Location);

public sealed record AggregateSyntax(SourceLocation Location, SyntaxToken Keyword, SyntaxToken Name, DefinitionListSyntax? Parameters, TypeSyntax? BaseType, ImmutableArray<TypeSyntax> Interfaces, ImmutableArray<SyntaxNode> Members)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Parameters is not null)
                yield return Parameters;
            if (BaseType is not null)
                yield return BaseType;
            foreach (var child in Interfaces)
                yield return child;
            foreach (var child in Members)
                yield return child;
        }
    }
}

public sealed record EnumSyntax(SourceLocation Location, SyntaxToken Name, TypeSyntax? Underlying, ImmutableArray<EnumItemSyntax> Items)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Underlying is not null)
                yield return Underlying;
            foreach (var child in Items)
                yield return child;
        }
    }
}

public sealed record EnumItemSyntax(SourceLocation Location, SyntaxToken Name, ExpressionSyntax? Value)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Value is not null)
                yield return Value;
        }
    }
}

public sealed record AspectSyntax(SourceLocation Location, SyntaxToken Name, ImmutableArray<ParameterSyntax> Parameters, ImmutableArray<SyntaxNode> Members)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Parameters)
                yield return child;
            foreach (var child in Members)
                yield return child;
        }
    }
}

public sealed record HookSyntax(SourceLocation Location, SyntaxToken Keyword, ParameterSyntax? State, TypeSyntax ReturnType, BlockSyntax Body)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (State is not null)
                yield return State;
            yield return ReturnType;
            yield return Body;
        }
    }
}

public sealed record DefinitionListSyntax(SourceLocation Location, ImmutableArray<DefinitionParameterSyntax> Items)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Items)
                yield return child;
        }
    }
}

public sealed record DefinitionParameterSyntax(SourceLocation Location, SyntaxToken Name, SyntaxNode? Value)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Value is not null)
                yield return Value;
        }
    }
}

public sealed record AspectApplicationSyntax(SourceLocation Location, SyntaxToken Name, ImmutableArray<ExpressionSyntax> Arguments)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Arguments)
                yield return child;
        }
    }
}

public sealed record AspectListSyntax(SourceLocation Location, ImmutableArray<AspectApplicationSyntax> Applications)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Applications)
                yield return child;
        }
    }
}

public sealed record ParameterSyntax(SourceLocation Location, SyntaxToken? Name, SyntaxToken? Voidable, TypeSyntax Type)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Type;
        }
    }
}

public sealed record FunctionSyntax(SourceLocation Location, SyntaxToken Name, DefinitionListSyntax? Parameters, ImmutableArray<ParameterSyntax> Arguments, TypeSyntax ReturnType, BlockSyntax? Body, AssemblyBodySyntax? Assembly)
    : DeclarationSyntax(Location)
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
            if (Body is not null)
                yield return Body;
            if (Assembly is not null)
                yield return Assembly;
        }
    }
}

public sealed record ConstructorSyntax(SourceLocation Location, ImmutableArray<ParameterSyntax> Parameters, BlockSyntax Body)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Parameters)
                yield return child;
            yield return Body;
        }
    }
}

public sealed record SignalSyntax(SourceLocation Location, SyntaxToken Name, DefinitionListSyntax Parameters, ImmutableArray<ParameterSyntax> Arguments)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Parameters;
            foreach (var child in Arguments)
                yield return child;
        }
    }
}

public sealed record ConstantSyntax(SourceLocation Location, SyntaxToken Name, DefinitionListSyntax? Parameters, TypeSyntax? Type, ExpressionSyntax? Value)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Parameters is not null)
                yield return Parameters;
            if (Type is not null)
                yield return Type;
            if (Value is not null)
                yield return Value;
        }
    }
}

public sealed record FieldSyntax(SourceLocation Location, SyntaxToken Name, ImmutableArray<SyntaxToken> Qualifiers, DefinitionListSyntax? Parameters, TypeSyntax? Type, ExpressionSyntax? Value)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Parameters is not null)
                yield return Parameters;
            if (Type is not null)
                yield return Type;
            if (Value is not null)
                yield return Value;
        }
    }
}

public sealed record ModifiedDeclarationSyntax(SourceLocation Location, SyntaxToken Modifier, DeclarationSyntax Declaration)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Declaration;
        }
    }
}

public sealed record PaddingSyntax(SourceLocation Location, ExpressionSyntax Count)
    : DeclarationSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Count;
        }
    }
}

public sealed record ErrorDeclarationSyntax(SourceLocation Location, SyntaxToken Unexpected)
    : DeclarationSyntax(Location);
