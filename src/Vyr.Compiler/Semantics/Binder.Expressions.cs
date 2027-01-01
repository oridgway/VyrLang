// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private BoundExpression BindExpression(ExpressionSyntax input, PrimitiveType? expected = null, bool storagePath = false, bool stringCopy = true, bool preserveAccess = false, bool returning = false)
    {
        var syntax = Unwrap(input);
        if (++_depth > 220)
        {
            _depth--;
            return Fail(syntax, "Expression exceeds the C-004 binding depth limit.");
        }
        try
        {
            var bound = syntax switch
            {
                LiteralSyntax literal => BindLiteral(literal, expected?.PresentType ?? expected),
                MarkerSyntax { Token.Kind: TokenKind.VoidKeyword } marker => BindAbsence(marker, expected),
                NameSyntax name => BindName(name),
                NewSyntax creation => BindNewObject(creation),
                HandledSyntax handler => BindHandledCall(handler),
                UnarySyntax unary => BindUnary(unary, expected),
                BinarySyntax binary => BindBinary(binary, expected),
                ConditionalSyntax conditional => BindConditional(conditional, expected),
                CastSyntax cast => BindCast(cast),
                MemberSyntax member => BindMember(member),
                MappingSyntax mapping => BindMapping(mapping),
                SelectionSyntax selection => BindIndex(selection),
                ArrayLiteralSyntax array => BindArrayLiteral(array, expected),
                CompositeLiteralSyntax literal => BindCompositeLiteral(literal, expected),
                InvocationSyntax invocation => BindCall(invocation),
                AtomicSyntax atomic => BindAtomic(atomic),
                PanicSyntax panic => new BoundPanic(panic.Location, _types["never"], panic.Message.DecodedText!),
                _ => UnsupportedExpression(syntax),
            };
            bool designatesStorage = storagePath || input is ParenthesizedSyntax && bound is BoundMappedReference;
            if (bound.Type.Kind == PrimitiveKind.Binding && expected?.Kind != PrimitiveKind.Binding &&
                !preserveAccess && designatesStorage)
                bound = new BoundDereference(bound.Location, bound.Type.Element!, bound);
            if (!storagePath && bound.Type.Kind == PrimitiveKind.RawStorage)
                return Fail(syntax, "A raw reservation is not a value.");
            if (!storagePath && bound is BoundObjectField { Embedded: true, Type.Kind: PrimitiveKind.Array })
                return Fail(syntax, "An embedded array cannot be copied as a value.");
            if (!storagePath && bound.Type.Kind != PrimitiveKind.Binding)
                ValidateStorageOperation(bound);
            if (bound is BoundObjectField { Field.Type.Kind: PrimitiveKind.Binding } field && expected?.Kind != PrimitiveKind.Binding)
                bound = new BoundDereference(field.Location, field.Type.Element!, field);
            if (stringCopy && expected?.Kind == PrimitiveKind.String && IsCharacterSequence(bound.Type))
                return BindStringCopy(syntax, bound, expected);
            if (expected?.PresentType is { } present && bound.Type != Error)
            {
                if (bound.Type == present || IsReferenceConversion(bound.Type, present))
                    return LiftPresent(bound, expected);
                if (present.Kind == PrimitiveKind.ObjectReference && bound.Type.PresentType is { } underlying &&
                    IsReferenceConversion(underlying, present))
                    return LiftPresent(bound, expected);
                if (bound.Type == expected && syntax is not MarkerSyntax)
                {
                    if (returning && present.Kind != PrimitiveKind.ObjectReference)
                        return Fail(syntax, "A potentially absent value requires explicit resolution here.");
                    if (present.Nominal?.ErrorIdentifier is not null &&
                        (returning || bound is not (BoundRead or BoundObjectField)))
                        return Fail(syntax, "A potentially absent error requires explicit resolution here.");
                }
            }
            if (expected is not null && expected != Error && bound.Type != Error && bound.Type != expected)
            {
                if (IsReferenceConversion(bound.Type, expected))
                    return new BoundConversion(bound.Location, expected, bound, ConversionKind.Identity);
                return Fail(syntax, $"Expected '{expected}', found '{bound.Type}'. An explicit conversion may be required.");
            }
            _model.RecordType(bound.Location, bound.Type);
            return bound;
        }
        finally
        {
            if (syntax is InvocationSyntax or NewSyntax or HandledSyntax or ConditionalSyntax)
                _rawMappings.Clear();
            _depth--;
        }
    }

    private BoundExpression BindLiteral(LiteralSyntax literal, PrimitiveType? expected, bool negativeInteger = false)
    {
        var token = literal.Token;
        if (expected == Error)
            return new BoundError(literal.Location, Error);
        switch (token.Kind)
        {
            case TokenKind.TrueKeyword:
            case TokenKind.FalseKeyword:
                return Literal(literal.Location, new(Boolean, token.Kind == TokenKind.TrueKeyword ? 1UL : 0UL));
            case TokenKind.TextLiteral:
                if (expected?.Kind == PrimitiveKind.String)
                    return BindStringLiteral(literal, expected);
                if (expected != _types["char"])
                    return Fail(literal, "Text requires char context in C-004.");
                if (Rune.DecodeFromUtf16(token.DecodedText, out var rune, out int units) != System.Buffers.OperationStatus.Done ||
                    units != token.DecodedText!.Length)
                    return Fail(literal, "A char literal requires exactly one Unicode scalar.");
                return Literal(literal.Location, new(expected, (ulong)rune.Value));
        }

        if (expected is null)
            return Fail(literal, "Numeric literal has no type context.");
        string digits = Text(token).Replace("_", "", StringComparison.Ordinal);
        if (token.Kind == TokenKind.IntegerLiteral)
        {
            var integer = ConstantEvaluator.ReadInteger(digits);
            if (negativeInteger)
                integer = -integer;
            if (expected.IsInteger || expected.Kind == PrimitiveKind.Address)
            {
                if (!_constants.Fits(expected, integer))
                    return Fail(literal, $"Integer literal is not representable as '{expected}'.");
                return Literal(literal.Location, _constants.Integer(expected, integer));
            }
            if (expected.Kind == PrimitiveKind.Float && _constants.TryFloatLiteral(expected,
                integer.ToString(System.Globalization.CultureInfo.InvariantCulture), !integer.IsZero, out var rounded))
                return Literal(literal.Location, rounded);
        }
        else if (expected.Kind == PrimitiveKind.Float)
        {
            int exponent = digits.AsSpan().IndexOfAny('e', 'E');
            var mantissa = exponent < 0 ? digits.AsSpan() : digits.AsSpan(0, exponent);
            bool nonzero = mantissa.IndexOfAnyInRange('1', '9') >= 0;
            if (_constants.TryFloatLiteral(expected, digits, nonzero, out var value))
                return Literal(literal.Location, value);
        }
        return Fail(literal, $"Numeric literal is not representable in '{expected}' context.");
    }

    private BoundExpression BindName(NameSyntax name)
    {
        if (name.Name.Kind == TokenKind.ThisKeyword)
            return !_beforeSuper && _method?.Receiver is { } receiver ? new BoundRead(name.Location, receiver)
                : Fail(name, "this requires an instance member and completed base construction.");
        var spelling = Text(name.Name);
        var symbol = _scope.Find(spelling) ?? _module.GetValueOrDefault(spelling);
        if (symbol is not null)
            _model.RecordReference(symbol, name.Location);
        return symbol switch
        {
            VariableSymbol variable => ReadVariable(name.Location, variable),
            ConstantSymbol constant => UseConstant(name, constant),
            _ => Fail(name, $"'{spelling}' does not name a local, parameter or module constant."),
        };
    }

    private BoundExpression UseConstant(ExpressionSyntax expression, ConstantSymbol symbol)
    {
        if (_constantPosition is { } current && ReferenceEquals(symbol.Location.Source, _tree.Source) &&
            symbol.Location.Span.Start >= current)
            return Fail(expression, $"Constant '{symbol.Name}' must be declared before this initializer (including skipped operands).");
        if (symbol.Value is null && !_blockedConstants.Contains(symbol) && _constantIndex.TryGetValue(symbol, out var declaration))
            ResolveConstant(declaration);
        if (symbol.Value is not { } value)
            return Fail(expression, $"Constant '{symbol.Name}' has no valid value.");
        return new BoundConstant(expression.Location, symbol, value.Type) { Constant = value };
    }

    private BoundExpression BindUnary(UnarySyntax syntax, PrimitiveType? expected)
    {
        var op = syntax.Operator.Kind;
        if (op is TokenKind.ViewKeyword or TokenKind.WritableKeyword)
            return BindAccess(syntax, expected);
        if (op == TokenKind.AddrKeyword)
            return BindAddress(syntax);
        var type = op == TokenKind.Bang ? Boolean : Probe(syntax.Operand) ?? expected;

        if (op == TokenKind.Minus && type?.IsInteger == true &&
            Unwrap(syntax.Operand) is LiteralSyntax { Token.Kind: TokenKind.IntegerLiteral } literal)
        {
            var negative = BindLiteral(literal, type, negativeInteger: true);
            return negative.Constant is { } signedValue ? Literal(syntax.Location, signedValue) : new BoundError(syntax.Location, Error);
        }

        var operand = BindExpression(syntax.Operand, type);
        if (operand.Type == Error)
            return new BoundError(syntax.Location, Error);
        bool allowed = op switch
        {
            TokenKind.Plus or TokenKind.Minus => operand.Type.IsNumeric,
            TokenKind.Tilde => operand.Type.IsInteger,
            TokenKind.Bang => operand.Type == Boolean,
            _ => false,
        };
        if (!allowed)
            return Fail(syntax, $"Unary operator is not defined for '{operand.Type}'.");
        return new BoundUnary(syntax.Location, operand.Type, op, operand)
        {
            Constant = operand.Constant is { Address: null } value ? _constants.Unary(op, value) : null,
        };
    }

    private BoundExpression BindBinary(BinarySyntax syntax, PrimitiveType? expected)
    {
        bool leftAbsent = Unwrap(syntax.Left) is MarkerSyntax { Token.Kind: TokenKind.VoidKeyword };
        bool rightAbsent = Unwrap(syntax.Right) is MarkerSyntax { Token.Kind: TokenKind.VoidKeyword };
        if (leftAbsent || rightAbsent)
            return BindPresenceTest(syntax, leftAbsent, rightAbsent);

        var op = syntax.Operator.Kind;
        bool comparison = IsComparison(op);
        bool logical = op is TokenKind.AmpersandAmpersand or TokenKind.PipePipe;
        var lhs = Probe(syntax.Left);
        var rhs = Probe(syntax.Right);

        var context = logical ? Boolean : lhs ?? rhs ?? (comparison ? null : expected);
        // Address arithmetic is directional; offsets are distinct nominal types.
        var left = BindExpression(syntax.Left, context, stringCopy: false);
        var rightContext = left.Type == _types["address"] && op is TokenKind.Plus or TokenKind.Minus
            ? rhs ?? (op == TokenKind.Minus && expected == _types["isize"] ? _types["address"] : _types["usize"])
            : left.Type == Error ? context : left.Type;
        var right = BindExpression(syntax.Right, rightContext, stringCopy: false);

        if (left.Type == Error || right.Type == Error)
            return new BoundError(syntax.Location, Error);
        if (left.Type.PresentType is not null || right.Type.PresentType is not null)
            return Fail(syntax, "Potentially absent operands require explicit resolution.");

        if (left.Type.Nominal?.ErrorIdentifier is not null && right.Type == left.Type &&
            op is TokenKind.EqualsEquals or TokenKind.BangEquals)
        {
            bool negated = op == TokenKind.BangEquals;
            return new BoundErrorComparison(syntax.Location, Boolean, left, right, negated)
            {
                Constant = left.Constant is { } first && right.Constant is { } second
                    ? new(Boolean, first.Fields.SequenceEqual(second.Fields) != negated ? 1UL : 0UL) : null,
            };
        }
        var type = left.Type;
        if (type.Kind == PrimitiveKind.Address && op is TokenKind.Plus or TokenKind.Minus)
        {
            if (op == TokenKind.Minus && right.Type == type)
                type = _types["isize"];
            else if (right.Type != _types["usize"] && right.Type != _types["isize"])
                return Fail(syntax, "Address arithmetic requires a usize or isize byte offset.");
        }
        else
        {
            if (left.Type != right.Type)
                return Fail(syntax, "Binary operands require identical types.");
            bool allowed = op switch
            {
                TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash => type.IsNumeric,
                TokenKind.Percent or TokenKind.Ampersand or TokenKind.Pipe or TokenKind.Caret or
                    TokenKind.ShiftLeft or TokenKind.ShiftRight => type.IsInteger,
                TokenKind.AmpersandAmpersand or TokenKind.PipePipe => type == Boolean,
                TokenKind.EqualsEquals or TokenKind.BangEquals => type.IsNumeric ||
                    type.Kind is PrimitiveKind.Boolean or PrimitiveKind.Char or PrimitiveKind.Address or PrimitiveKind.PanicReason or PrimitiveKind.Enum,
                _ => type.IsNumeric || type.Kind is PrimitiveKind.Char or PrimitiveKind.Address,
            };
            if (!allowed)
                return Fail(syntax, $"Binary operator is not defined for '{type}'.");
        }

        if (right.Constant is { Address: null } r && _constants.InvalidRight(op, left.Type, r) is { } error)
            return Fail(syntax, error);
        var result = comparison ? Boolean : type;
        return new BoundBinary(syntax.Location, result, op, left, right)
        {
            Constant = left.Constant is { } lc && right.Constant is { } rc
                ? FoldAddressBinary(op, result, lc, rc) : null,
        };
    }

    private BoundExpression BindConditional(ConditionalSyntax syntax, PrimitiveType? expected)
    {
        var condition = BindExpression(syntax.Condition, Boolean);
        var first = Probe(syntax.WhenTrue);
        var second = Probe(syntax.WhenFalse);
        var type = first ?? second ?? expected;
        if (first?.Class is not null && second?.Class is not null)
        {
            if (expected?.Class is not null && IsReferenceConversion(first, expected) && IsReferenceConversion(second, expected))
                type = expected;
            else if (IsReferenceConversion(first, second) && !second.Class.IsInterface)
                type = second;
            else if (!IsReferenceConversion(second, first) || first.Class.IsInterface && first != second)
                return Fail(syntax, "Conditional object arms require an ancestor or an explicit compatible reference context.");
        }
        var yes = BindExpression(syntax.WhenTrue, type, stringCopy: false);
        var no = BindExpression(syntax.WhenFalse, type ?? yes.Type, stringCopy: false);
        if (yes.Type == Error || no.Type == Error || condition.Type == Error)
            return new BoundError(syntax.Location, Error);
        if (yes.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never or PrimitiveKind.PanicInfo or PrimitiveKind.Slice)
            return Fail(syntax, "Conditional arms must produce eligible values.");
        return new BoundConditional(syntax.Location, yes.Type, condition, yes, no)
        {
            Constant = condition.Constant is { } choice && yes.Constant is { } a && no.Constant is { } b
                ? choice.Boolean ? a : b : null,
        };
    }

    private BoundExpression BindCast(CastSyntax syntax)
    {
        var to = ResolveType(syntax.Type);
        var fallback = to.IsNumeric ? to : to.Kind == PrimitiveKind.Char ? _types["u32"] : to.Nominal?.Underlying;
        var context = to.Class is not null && Unwrap(syntax.Operand) is ConditionalSyntax
            ? to : Probe(syntax.Operand) ?? fallback;
        var from = BindExpression(syntax.Operand, context);
        if (from.Type == Error || to == Error)
            return new BoundError(syntax.Location, Error);
        if (from.Type.Nominal?.IsErrorIdentifier == true && to != _types["u32"] ||
            to.Nominal?.IsErrorIdentifier == true && from.Type != _types["u32"])
            return Fail(syntax, "Error identifiers convert only to or from u32.");
        var conversion = ClassifyCast(from.Type, to);
        if (conversion == ConversionKind.EnumFromInteger && !EnsureEnumValues(to.Nominal!, syntax.Location))
            return new BoundError(syntax.Location, Error);
        if (conversion is null)
            return Fail(syntax, $"Conversion from '{from.Type}' to '{to}' is outside the supported conversion pairs.");
        return Converted(syntax, from, to, conversion.Value);
    }

    private ConversionKind? ClassifyCast(PrimitiveType from, PrimitiveType to) => (from.Kind, to.Kind) switch
    {
        _ when from == to && to.IsNumeric || IsReferenceConversion(from, to) => ConversionKind.Identity,
        _ when from.IsInteger && to.IsInteger => ConversionKind.Integer,
        _ when from.Kind is PrimitiveKind.Enum or PrimitiveKind.PanicReason && to.IsInteger => ConversionKind.Integer,
        _ when from.IsInteger && to.Kind == PrimitiveKind.Enum => ConversionKind.EnumFromInteger,
        _ when from.IsInteger && to.Kind == PrimitiveKind.Float => ConversionKind.IntToFloat,
        _ when from.IsInteger && to.Kind == PrimitiveKind.Char => ConversionKind.ToChar,
        _ when from.Kind == PrimitiveKind.Char && to.IsInteger => ConversionKind.Integer,
        _ when from.Kind == PrimitiveKind.Float && to.IsInteger => ConversionKind.FloatToInt,
        (PrimitiveKind.Float, PrimitiveKind.Float) => ConversionKind.Float,
        _ when from == _types["address"] && to == _types["usize"] ||
               from == _types["usize"] && to == _types["address"] => ConversionKind.Identity,
        _ => null,
    };

    private BoundExpression Converted(ExpressionSyntax syntax, BoundExpression operand, PrimitiveType type, ConversionKind kind)
    {
        ConstantValue? result = null;
        if (operand.Constant is { Address: not null } relocation && kind == ConversionKind.Identity)
            result = relocation with { Type = type };
        else if (operand.Constant is { Address: null } value)
        {
            result = _constants.Convert(kind, value, type);
            if (result is null)
                return Fail(syntax, $"Invalid checked conversion to '{type}'.");
        }
        return new BoundConversion(syntax.Location, type, operand, kind) { Constant = result };
    }

    private BoundExpression BindMember(MemberSyntax syntax)
    {
        if (syntax.Name.IsMissing)
        {
            // Incomplete member access (e.g. `obj.`): preserve receiver type for completion/queries.
            var incompleteReceiver = BindExpression(syntax.Receiver, storagePath: true);
            _model.RecordType(syntax.Receiver.Location, incompleteReceiver.Type);
            return new BoundError(syntax.Location, Error);
        }
        if (FindSignal(syntax.Receiver) is { } access)
        {
            var operation = Text(syntax.Name) switch
            {
                "count" => SignalOperation.Count,
                "capacity" => SignalOperation.Capacity,
                _ => (SignalOperation?)null,
            };
            return operation is { } query
                ? (BoundExpression?)BindSignalAccess(syntax, access, query, []) ?? new BoundError(syntax.Location, Error)
                : Fail(syntax, "Only signal count and capacity are readable properties.");
        }
        if (IsSuper(syntax.Receiver))
            return BindSuperCall(syntax, null);
        if (ErrorIdQualifier(syntax.Receiver) is { } identifier)
            return BindNominalMember(syntax, identifier);
        var receiver = Unwrap(syntax.Receiver);
        var member = Text(syntax.Name);
        if (receiver is TypeQualifierSyntax { Type: CallableTypeSyntax callable })
        {
            var type = ResolveType(callable);
            if (type != Error && TryPrimitiveMember(type, member) is { } representation)
                return Literal(syntax.Location, representation);
            return Fail(syntax, "A callable type qualifier supports only SIZE and ALIGNMENT.");
        }
        if (receiver is TypeQualifierSyntax collection)
        {
            var type = ResolveType(collection.Type);
            return BindCollectionProperty(syntax, type, member, null) ??
                Fail(syntax, "This collection type does not have that property.");
        }
        if (receiver is NameSyntax name)
        {
            string qualifier = Text(name.Name);
            if (qualifier == "MemoryOrder")
                return BindNominalMember(syntax, _memoryOrder.Nominal!);
            if (ErrorType(qualifier) is { } error)
            {
                if (!name.Name.IsMissing)
                    _model.RecordReference(error, new SourceLocation(_tree.Source, name.Name.Span));
                return BindNominalMember(syntax, member is "SIZE" or "ALIGNMENT" ? error : error.ErrorIdentifier!);
            }
            if (_module.GetValueOrDefault(qualifier) is NominalTypeSymbol nominal)
            {
                if (!name.Name.IsMissing)
                    _model.RecordReference(nominal, new SourceLocation(_tree.Source, name.Name.Span));
                return BindNominalMember(syntax, nominal);
            }
            var type = _types.Find(qualifier);
            if (type is not null && TryPrimitiveMember(type, member) is { } value)
                return Literal(syntax.Location, value);
            if (_module.GetValueOrDefault(qualifier) is ClassSymbol owner)
            {
                if (!name.Name.IsMissing)
                    _model.RecordReference(owner, new SourceLocation(_tree.Source, name.Name.Span));
                if (member is "SIZE" or "ALIGNMENT" or "OBJECT_SIZE" or "OBJECT_ALIGNMENT")
                    return BindClassQuery(syntax, owner, member);
                return FindMember(owner, member, syntax.Location, report: true) switch
                {
                    ConstantSymbol constant => RecordAndUse(constant, () => UseConstant(syntax, constant)),
                    StaticFieldSymbol slot => RecordAndUse(slot, () => ReadVariable(syntax.Location, slot)),
                    PropertySymbol property when VisibleAccessor(property.Getter) is { Receiver: null } getter =>
                        RecordAndUse(getter, () => new BoundCall(syntax.Location, getter, [])),
                    MethodSymbol method when !method.IsPanic && MethodReferenceType(method) is { } callableType =>
                        RecordAndUse(method, () => Literal(syntax.Location, new(callableType, 0, method))),
                    _ => Fail(syntax, $"'{qualifier}.{member}' is not an accessible value or eligible method reference."),
                };
                BoundExpression RecordAndUse(Symbol target, Func<BoundExpression> make)
                {
                    _model.RecordReference(target, new SourceLocation(_tree.Source, syntax.Name.Span));
                    return make();
                }
            }
        }
        if (Probe(receiver)?.IsComposite == true)
            return BindStoredField(syntax, receiver, member);
        var receiverType = Probe(receiver);
        int field = member switch { "reason" => 0, "location" => 1, "message" => 2, "messageLength" => 3, _ => -1 };
        if (receiverType == _types["PanicInfo"] && field >= 0)
        {
            var operand = BindExpression(receiver, receiverType);
            return new BoundPanicField(syntax.Location, _types[PanicFieldType(field)], operand, field);
        }
        bool previousQuery = _embeddedQuery;
        _embeddedQuery = member is "LENGTH" or "SIZE" or "ALIGNMENT" &&
            receiver is MemberSyntax { Receiver: NameSyntax { Name.Kind: TokenKind.ThisKeyword } };
        var boundReceiver = BindExpression(receiver, storagePath: true);
        _embeddedQuery = previousQuery;
        if (boundReceiver.Type.Kind == PrimitiveKind.RawStorage)
        {
            var usize = _types["usize"];
            if (member == "SIZE" && boundReceiver is BoundRead { Variable.RequestedCapacity: not null } raw)
                return new BoundRawCapacity(syntax.Location, usize, raw.Variable);
            if (member == "SIZE")
                return Literal(syntax.Location, new(usize, boundReceiver.Type.Extent));
            if (member == "ALIGNMENT")
            {
                int alignment = boundReceiver switch
                {
                    BoundRead read => read.Variable.PlacementAlignment,
                    BoundObjectField rawField => rawField.DeclaringClass?.InstanceFields.FirstOrDefault(item => item.Field == rawField.Field)?.PlacementAlignment ?? 1,
                    _ => 1,
                };
                return Literal(syntax.Location, new(usize, (uint)Math.Max(alignment, 1)));
            }
            return Fail(syntax, "A raw reservation only has SIZE and ALIGNMENT properties.");
        }
        if (boundReceiver.Type.Class is not null)
            return BindInstanceMember(syntax, boundReceiver);
        if (boundReceiver is BoundObjectField { Embedded: true, Type.Kind: PrimitiveKind.Array } array &&
            member is "LENGTH" or "SIZE" or "ALIGNMENT")
        {
            var element = array.Type.Element!.Class!.ObjectRepresentation!.Value;
            ulong value = member switch
            {
                "LENGTH" => array.Type.Extent, "SIZE" => (ulong)(element.Size * array.Type.Extent),
                _ => (ulong)element.Alignment,
            };
            if (RequiresReceiverEvaluation(boundReceiver))
                return new BoundFixedProperty(syntax.Location, _types["usize"], boundReceiver, value);
            return Literal(syntax.Location, new(_types["usize"], value));
        }
        if (BindCollectionProperty(syntax, boundReceiver.Type, member, boundReceiver) is { } propertyValue)
            return propertyValue;
        if (boundReceiver.Type.IsComposite)
            return BindStoredField(syntax, receiver, member, boundReceiver);
        return Fail(syntax, $"Member '{member}' is not available on this receiver.");
    }

    private static string PanicFieldType(int index) => index switch { 0 => "PanicReason", 3 => "usize", _ => "address" };

    private ConstantValue? TryPrimitiveMember(PrimitiveType type, string name)
    {
        if (type.Kind is PrimitiveKind.Void or PrimitiveKind.Never)
            return null;
        var representation = _types.Representation(type);
        if (name is "SIZE" or "ALIGNMENT")
            return new(_types["usize"], (ulong)(name == "SIZE" ? representation.Size : representation.Alignment));
        if (type.IsInteger)
            return name switch
            {
                "MIN" => _constants.Integer(type, _constants.Minimum(type)),
                "MAX" => _constants.Integer(type, _constants.Maximum(type)),
                _ => null,
            };
        if (type.Kind == PrimitiveKind.PanicReason)
        {
            int reason = Array.IndexOf(PanicReasons, name);
            return reason >= 0 ? new(type, (ulong)reason) : null;
        }
        if (type.Kind != PrimitiveKind.Float)
            return null;
        bool single = representation.ValueBits == 32;
        return name switch
        {
            "MIN" => new(type, single ? 0xff7fffffUL : 0xffefffffffffffffUL),
            "MAX" => new(type, single ? 0x7f7fffffUL : 0x7fefffffffffffffUL),
            "MIN_POSITIVE" => new(type, 1),
            "MIN_NORMAL" => new(type, single ? 0x00800000UL : 0x0010000000000000UL),
            "EPSILON" => new(type, single ? 0x34000000UL : 0x3cb0000000000000UL),
            "INFINITY" => new(type, single ? 0x7f800000UL : 0x7ff0000000000000UL),
            "NAN" => new(type, single ? 0x7fc00000UL : 0x7ff8000000000000UL),
            _ => null,
        };
    }

    private static readonly string[] PanicReasons =
        ["Unknown", "Explicit", "DivisionByZero", "InvalidShift", "InvalidConversion", "IndexOutOfBounds",
         "InvalidRange", "InvalidSliceMapping", "StringCapacityExceeded", "SignalMutationDuringDispatch", "SignalDepthOverflow"];

    private BoundExpression BindCall(InvocationSyntax syntax, bool allowFailure = false)
    {
        if (Unwrap(syntax.Callee) is MemberSyntax signalMember && FindSignal(signalMember.Receiver) is { } signal)
            return BindSignalCall(syntax, signalMember, signal, allowFailure);
        if (Unwrap(syntax.Callee) is MemberSyntax identifier && ErrorIdQualifier(identifier.Receiver) is { } id)
            return Text(identifier.Name) == "canCast" ? BindIntrinsic(syntax, "canCast", id.Type) :
                Fail(syntax, "An error identifier type supports only canCast as an invocation.");
        if (Unwrap(syntax.Callee) is NameSyntax error && ErrorType(Text(error.Name)) is { } constructed)
            return BindErrorValue(syntax, constructed, null);
        if (Unwrap(syntax.Callee) is MemberSyntax errorMember && Unwrap(errorMember.Receiver) is NameSyntax qualifierName &&
            ErrorType(Text(qualifierName.Name)) is { } qualifiedError)
            return BindErrorValue(syntax, qualifiedError, Text(errorMember.Name));
        if (Unwrap(syntax.Callee) is MemberSyntax super && IsSuper(super.Receiver))
            return BindSuperCall(super, syntax, allowFailure);
        if (Unwrap(syntax.Callee) is MemberSyntax member && Unwrap(member.Receiver) is NameSyntax qualifier)
        {
            string operation = Text(member.Name);
            string ownerName = Text(qualifier.Name);
            if (ownerName == "MemoryOrder" && operation == "canCast")
                return BindIntrinsic(syntax, operation, _memoryOrder);
            if (_module.GetValueOrDefault(ownerName) is NominalTypeSymbol nominal)
            {
                if (!qualifier.Name.IsMissing)
                    _model.RecordReference(nominal, new SourceLocation(_tree.Source, qualifier.Name.Span));
                if (nominal.Type.IsComposite && operation == "offsetOf")
                    return BindOffsetOf(syntax, nominal);
                if (nominal.Type.Kind == PrimitiveKind.Enum && operation == "canCast")
                    return BindIntrinsic(syntax, operation, nominal.Type);
                if (nominal.Type.Kind == PrimitiveKind.Enum)
                    return Fail(syntax, "An enum supports only canCast as an invocation.");
            }
            if (_types.Find(ownerName) is { } primitive)
                return BindIntrinsic(syntax, operation, primitive);
            if (_module.GetValueOrDefault(ownerName) is ClassSymbol owner)
            {
                if (!qualifier.Name.IsMissing)
                    _model.RecordReference(owner, new SourceLocation(_tree.Source, qualifier.Name.Span));
                var selected = FindMember(owner, operation, member.Location, report: true);
                if (selected is not null)
                    _model.RecordReference(selected, new SourceLocation(_tree.Source, member.Name.Span));
                if (selected is MethodSymbol { Receiver: null } method)
                {
                    if (method.FailureType is not null && !allowFailure)
                        return Fail(syntax, "A failable call requires a failed handler.");
                    var values = BindArguments(syntax, [.. method.Parameters.Select(parameter => parameter.Type)]);
                    if (method.IsPanic)
                        return Fail(syntax, "The panic handler cannot be called directly.");
                    return new BoundCall(syntax.Location, method, values);
                }
                if (selected is PropertySymbol)
                {
                    BindArguments(syntax, []);
                    return Fail(syntax, "A property cannot be invoked with call syntax.");
                }
            }
        }

        if (Unwrap(syntax.Callee) is MemberSyntax instance && Probe(instance.Receiver)?.Class is not null)
            return BindInstanceCall(syntax, instance, allowFailure);
        if (Unwrap(syntax.Callee) is MemberSyntax fill && Text(fill.Name) == "fill")
            return BindFill(syntax, fill);
        if (Unwrap(syntax.Callee) is MemberSyntax text && Text(text.Name) is "equals" or "append")
            return BindStringOperation(syntax, text, Text(text.Name) == "append");
        var callee = BindExpression(syntax.Callee);
        if (callee.Type.Signature is not { } signature)
        {
            foreach (var argument in syntax.Arguments)
                BindExpression(argument);
            return Fail(syntax, "An invocation requires a qualified method or a callable value.");
        }

        if (signature.FailureType is not null && !allowFailure)
            return Fail(syntax, "A failable call requires a failed handler.");
        var arguments = BindArguments(syntax, signature.Parameters);
        return callee.Constant?.Reference is { } direct
            ? new BoundCall(syntax.Location, direct, arguments)
            : new BoundIndirectCall(syntax.Location, signature.Result, callee, arguments);
    }

    private ImmutableArray<BoundExpression> BindArguments(InvocationSyntax syntax, ImmutableArray<PrimitiveType> parameters)
    {
        var arguments = syntax.Arguments.Select((argument, index) =>
        {
            var type = index < parameters.Length ? parameters[index] : null;
            RequireExplicitSliceAccess(argument, type);
            return BindExpression(argument, type);
        }).ToImmutableArray();
        if (arguments.Length != parameters.Length)
            Report(syntax.Location, "Incorrect argument count.");
        return arguments;
    }

    private BoundExpression BindIntrinsic(InvocationSyntax syntax, string operation, PrimitiveType primitive)
    {
        if (operation == "fma" && primitive.Kind == PrimitiveKind.Float)
        {
            var values = BindArguments(syntax, [primitive, primitive, primitive]);
            if (values.Length != 3 || values.Any(value => value.Type == Error))
                return new BoundError(syntax.Location, Error);
            return new BoundFma(syntax.Location, primitive, values)
            {
                Constant = values[0].Constant is { } a && values[1].Constant is { } b && values[2].Constant is { } c
                    ? _constants.Fma(primitive, a, b, c) : null,
            };
        }

        if (syntax.Arguments.Length != 1)
        {
            foreach (var argument in syntax.Arguments)
                BindExpression(argument);
            return Fail(syntax, "A conversion intrinsic takes one argument.");
        }
        var operand = BindExpression(syntax.Arguments[0], primitive == _memoryOrder && Probe(syntax.Arguments[0]) is null ? _types["u8"] :
            primitive.Nominal?.IsErrorIdentifier == true ? _types["u32"] : null);
        if (operand.Type == Error)
            return operand;
        if (operation == "reinterpret" && primitive.IsNumeric && operand.Type.IsNumeric &&
            _types.Bits(primitive) == _types.Bits(operand.Type))
            return Converted(syntax, operand, primitive, ConversionKind.Reinterpret);
        if (operation == "truncate" && primitive.IsInteger && operand.Type.IsInteger &&
            _types.Bits(primitive) < _types.Bits(operand.Type))
            return Converted(syntax, operand, primitive, ConversionKind.Truncate);
        if (operation == "canCast" &&
            (operand.Type.Nominal?.IsErrorIdentifier == true && primitive != _types["u32"] ||
             primitive.Nominal?.IsErrorIdentifier == true && operand.Type != _types["u32"]))
            return Fail(syntax, "Error identifiers convert only to or from u32.");
        if (operation == "canCast" && ClassifyCast(operand.Type, primitive) is { } kind)
        {
            if (kind == ConversionKind.EnumFromInteger && !EnsureEnumValues(primitive.Nominal!, syntax.Location))
                return new BoundError(syntax.Location, Error);
            return new BoundCanCast(syntax.Location, Boolean, operand, primitive, kind)
            {
                Constant = operand.Constant is { Address: null } value ? new(Boolean, _constants.Convert(kind, value, primitive) is null ? 0UL : 1UL) : null,
            };
        }
        return Fail(syntax, "Unsupported primitive intrinsic or operand pair.");
    }

    private PrimitiveType? MethodReferenceType(MethodSymbol method)
    {
        if (method.Receiver is not null)
            return null;
        if (method.IsPanic || method.Result.Kind == PrimitiveKind.Error ||
            method.Parameters.Any(parameter => parameter.Type.Kind is PrimitiveKind.Error or PrimitiveKind.PanicInfo))
            return null;
        return _types.Callable(method.Result, [.. method.Parameters.Select(parameter => parameter.Type)], method.FailureType);
    }

    private MethodSymbol? VisibleAccessor(MethodSymbol? accessor) =>
        accessor is not null && (accessor.IsPublic || accessor.Owner == _owner ||
            accessor.Accessibility == TokenKind.ProtectedKeyword && IsOrDerivesFrom(_owner, accessor.Owner)) ? accessor : null;

    private Symbol? FindMember(ClassSymbol owner, string name, SourceLocation location, bool report)
    {
        var symbol = owner.Members.GetValueOrDefault(name);
        bool visible = owner == _owner || symbol is MethodSymbol { IsPublic: true } or ConstantSymbol { IsPublic: true } or StaticFieldSymbol { IsPublic: true } or PropertySymbol;
        visible |= IsOrDerivesFrom(_owner, owner) &&
            symbol is MethodSymbol { Accessibility: TokenKind.ProtectedKeyword } or ConstantSymbol { IsProtected: true } or
            StaticFieldSymbol { IsProtected: true };
        if (symbol is null || visible)
            return symbol;
        if (report)
            Report(location, $"'{owner.Name}.{name}' is inaccessible.");
        return null;
    }

    private static bool IsComparison(TokenKind op) => op is TokenKind.EqualsEquals or TokenKind.BangEquals or
        TokenKind.Less or TokenKind.LessEquals or TokenKind.Greater or TokenKind.GreaterEquals;

    private readonly Dictionary<ExpressionSyntax, PrimitiveType?> _probed = new(ReferenceEqualityComparer.Instance);

    private PrimitiveType? Probe(ExpressionSyntax syntax, int depth = 0)
    {
        syntax = Unwrap(syntax);
        if (depth > 220)
            return null;
        if (_probed.TryGetValue(syntax, out var type))
            return type;
        type = syntax switch
        {
            LiteralSyntax { Token.Kind: TokenKind.TrueKeyword or TokenKind.FalseKeyword } => Boolean,
            NameSyntax { Name.Kind: TokenKind.ThisKeyword } => _method?.Receiver?.Type,
            NewSyntax creation => ProbeClassType(creation.Type),
            NameSyntax name => (_scope.Find(Text(name.Name)) ?? _module.GetValueOrDefault(Text(name.Name))) switch
            {
                VariableSymbol variable => ValueType(variable.Type),
                ConstantSymbol constant => ProbeConstant(constant),
                _ => null,
            },
            MappingSyntax mapping when mapping.Type is CollectionTypeSyntax slice && Text(slice.Name) == "Slice" =>
                ResolveCollection(slice, new(mapping.Location, mapping.Mode, mapping.Volatile, slice)),
            MappingSyntax mapping => ResolveType(mapping.Type),
            CastSyntax { Type: PrimitiveTypeSyntax primitive } => _types.Find(Text(primitive.Keyword)),
            CastSyntax { Type: NamedTypeSyntax { Id: not null } named } => ErrorType(Text(named.Name))?.ErrorIdentifier?.Type,
            CastSyntax { Type: NamedTypeSyntax named } => _types.Find(Text(named.Name)) ??
                (_module.GetValueOrDefault(Text(named.Name)) as NominalTypeSymbol)?.Type ?? ProbeClassType(named),
            UnarySyntax { Operator.Kind: TokenKind.Bang } => Boolean,
            UnarySyntax { Operator.Kind: TokenKind.AddrKeyword } => _types["address"],
            UnarySyntax unary => Probe(unary.Operand, depth + 1),
            BinarySyntax binary when IsComparison(binary.Operator.Kind) ||
                binary.Operator.Kind is TokenKind.AmpersandAmpersand or TokenKind.PipePipe => Boolean,
            BinarySyntax binary => ProbeArithmetic(binary, depth),
            SelectionSyntax selection when selection.Index is not RangeSyntax => Probe(selection.Receiver, depth + 1)?.Element,
            ConditionalSyntax conditional => ProbeConditional(conditional, depth),
            MemberSyntax member => ProbeMember(member, depth),
            HandledSyntax handled => Probe(handled.Operand, depth + 1) is { } operandType
                ? handled.Handlers.Any(handler => handler.Keyword.Kind == TokenKind.VoidKeyword) ? Present(operandType) : operandType
                : null,
            AtomicSyntax atomic when atomic.Type is { } operand => Text(atomic.Operation) switch
            {
                "load" or "exchange" or "fetchAdd" or "fetchSub" or "fetchAnd" or "fetchOr" or "fetchXor" => ResolveType(operand),
                "compareExchange" => Boolean,
                _ => Void,
            },
            InvocationSyntax invocation => ProbeInvocation(invocation, depth),
            _ => null,
        };
        _probed.Add(syntax, type);
        return type;
    }

    private PrimitiveType? ProbeConditional(ConditionalSyntax syntax, int depth)
    {
        var first = Probe(syntax.WhenTrue, depth + 1);
        var second = Probe(syntax.WhenFalse, depth + 1);
        if (first?.Class is not { } firstClass || second?.Class is not { } secondClass || first == second)
            return first ?? second;
        if (firstClass.IsInterface || secondClass.IsInterface)
            return null;
        if (IsOrDerivesFrom(firstClass, secondClass))
            return second;
        return IsOrDerivesFrom(secondClass, firstClass) ? first : null;
    }

    private PrimitiveType? ProbeInvocation(InvocationSyntax syntax, int depth)
    {
        if (Unwrap(syntax.Callee) is NameSyntax allocation && ErrorType(Text(allocation.Name)) is { } error)
            return error.Type;
        if (Unwrap(syntax.Callee) is MemberSyntax allocationMember && ErrorIdQualifier(allocationMember.Receiver) is not null)
            return Boolean;
        if (Unwrap(syntax.Callee) is MemberSyntax member && Unwrap(member.Receiver) is NameSyntax name)
        {
            string qualifier = Text(name.Name);
            string operation = Text(member.Name);
            if (ErrorType(qualifier) is { } completeError)
                return completeError.Type;
            if (_types.Find(qualifier) is { } type)
                return operation == "canCast" ? Boolean : type;
            if (_module.GetValueOrDefault(qualifier) is NominalTypeSymbol)
                return operation switch { "canCast" => Boolean, "offsetOf" => _types["usize"], _ => null };
            if ((_module.GetValueOrDefault(qualifier) as ClassSymbol)?.Members.GetValueOrDefault(operation)
                is MethodSymbol method)
                return method.Result;
        }
        if (Unwrap(syntax.Callee) is MemberSyntax super && IsSuper(super.Receiver) &&
            _owner?.Base?.EffectiveMembers.GetValueOrDefault(Text(super.Name)) is MethodSymbol baseMethod)
            return baseMethod.Result;
        if (Unwrap(syntax.Callee) is MemberSyntax instance && Probe(instance.Receiver, depth + 1)?.Class is { } owner &&
            owner.EffectiveMembers.GetValueOrDefault(Text(instance.Name)) is MethodSymbol { Receiver: not null } instanceMethod)
            return instanceMethod.Result;
        if (Unwrap(syntax.Callee) is MemberSyntax text && Probe(text.Receiver, depth + 1)?.Kind == PrimitiveKind.String)
            return Text(text.Name) switch { "equals" => Boolean, "append" => _types["void"], _ => null };
        return Probe(syntax.Callee, depth + 1)?.Signature?.Result;
    }

    private PrimitiveType? ProbeArithmetic(BinarySyntax syntax, int depth)
    {
        var left = Probe(syntax.Left, depth + 1);
        var right = Probe(syntax.Right, depth + 1);
        if (left == _types["address"] && syntax.Operator.Kind == TokenKind.Minus)
            return right == left ? _types["isize"] : right is null ? null : left;
        return left ?? right;
    }

    private PrimitiveType? ProbeMember(MemberSyntax member, int depth)
    {
        if (ErrorIdQualifier(member.Receiver) is { } id)
            return Text(member.Name) is "SIZE" or "ALIGNMENT" ? _types["usize"] : id.Type;
        if (Unwrap(member.Receiver) is NameSyntax qualifier)
        {
            var name = Text(qualifier.Name);
            if (name == "MemoryOrder")
                return Text(member.Name) is "SIZE" or "ALIGNMENT" ? _types["usize"] : _memoryOrder;
            if (ErrorType(name) is { } error)
                return Text(member.Name) is "SIZE" or "ALIGNMENT" ? _types["usize"] : error.ErrorIdentifier!.Type;
            if (_types.Find(name) is { } type)
                return TryPrimitiveMember(type, Text(member.Name))?.Type;
            if (_module.GetValueOrDefault(name) is NominalTypeSymbol nominal)
            {
                string key = Text(member.Name);
                if (key is "SIZE" or "ALIGNMENT")
                    return _types["usize"];
                if (nominal.Members.GetValueOrDefault(key) is ConstantSymbol constant)
                    return nominal.Type.Kind == PrimitiveKind.Enum ? nominal.Type : ProbeConstant(constant);
            }
            if (_module.GetValueOrDefault(name) is ClassSymbol owner)
                return Text(member.Name) is "SIZE" or "ALIGNMENT" or "OBJECT_SIZE" or "OBJECT_ALIGNMENT" ? _types["usize"] :
                    owner.Members.GetValueOrDefault(Text(member.Name)) switch
                {
                    ConstantSymbol constant => ProbeConstant(constant),
                    StaticFieldSymbol field => ValueType(field.Type),
                    PropertySymbol property => VisibleAccessor(property.Getter)?.Result,
                    MethodSymbol method => MethodReferenceType(method),
                    _ => null,
                };
        }
        if (Unwrap(member.Receiver) is TypeQualifierSyntax { Type: CallableTypeSyntax } &&
            Text(member.Name) is "SIZE" or "ALIGNMENT")
            return _types["usize"];
        var receiver = Probe(member.Receiver, depth + 1);
        if ((receiver?.Kind is PrimitiveKind.Array or PrimitiveKind.String or PrimitiveKind.Slice or PrimitiveKind.RawStorage ||
            Unwrap(member.Receiver) is TypeQualifierSyntax) && Text(member.Name) is "SIZE" or "ALIGNMENT" or "CAPACITY" or "LENGTH")
            return _types["usize"];
        if (IsSuper(member.Receiver) && _owner?.Base?.EffectiveMembers.GetValueOrDefault(Text(member.Name)) is
            PropertySymbol { Getter: { } inheritedGetter })
            return inheritedGetter.Result;
        if (receiver?.Class is { } instanceOwner)
            return instanceOwner.EffectiveMembers.GetValueOrDefault(Text(member.Name)) switch
            {
                InstanceFieldSymbol field => ValueType(field.Field.Type),
                PropertySymbol { Getter: { } getter } => getter.Result,
                _ => null,
            };
        if (receiver?.IsComposite == true &&
            receiver.Nominal!.Members.GetValueOrDefault(Text(member.Name)) is CompositeField stored)
            return stored.Type;
        if (receiver == _types["PanicInfo"])
        {
            return Text(member.Name) switch
            {
                "reason" => _types["PanicReason"], "location" or "message" => _types["address"],
                "messageLength" => _types["usize"], _ => null,
            };
        }
        return null;
    }

    private PrimitiveType? ProbeConstant(ConstantSymbol constant)
    {
        if (constant.ResolvedType is null && !_blockedConstants.Contains(constant) && !_resolving.Contains(constant) &&
            !(_constantPosition is { } position && ReferenceEquals(constant.Location.Source, _tree.Source) &&
              constant.Location.Span.Start >= position) && _constantIndex.TryGetValue(constant, out var declaration))
            ResolveConstant(declaration);
        return constant.ResolvedType;
    }

    private static BoundLiteral Literal(SourceLocation location, ConstantValue value) => new(location, value) { Constant = value };

    private BoundError UnsupportedExpression(ExpressionSyntax syntax)
    {
        Unsupported(syntax, "This expression");
        return new(syntax.Location, Error);
    }

    private BoundError Fail(SyntaxNode syntax, string message)
    {
        Report(syntax.Location, message);
        return new(syntax.Location, Error);
    }
}
