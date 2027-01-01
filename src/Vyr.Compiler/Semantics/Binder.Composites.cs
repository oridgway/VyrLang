// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private BoundExpression BindNominalMember(MemberSyntax syntax, NominalTypeSymbol nominal)
    {
        string name = Text(syntax.Name);
        if (name is "SIZE" or "ALIGNMENT")
        {
            if (!EnsureRepresentation(nominal, syntax.Location))
                return new BoundError(syntax.Location, Error);
            var representation = _types.Representation(nominal.Type);
            return Literal(syntax.Location, new(_types["usize"],
                (ulong)(name == "SIZE" ? representation.Size : representation.Alignment)));
        }

        if (nominal.Members.GetValueOrDefault(name) is not ConstantSymbol constant)
            return Fail(syntax, $"'{name}' is not a type-qualified constant of '{nominal.Name}'.");
        if (nominal.Type.Kind == PrimitiveKind.Enum && constant.Value is null)
        {
            // Earlier values of this enum are already available while resolving
            // its member list. A later value will fail the declaration-order check.
            if (_constantPosition is { } position && ReferenceEquals(constant.Location.Source, _tree.Source) &&
                constant.Location.Span.Start >= position)
                return UseConstant(syntax, constant);
            if (!EnsureEnumValues(nominal, syntax.Location))
                return new BoundError(syntax.Location, Error);
        }
        return UseConstant(syntax, constant);
    }

    private BoundExpression BindOffsetOf(InvocationSyntax syntax, NominalTypeSymbol nominal)
    {
        if (syntax.Arguments is not [NameSyntax name] ||
            nominal.Members.GetValueOrDefault(Text(name.Name)) is not CompositeField field)
            return Fail(syntax, "offsetOf requires one directly declared stored field name.");
        if (!name.Name.IsMissing)
            _model.RecordReference(field, new SourceLocation(_tree.Source, name.Name.Span));
        if (!EnsureRepresentation(nominal, syntax.Location))
            return new BoundError(syntax.Location, Error);
        return Literal(syntax.Location, new(_types["usize"], (ulong)field.Offset));
    }

    private BoundExpression BindStoredField(MemberSyntax syntax, ExpressionSyntax receiver, string member, BoundExpression? alreadyBound = null)
    {
        var operand = alreadyBound ?? BindExpression(receiver, storagePath: true);
        if (operand.Type == Error)
            return operand;
        if (!operand.Type.IsComposite)
            return Fail(syntax, "Only a composite value can select this stored field.");
        var nominal = operand.Type.Nominal!;
        if (nominal.Members.GetValueOrDefault(member) is not CompositeField field)
            return Fail(syntax, $"'{member}' is not a stored field of '{nominal.Name}'.");
        if (!syntax.Name.IsMissing)
            _model.RecordReference(field, new SourceLocation(_tree.Source, syntax.Name.Span));
        if (!EnsureRepresentation(nominal, syntax.Location))
            return new BoundError(syntax.Location, Error);

        var path = GetStoragePath(operand);
        return new BoundCompositeField(syntax.Location, operand, field, nominal.ExactLayout || path.Layout,
            path.Addressable,
            field.IsReadonly || path.Readonly,
            field.IsVolatile || path.Volatile)
        {
            Constant = operand.Constant is { Fields.IsDefault: false } value ? value.Fields[field.Index] : null,
        };
    }

    private BoundExpression BindCompositeLiteral(CompositeLiteralSyntax syntax, PrimitiveType? expected)
    {
        if (expected?.IsComposite != true || expected.Nominal?.ErrorIdentifier is not null)
            return Fail(syntax, "A composite literal requires a nominal type or layout context.");
        var nominal = expected.Nominal!;
        if (!EnsureRepresentation(nominal, syntax.Location))
            return new BoundError(syntax.Location, Error);
        var seen = new HashSet<CompositeField>();
        var values = ImmutableArray.CreateBuilder<BoundFieldInitializer>();
        foreach (var item in syntax.Fields)
        {
            string name = Text(item.Name);
            if (nominal.Members.GetValueOrDefault(name) is not CompositeField field)
            {
                Report(item.Location, $"'{name}' is not a stored field of '{nominal.Name}'.");
                BindExpression(item.Value);
                continue;
            }
            if (!item.Name.IsMissing)
                _model.RecordReference(field, new SourceLocation(_tree.Source, item.Name.Span));

            var value = BindExpression(item.Value, field.Type, storagePath: Unwrap(item.Value) is ArrayLiteralSyntax or CompositeLiteralSyntax);
            if (!seen.Add(field))
                Report(item.Location, $"Duplicate initializer for field '{name}'.");
            else
                values.Add(new(field, value));
        }

        foreach (var field in nominal.Fields)
        {
            if (seen.Contains(field))
                continue;
            if (EnsureDefault(field, syntax.Location) && field.Default is { } value)
                values.Add(new(field, Literal(syntax.Location, value)));
            else
                Report(syntax.Location, $"Missing initializer for field '{field.Name}'.");
        }

        var fields = values.ToImmutable();
        ConstantValue? constant = fields.Length == nominal.Fields.Length && fields.All(field => field.Value.Constant is not null)
            ? new(expected, 0, Fields: [.. fields.OrderBy(field => field.Field.Index).Select(field => field.Value.Constant!.Value)])
            : null;
        return new BoundCompositeLiteral(syntax.Location, expected, fields) { Constant = constant };
    }
}
