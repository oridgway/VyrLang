// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Numerics;
using Vyr.Compiler.Lexing;

namespace Vyr.Compiler.Semantics;

public readonly record struct ConstantValue(PrimitiveType Type, ulong Bits, MethodSymbol? Reference = null, System.Collections.Immutable.ImmutableArray<ConstantValue> Fields = default, SliceRelocation? Slice = null, AddressRelocation? Address = null)
{
    public bool Boolean => Bits != 0;
}

public sealed record AddressRelocation(string Symbol, bool External, long Offset, StaticFieldSymbol? Storage = null)
{
    public string EffectiveSymbol => Storage?.LinkName ?? Symbol;
}

public sealed record SliceRelocation(StaticFieldSymbol? Storage, ConstantValue? Text, long Offset, ConstantValue? MappedAddress = null);

internal sealed class ConstantEvaluator(PrimitiveTypes types)
{
    internal BigInteger Minimum(PrimitiveType type) =>
        type.IsSigned ? -(BigInteger.One << (types.Bits(type) - 1)) : BigInteger.Zero;

    internal BigInteger Maximum(PrimitiveType type) => type.Kind == PrimitiveKind.Char
        ? 0x10ffff : (BigInteger.One << (types.Bits(type) - (type.IsSigned ? 1 : 0))) - 1;

    internal ConstantValue Integer(PrimitiveType type, BigInteger value) =>
        new(type, (ulong)(value & ((BigInteger.One << types.Bits(type)) - 1)));

    internal BigInteger MathematicalInteger(ConstantValue value)
    {
        int width = types.Bits(value.Type);
        return value.Type.IsSigned && (value.Bits & (1UL << (width - 1))) != 0
            ? new BigInteger(value.Bits) - (BigInteger.One << width) : new BigInteger(value.Bits);
    }

    internal bool Fits(PrimitiveType type, BigInteger value) => value >= Minimum(type) && value <= Maximum(type);

    internal static BigInteger ReadInteger(string digits)
    {
        int radix = 10, start = 0;
        if (digits.Length >= 2 && digits[0] == '0')
        {
            radix = digits[1] switch { 'x' => 16, 'o' => 8, 'b' => 2, _ => 10 };
            if (radix != 10)
                start = 2;
        }
        BigInteger value = 0;
        for (int i = start; i < digits.Length; i++)
        {
            if (digits[i] == '_')
                continue;
            value = value * radix + LexicalFacts.DigitValue(digits[i]);
        }
        return value;
    }

    internal bool TryFloatLiteral(PrimitiveType type, string text, bool nonzero, out ConstantValue value)
    {
        value = ParseFloat(type, text);
        var number = FloatNumber(value);
        return !double.IsInfinity(number) && (number != 0 || !nonzero);
    }

