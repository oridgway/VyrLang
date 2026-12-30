// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private static PrimitiveType Present(PrimitiveType type) => type.PresentType ?? type;

    private PrimitiveType ResolveSlotType(TypeSyntax syntax, bool voidable)
    {
        var type = ResolveType(syntax);
        if (!voidable || type == Error)
            return type;
        if (type.Kind == PrimitiveKind.ObjectReference || type.Nominal?.ErrorIdentifier is not null)
            return _types.Voidable(type, syntax.Location);
        Report(syntax.Location, "A voidable slot or parameter requires an object reference or complete error type.");
        return Error;
    }

    private PrimitiveType ResolveVoidableResult(PrimitiveType type, SourceLocation location)
    {
        if (type == Error)
            return Error;
        if (type.Kind is PrimitiveKind.Void or PrimitiveKind.Never)
        {
            Report(location, "A voidable callable requires a value result type.");
            return Error;
        }
        return EnsureStoredRepresentation(type, location) ? _types.Voidable(type, location) : Error;
    }

    private BoundExpression BindAbsence(MarkerSyntax syntax, PrimitiveType? expected) =>
        expected?.PresentType is not null
            ? Literal(syntax.Location, new(expected, 0))
            : Fail(syntax, "An absence marker requires an explicit voidable value context.");

    private BoundExpression BindPresenceTest(BinarySyntax syntax, bool leftAbsent, bool rightAbsent)
    {
        if (leftAbsent == rightAbsent || syntax.Operator.Kind is not (TokenKind.EqualsEquals or TokenKind.BangEquals))
            return Fail(syntax, "An absence comparison requires exactly one void marker.");
        var source = BindExpression(leftAbsent ? syntax.Right : syntax.Left);
        if (source.Type.PresentType is null)
            return Fail(syntax, "An absence comparison requires a potentially absent value.");
        bool negated = syntax.Operator.Kind == TokenKind.BangEquals;
        return new BoundPresenceTest(syntax.Location, Boolean, source, negated);
    }

    private BoundExpression LiftPresent(BoundExpression expression, PrimitiveType target)
    {
        if (target.Kind == PrimitiveKind.ObjectReference)
            return new BoundConversion(expression.Location, target, expression, ConversionKind.Identity)
            {
                Constant = expression.Constant is { } reference ? reference with { Type = target } : null,
            };
        return new BoundOptionalValue(expression.Location, target, expression)
        {
            Constant = expression.Constant is { } constant
                ? new(target, 0, Fields: [new(Boolean, 1), constant]) : null,
        };
    }
}
