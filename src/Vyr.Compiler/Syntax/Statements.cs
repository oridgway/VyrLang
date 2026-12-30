// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

public sealed record BlockSyntax(SourceLocation Location, ImmutableArray<SyntaxNode> Statements)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Statements)
                yield return child;
        }
    }
}

public sealed record VariableSyntax(SourceLocation Location, SyntaxToken Name, ImmutableArray<SyntaxToken> Qualifiers, DefinitionListSyntax? Parameters, TypeSyntax? Type, ExpressionSyntax? Initializer, AcquisitionSyntax? Acquisition)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            if (Parameters is not null)
                yield return Parameters;
            if (Type is not null)
                yield return Type;
            if (Initializer is not null)
                yield return Initializer;
            if (Acquisition is not null)
                yield return Acquisition;
        }
    }
}

public sealed record AssignmentSyntax(SourceLocation Location, ExpressionSyntax Target, ExpressionSyntax Value)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Target;
            yield return Value;
        }
    }
}

public sealed record ExpressionStatementSyntax(SourceLocation Location, ExpressionSyntax Expression)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Expression;
        }
    }
}

public sealed record IfSyntax(SourceLocation Location, ExpressionSyntax Condition, BlockSyntax Then, StatementSyntax? Else)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Condition;
            yield return Then;
            if (Else is not null)
                yield return Else;
        }
    }
}

public sealed record SwitchSyntax(SourceLocation Location, ExpressionSyntax Value, ImmutableArray<SwitchArmSyntax> Arms)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Value;
            foreach (var child in Arms)
                yield return child;
        }
    }
}

public sealed record SwitchArmSyntax(SourceLocation Location, SyntaxToken Keyword, ImmutableArray<ExpressionSyntax> Values, BlockSyntax Body)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Values)
                yield return child;
            yield return Body;
        }
    }
}

public sealed record WhileSyntax(SourceLocation Location, ExpressionSyntax Condition, BlockSyntax Body)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Condition;
            yield return Body;
        }
    }
}

public sealed record ForSyntax(SourceLocation Location, StatementSyntax Initializer, ExpressionSyntax Condition, StatementSyntax Update, BlockSyntax Body)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Initializer;
            yield return Condition;
            yield return Update;
            yield return Body;
        }
    }
}

public sealed record TransferSyntax(SourceLocation Location, SyntaxToken Keyword, ExpressionSyntax? Value)
    : StatementSyntax(Location)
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

public sealed record ConstructSyntax(SourceLocation Location, SyntaxToken Keyword, SyntaxToken? Field, ImmutableArray<ExpressionSyntax> Arguments)
    : StatementSyntax(Location)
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

public sealed record ReleaseSyntax(SourceLocation Location, ExpressionSyntax Target, ExpressionSyntax Provider)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Target;
            yield return Provider;
        }
    }
}

public sealed record DeferSyntax(SourceLocation Location, StatementSyntax Action)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Action;
        }
    }
}

public sealed record AssertionSyntax(SourceLocation Location, ExpressionSyntax Condition, SyntaxToken? Message)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Condition;
        }
    }
}

public sealed record IterationSyntax(SourceLocation Location, ExpressionSyntax Receiver, SyntaxToken? Index, SyntaxToken? Mode, SyntaxToken Element, BlockSyntax Body)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            yield return Receiver;
            yield return Body;
        }
    }
}

public sealed record InlineAssemblySyntax(SourceLocation Location, ImmutableArray<AssemblyClauseSyntax> Clauses, AssemblyBodySyntax Body)
    : StatementSyntax(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Clauses)
                yield return child;
            yield return Body;
        }
    }
}

public sealed record AssemblyClauseSyntax(SourceLocation Location, SyntaxToken Keyword, ImmutableArray<AssemblyOperandSyntax> Operands, ImmutableArray<SyntaxToken> Clobbers)
    : SyntaxNode(Location)
{
    public override IEnumerable<SyntaxNode> Children
    {
        get
        {
            foreach (var child in Operands)
                yield return child;
        }
    }
}

public sealed record AssemblyOperandSyntax(SourceLocation Location, SyntaxToken Name, ExpressionSyntax Value)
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

public sealed record AssemblyBodySyntax(SourceLocation Location, SyntaxToken Open, RawAssemblyBody? Raw)
    : SyntaxNode(Location);

public sealed record ErrorStatementSyntax(SourceLocation Location, SyntaxToken Unexpected)
    : StatementSyntax(Location);