    private ConstantValue ParseFloat(PrimitiveType type, string text) => types.Bits(type) == 32
        ? Float32(type, float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture))
        : Float64(type, double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));

    internal double FloatNumber(ConstantValue value) => types.Bits(value.Type) == 32
        ? BitConverter.UInt32BitsToSingle((uint)value.Bits) : BitConverter.UInt64BitsToDouble(value.Bits);

    private ConstantValue Flush(ConstantValue value)
    {
        if (!types.FloatingPoint.FlushToZero)
            return value;
        ulong sign = 1UL << (types.Bits(value.Type) - 1);
        ulong normal = types.Bits(value.Type) == 32 ? 0x00800000UL : 0x0010000000000000UL;
        return (value.Bits & ~sign) < normal ? value with { Bits = value.Bits & sign } : value;
    }

    private double ArithmeticNumber(ConstantValue value) => FloatNumber(Flush(value));

    private static ConstantValue Float32(PrimitiveType type, float value) =>
        new(type, float.IsNaN(value) ? 0x7fc00000U : BitConverter.SingleToUInt32Bits(value));

    private static ConstantValue Float64(PrimitiveType type, double value) =>
        new(type, double.IsNaN(value) ? 0x7ff8000000000000UL : BitConverter.DoubleToUInt64Bits(value));

    private ConstantValue Bool(bool value) => new(types["boolean"], value ? 1UL : 0UL);

    internal ConstantValue Fma(PrimitiveType type, ConstantValue a, ConstantValue b, ConstantValue c) =>
        Flush(types.Bits(type) == 32
            ? Float32(type, MathF.FusedMultiplyAdd((float)ArithmeticNumber(a), (float)ArithmeticNumber(b), (float)ArithmeticNumber(c)))
            : Float64(type, Math.FusedMultiplyAdd(ArithmeticNumber(a), ArithmeticNumber(b), ArithmeticNumber(c))));

    internal ConstantValue? Unary(TokenKind op, ConstantValue value) => op switch
    {
        TokenKind.Plus => value,
        TokenKind.Bang => Bool(!value.Boolean),
        TokenKind.Minus when value.Type.Kind == PrimitiveKind.Float =>
            new(value.Type, value.Bits ^ (1UL << (types.Bits(value.Type) - 1))),
        TokenKind.Minus => Integer(value.Type, -MathematicalInteger(value)),
        TokenKind.Tilde => Integer(value.Type, ~MathematicalInteger(value)),
        _ => null,
    };

    internal ConstantValue? Binary(TokenKind op, PrimitiveType result, ConstantValue left, ConstantValue right)
    {
        if (left.Type.Kind == PrimitiveKind.Float)
        {
            double a = ArithmeticNumber(left), b = ArithmeticNumber(right);
            if (result.Kind == PrimitiveKind.Boolean)
                return Bool(op switch
                {
                    TokenKind.EqualsEquals => a == b, TokenKind.BangEquals => a != b,
                    TokenKind.Less => a < b, TokenKind.LessEquals => a <= b,
                    TokenKind.Greater => a > b, TokenKind.GreaterEquals => a >= b,
                    _ => throw new InvalidOperationException("Unbound floating comparison."),
                });

            if (types.Bits(result) == 32)
            {
                float x = (float)a, y = (float)b;
                return Flush(Float32(result, op switch
                {
                    TokenKind.Plus => x + y, TokenKind.Minus => x - y,
                    TokenKind.Star => x * y, TokenKind.Slash => x / y,
                    _ => throw new InvalidOperationException("Unbound floating operator."),
                }));
            }
            return Flush(Float64(result, op switch
            {
                TokenKind.Plus => a + b, TokenKind.Minus => a - b,
                TokenKind.Star => a * b, TokenKind.Slash => a / b,
                _ => throw new InvalidOperationException("Unbound floating operator."),
            }));
        }

        var xInt = MathematicalInteger(left);
        var yInt = MathematicalInteger(right);
        if (result.Kind == PrimitiveKind.Boolean)
            return Bool(op switch
            {
                TokenKind.EqualsEquals => xInt == yInt, TokenKind.BangEquals => xInt != yInt,
                TokenKind.Less => xInt < yInt, TokenKind.LessEquals => xInt <= yInt,
                TokenKind.Greater => xInt > yInt, TokenKind.GreaterEquals => xInt >= yInt,
                TokenKind.AmpersandAmpersand => left.Boolean && right.Boolean,
                TokenKind.PipePipe => left.Boolean || right.Boolean,
                _ => throw new InvalidOperationException("Unbound comparison."),
            });

        if (InvalidRight(op, left.Type, right) is not null)
            return null;
        return Integer(result, op switch
        {
            TokenKind.Plus => xInt + yInt, TokenKind.Minus => xInt - yInt,
            TokenKind.Star => xInt * yInt, TokenKind.Slash => xInt / yInt,
            TokenKind.Percent => xInt % yInt,
            TokenKind.Ampersand => xInt & yInt, TokenKind.Pipe => xInt | yInt, TokenKind.Caret => xInt ^ yInt,
            TokenKind.ShiftLeft => xInt << (int)yInt, TokenKind.ShiftRight => xInt >> (int)yInt,
            _ => throw new InvalidOperationException("Unbound integer operator."),
        });
    }

    internal string? InvalidRight(TokenKind op, PrimitiveType left, ConstantValue right)
    {
        if (!left.IsInteger)
            return null;
        if (op is TokenKind.Slash or TokenKind.Percent && right.Bits == 0)
            return "Integer division or remainder by zero.";
        if (op is TokenKind.ShiftLeft or TokenKind.ShiftRight &&
            (MathematicalInteger(right) < 0 || right.Bits >= (ulong)types.Bits(left)))
            return "Shift count is outside the operand width.";
        return null;
    }

    internal ConstantValue? Convert(ConversionKind kind, ConstantValue value, PrimitiveType to)
    {
        switch (kind)
        {
            case ConversionKind.Identity:
            case ConversionKind.Reinterpret:
                return new(to, value.Bits);
            case ConversionKind.Truncate:
                return Integer(to, value.Bits);
            case ConversionKind.EnumFromInteger:
                var member = MathematicalInteger(value);
                return to.Nominal!.EnumValues.Any(candidate => MathematicalInteger(candidate) == member) ? Integer(to, member) : null;
            case ConversionKind.Integer:
                var integer = MathematicalInteger(value);
                return Fits(to, integer) ? Integer(to, integer) : null;
            case ConversionKind.ToChar:
                var code = MathematicalInteger(value);
                return code >= 0 && code <= 0x10ffff && (code < 0xd800 || code > 0xdfff) ? Integer(to, code) : null;
            case ConversionKind.IntToFloat:
                return ParseFloat(to, MathematicalInteger(value).ToString(CultureInfo.InvariantCulture));
            case ConversionKind.FloatToInt:
                var number = ArithmeticNumber(value);
                if (!double.IsFinite(number))
                    return null;
                var truncated = new BigInteger(number);
                return Fits(to, truncated) ? Integer(to, truncated) : null;
            case ConversionKind.Float:
                var floating = ArithmeticNumber(value);
                return Flush(types.Bits(to) == 32 ? Float32(to, (float)floating) : Float64(to, floating));
            default:
                throw new InvalidOperationException("Unbound conversion.");
        }
    }
}
