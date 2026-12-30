// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;

namespace Vyr.Compiler.Syntax;

internal sealed partial class Parser
{
    private static bool IsIntegerName(ReadOnlySpan<char> name) =>
        name is "u8" or "u16" or "u32" or "u64" or "i8" or "i16" or "i32" or "i64" or "usize" or "isize";

    private bool IsInteger(SyntaxToken token) => token.Kind == TokenKind.Identifier && IsIntegerName(Text(token));
    private bool IsPrimitive(SyntaxToken token) => IsInteger(token) ||
        token.Kind == TokenKind.Identifier && Text(token) is "f32" or "f64" or "boolean" or "char" or "address";

    private TypeSyntax ParseReturnType()
    {
        int start = Start;
        if (Kind is TokenKind.VoidKeyword or TokenKind.NeverKeyword)
        {
            var marker = Take();
            return new ReturnMarkerTypeSyntax(AtSpan(start), marker);
        }
        return ParseType();
    }

    private TypeSyntax ParseType(bool valueOnly = false, bool allowSlice = false)
    {
        int start = Start;
        if (!Enter())
            return new MissingTypeSyntax(AtSpan(start));
        try
        {
            if (!valueOnly && Kind is TokenKind.ViewKeyword or TokenKind.WritableKeyword)
            {
                var mode = Take();
                var volatility = Match(TokenKind.VolatileKeyword);
                var type = ParseType(valueOnly: true, allowSlice: true);
                return new QualifiedTypeSyntax(AtSpan(start), mode, volatility, type);
            }

            if (Word("Array") || Word("Slice") || Word("String"))
            {
                if (Word("Slice") && !allowSlice)
                    Report("A slice type requires view or writable.");
                return ParseCollectionType();
            }
            if (Match(TokenKind.FunctionKeyword) is not null)
            {
                var definitions = ParseOptionalDefinitions(DefinitionContext.Callable);
                var parameters = ParseParameters(named: false);
                Expect(TokenKind.Colon);
                var returns = ParseReturnType();
                return new CallableTypeSyntax(AtSpan(start), definitions, parameters, returns);
            }
            if (IsPrimitive(Current))
                return ParsePrimitive();
            if (At(TokenKind.Identifier) && !Word("Storage"))
                return ParseNamedType();
            Missing(TokenKind.Identifier, "Expected a type.");
            return new MissingTypeSyntax(AtSpan(start));
        }
        finally
        {
            _depth--;
        }
    }

    private PrimitiveTypeSyntax ParsePrimitive()
    {
        int start = Start;
        var keyword = Name();
        return new(AtSpan(start), keyword);
    }

    private NamedTypeSyntax ParseNamedType(bool allowId = true)
    {
        int start = Start;
        var name = Name();
        SyntaxToken? id = null;
        if (allowId && At(TokenKind.Dot) && IsWord(Peek(1), "ID"))
        {
            Take();
            id = Take();
        }
        return new(AtSpan(start), name, id);
    }

    private CollectionTypeSyntax ParseCollectionType()
    {
        int start = Start;
        bool array = Word("Array"), slice = Word("Slice");
        var name = Take();
        ParameterSyntax? element = null;
        if (array || slice)
        {
            Expect(TokenKind.Less);
            int elementStart = Start;
            var voidable = MatchWord("voidable");
            var type = ParseType(valueOnly: true);
            element = new(AtSpan(elementStart), null, voidable, type);
            Greater();
        }

        var extents = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        if (!slice)
        {
            if (!At(TokenKind.OpenBracket))
                Missing(TokenKind.OpenBracket, "Expected a collection extent.");
            else
            {
                do
                {
                    Take();
                    extents.Add(ParseExpression());
                    Expect(TokenKind.CloseBracket);
                }
                while (array && At(TokenKind.OpenBracket));
            }
        }
        return new(AtSpan(start), name, element, extents.ToImmutable());
    }

    private CollectionTypeSyntax ParseStorageType()
    {
        int start = Start;
        var storage = ExpectWord("Storage");
        Expect(TokenKind.OpenBracket);
        var extent = ParseExpression();
        Expect(TokenKind.CloseBracket);
        return new(AtSpan(start), storage, null, [extent]);
    }
}
