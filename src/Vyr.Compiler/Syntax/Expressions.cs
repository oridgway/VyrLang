// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

public sealed record NameSyntax(SourceLocation Location, SyntaxToken Name)
    : ExpressionSyntax(Location);

public sealed record LiteralSyntax(SourceLocation Location, SyntaxToken Token)
    : ExpressionSyntax(Location);

public sealed record MarkerSyntax(SourceLocation Location, SyntaxToken Token)
    : ExpressionSyntax(Location);

public sealed record MissingExpressionSyntax(SourceLocation Location)
    : ExpressionSyntax(Location);

public sealed record UnarySyntax(SourceLocation Location, SyntaxToken Operator, ExpressionSyntax Operand)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Operand;
        }
    }
}

public sealed record BinarySyntax(SourceLocation Location, ExpressionSyntax Left, SyntaxToken Operator, ExpressionSyntax Right)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Left;
            yield return Right;
        }
    }
}

public sealed record ConditionalSyntax(SourceLocation Location, ExpressionSyntax Condition, ExpressionSyntax WhenTrue, ExpressionSyntax WhenFalse)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Condition;
            yield return WhenTrue;
            yield return WhenFalse;
        }
    }
}

public sealed record CastSyntax(SourceLocation Location, ExpressionSyntax Operand, TypeSyntax Type)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Operand;
            yield return Type;
        }
    }
}

public sealed record ParenthesizedSyntax(SourceLocation Location, ExpressionSyntax Expression)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Expression;
        }
    }
}

public sealed record TypeQualifierSyntax(SourceLocation Location, TypeSyntax Type)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Type;
        }
    }
}

public sealed record MemberSyntax(SourceLocation Location, ExpressionSyntax Receiver, SyntaxToken Name)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Receiver;
        }
    }
}

public sealed record InvocationSyntax(SourceLocation Location, ExpressionSyntax Callee, ImmutableArray<ExpressionSyntax> Arguments)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Callee;
            foreach (var child in Arguments)
                yield return child;
        }
    }
}

public sealed record SelectionSyntax(SourceLocation Location, ExpressionSyntax Receiver, ExpressionSyntax Index)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Receiver;
            yield return Index;
        }
    }
}

public sealed record RangeSyntax(SourceLocation Location, ExpressionSyntax? Start, ExpressionSyntax? End)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Start is not null)
                yield return Start;
            if (End is not null)
                yield return End;
        }
    }
}

public sealed record ArrayLiteralSyntax(SourceLocation Location, ImmutableArray<ExpressionSyntax> Elements)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Elements)
                yield return child;
        }
    }
}

public sealed record CompositeLiteralSyntax(SourceLocation Location, ImmutableArray<CompositeItemSyntax> Fields)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Fields)
                yield return child;
        }
    }
}

public sealed record CompositeItemSyntax(SourceLocation Location, SyntaxToken Name, ExpressionSyntax Value)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Value;
        }
    }
}

public sealed record NewSyntax(SourceLocation Location, DefinitionListSyntax? Parameters, TypeSyntax Type, ImmutableArray<ExpressionSyntax> Arguments, AcquisitionSyntax? Acquisition)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Parameters is not null)
                yield return Parameters;
            yield return Type;
            foreach (var child in Arguments)
                yield return child;
            if (Acquisition is not null)
                yield return Acquisition;
        }
    }
}

public sealed record AcquisitionSyntax(SourceLocation Location, ExpressionSyntax Provider, HandlerSyntax? Failure)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Provider;
            if (Failure is not null)
                yield return Failure;
        }
    }
}

public sealed record MappingSyntax(SourceLocation Location, SyntaxToken Mode, SyntaxToken? Volatile, TypeSyntax Type, ExpressionSyntax Address, ExpressionSyntax? Count)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Type;
            yield return Address;
            if (Count is not null)
                yield return Count;
        }
    }
}

public sealed record HandledSyntax(SourceLocation Location, ExpressionSyntax Operand, ImmutableArray<HandlerSyntax> Handlers)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Operand;
            foreach (var child in Handlers)
                yield return child;
        }
    }
}

public sealed record HandlerSyntax(SourceLocation Location, SyntaxToken Keyword, SyntaxToken? Binding, BlockSyntax Body)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Body;
        }
    }
}

public sealed record AtomicSyntax(SourceLocation Location, TypeSyntax? Type, SyntaxToken Operation, ImmutableArray<ExpressionSyntax> Arguments)
    : ExpressionSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Type is not null)
                yield return Type;
            foreach (var child in Arguments)
                yield return child;
        }
    }
}

public sealed record PanicSyntax(SourceLocation Location, SyntaxToken Message)
    : ExpressionSyntax(Location);
