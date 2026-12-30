// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;

namespace Vyr.Compiler.Syntax;

internal sealed partial class Parser
{
    private enum DefinitionContext { Class, Allocator, Variable, New, Method, Interface, Callable, Signal, External }

    private ImportSyntax ParseImport()
    {
        int start = Start;
        Take();
        Expect(TokenKind.OpenBrace);
        var items = List(() =>
        {
            int item = Start;
            var name = Name();
            var alias = Match(TokenKind.AsKeyword) is null ? null : Name();
            return new ImportItemSyntax(AtSpan(item), name, alias);
        }, TokenKind.CloseBrace, allowEmpty: false, trailing: true);
        Expect(TokenKind.CloseBrace);
        ExpectWord("from");
        var path = Expect(TokenKind.TextLiteral);
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), items, path);
    }

    private SyntaxNode ParseModuleItem()
    {
        if (At(TokenKind.AssertKeyword))
            return ParseAssertion();
        if (At(TokenKind.ImportKeyword))
        {
            Report("Imports must precede module declarations and assertions.");
            return ParseImport();
        }

        int start = Start;
        var export = Match(TokenKind.ExportKeyword);
        DeclarationSyntax declaration = Kind switch
        {
            TokenKind.ClassKeyword or TokenKind.InterfaceKeyword or TokenKind.AllocatorKeyword or
                TokenKind.TypeKeyword or TokenKind.LayoutKeyword => ParseAggregate(),
            TokenKind.EnumKeyword => ParseEnum(false),
            TokenKind.AspectKeyword => ParseAspect(),
            TokenKind.ConstKeyword => ParseConstant(true),
            _ when Word("error") => ParseEnum(true),
            _ => BadDeclaration("Expected a module declaration."),
        };
        return export is null ? declaration : new ModifiedDeclarationSyntax(AtSpan(start), export, declaration);
    }

    private ErrorDeclarationSyntax BadDeclaration(string message)
    {
        int start = Start;
        Report(message);
        var token = Kind is TokenKind.CloseBrace or TokenKind.EndOfFile ? Current : Skip();
        return new(AtSpan(start), token);
    }

    private AggregateSyntax ParseAggregate()
    {
        int start = Start;
        var keyword = Take();
        var parameters = keyword.Kind switch
        {
            TokenKind.ClassKeyword => ParseOptionalDefinitions(DefinitionContext.Class),
            TokenKind.AllocatorKeyword => ParseOptionalDefinitions(DefinitionContext.Allocator),
            _ => null,
        };
        var name = Name();
        TypeSyntax? baseType = null;
        ImmutableArray<TypeSyntax> interfaces = [];
        if (keyword.Kind == TokenKind.ClassKeyword)
        {
            if (Match(TokenKind.ExtendsKeyword) is not null)
                baseType = ParseNamedType(allowId: false);
            if (Match(TokenKind.ImplementsKeyword) is not null)
                interfaces = List<TypeSyntax>(() => ParseNamedType(allowId: false), TokenKind.OpenBrace, allowEmpty: false);
        }

        var members = ImmutableArray.CreateBuilder<SyntaxNode>();
        if (!Expect(TokenKind.OpenBrace).IsMissing)
        {
            while (Kind is not (TokenKind.CloseBrace or TokenKind.EndOfFile))
            {
                int previous = Start;
                if (IsModuleBoundary())
                    break;
                members.Add(ParseMember(keyword.Kind));
                EnsureProgress(previous);
            }
            if (keyword.Kind == TokenKind.InterfaceKeyword && members.Count == 0)
                Report("An interface requires a member.");
            Expect(TokenKind.CloseBrace);
        }
        return new(AtSpan(start), keyword, name, parameters, baseType, interfaces, members.ToImmutable());
    }

    private bool IsModuleBoundary() => Kind is TokenKind.ClassKeyword or TokenKind.InterfaceKeyword or
        TokenKind.AllocatorKeyword or TokenKind.AspectKeyword or TokenKind.TypeKeyword or TokenKind.LayoutKeyword or
        TokenKind.EnumKeyword or TokenKind.ImportKeyword or TokenKind.ExportKeyword;

    private SyntaxNode ParseMember(TokenKind owner)
    {
        if (owner == TokenKind.InterfaceKeyword)
            return At(TokenKind.FunctionKeyword) ? ParseFunction(true) : BadDeclaration("Expected an interface function.");
        if (At(TokenKind.AssertKeyword))
            return ParseAssertion();
        if (owner is TokenKind.TypeKeyword or TokenKind.LayoutKeyword)
        {
            if (At(TokenKind.ConstKeyword))
                return ParseConstant(false);
            if (owner == TokenKind.LayoutKeyword && At(TokenKind.PaddingKeyword))
            {
                int padding = Start;
                Take();
                var count = ParseExpression();
                Expect(TokenKind.Semicolon);
                return new PaddingSyntax(AtSpan(padding), count);
            }
            return ParseField(composite: true);
        }

        int start = Start;
        var modifier = Kind is TokenKind.PublicKeyword or TokenKind.ProtectedKeyword or TokenKind.PrivateKeyword
            ? Take() : Missing(TokenKind.PublicKeyword, "Expected member accessibility.");
        DeclarationSyntax member = Kind switch
        {
            TokenKind.FunctionKeyword => ParseFunction(false),
            TokenKind.ConstructorKeyword => ParseConstructor(),
            TokenKind.ConstKeyword => ParseConstant(owner == TokenKind.ClassKeyword),
            TokenKind.SignalKeyword when owner == TokenKind.ClassKeyword => ParseSignal(),
            TokenKind.VarKeyword or TokenKind.ReadonlyKeyword or TokenKind.VolatileKeyword => ParseField(composite: false),
            _ => BadDeclaration("Expected a member declaration."),
        };
        return new ModifiedDeclarationSyntax(AtSpan(start), modifier, member);
    }

    private EnumSyntax ParseEnum(bool error)
    {
        int start = Start;
        Take();
        var name = Name();
        TypeSyntax? underlying = null;
        if (!error)
        {
            Expect(TokenKind.Colon);
            if (!IsInteger(Current))
                Report("Expected an integer enum base type.");
            underlying = ParsePrimitive();
        }
        Expect(TokenKind.OpenBrace);
        var items = List(() =>
        {
            int item = Start;
            var label = Name();
            var equals = error ? Match(TokenKind.Equals) : Expect(TokenKind.Equals);
            var value = equals is null ? null : ParseExpression();
            return new EnumItemSyntax(AtSpan(item), label, value);
        }, TokenKind.CloseBrace, allowEmpty: false, trailing: error);
        Expect(TokenKind.CloseBrace);
        return new(AtSpan(start), name, underlying, items);
    }

    private AspectSyntax ParseAspect()
    {
        int start = Start;
        Take();
        var name = Name();
        var parameters = At(TokenKind.OpenParen) ? ParseParameters(named: true, valueOnly: true) : [];
        Expect(TokenKind.OpenBrace);
        var members = ImmutableArray.CreateBuilder<SyntaxNode>();
        var hooks = new HashSet<ContextualKeyword>();
        while (Kind is not (TokenKind.CloseBrace or TokenKind.EndOfFile) && !IsModuleBoundary())
        {
            if (At(TokenKind.ConstKeyword))
                members.Add(ParseConstant(false));
            else if (Word("before") || Word("after"))
            {
                if (!hooks.Add(Current.Contextual))
                    Report("Duplicate aspect hook.");
                members.Add(ParseHook());
            }
            else
                members.Add(BadDeclaration("Expected an aspect constant or hook."));
        }
        if (hooks.Count == 0)
            Report("An aspect requires at least one hook.");
        Expect(TokenKind.CloseBrace);
        return new(AtSpan(start), name, parameters, members.ToImmutable());
    }

    private HookSyntax ParseHook()
    {
        int start = Start;
        bool before = Word("before");
        var keyword = Take();
        Expect(TokenKind.OpenParen);
        var state = !before && !At(TokenKind.CloseParen) ? ParseParameter(true, true) : null;
        Expect(TokenKind.CloseParen);
        Expect(TokenKind.Colon);
        TypeSyntax returns;
        if (before && !At(TokenKind.VoidKeyword))
            returns = ParseType(valueOnly: true);
        else
        {
            int marker = Start;
            var token = Expect(TokenKind.VoidKeyword);
            returns = new ReturnMarkerTypeSyntax(AtSpan(marker), token);
        }
        var body = ParseBlock();
        return new(AtSpan(start), keyword, state, returns, body);
    }

    private ConstantSyntax ParseConstant(bool externalAllowed)
    {
        int start = Start;
        Take();
        var parameters = ParseOptionalDefinitions(DefinitionContext.External);
        if (parameters is not null && !externalAllowed)
            Report("An external constant is not admitted here.", parameters.Span);
        var name = Name();
        TypeSyntax? type = null;
        ExpressionSyntax? value = null;
        if (parameters is not null)
        {
            Expect(TokenKind.Colon);
            int typeStart = Start;
            var address = ExpectWord("address");
            type = new PrimitiveTypeSyntax(AtSpan(typeStart), address);
        }
        else
        {
            if (Match(TokenKind.Colon) is not null)
                type = ParseType();
            Expect(TokenKind.Equals);
            value = ParseExpression();
        }
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), name, parameters, type, value);
    }

    private FieldSyntax ParseField(bool composite)
    {
        int start = Start;
        var qualifiers = ParseQualifiers();
        if (!composite)
            Expect(TokenKind.VarKeyword);
        var definitions = composite ? null : ParseOptionalDefinitions(DefinitionContext.Variable);
        var name = Name();
        Expect(TokenKind.Colon);
        bool raw = !composite && Word("Storage");
        var type = raw ? ParseStorageType() : ParseType();
        ExpressionSyntax? value = null;
        if (Match(TokenKind.Equals) is not null)
        {
            if (raw)
                Report("A raw storage reservation cannot have an initializer.");
            value = composite ? ParseExpression() : ParseInitializer();
        }
        else if (!composite && !raw && !HasDefinition(definitions, "embedded"))
            Report("Expected a field initializer.");
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), name, qualifiers, definitions, type, value);
    }

    private FunctionSyntax ParseFunction(bool inInterface)
    {
        int start = Start;
        Take();
        var definitions = ParseOptionalDefinitions(inInterface ? DefinitionContext.Interface : DefinitionContext.Method);
        var name = Name();
        var arguments = ParseParameters(named: true);
        Expect(TokenKind.Colon);
        var returns = ParseReturnType();
        BlockSyntax? body = null;
        AssemblyBodySyntax? assembly = null;
        if (inInterface || HasDefinition(definitions, "abstract") || HasDefinition(definitions, "extern"))
            Expect(TokenKind.Semicolon);
        else if (HasDefinition(definitions, "asm"))
            assembly = ParseAssemblyBody(AssemblyMode.Standalone);
        else
        {
            body = ParseBlock();
            if (body.Span.Length == 0)
                Match(TokenKind.Semicolon);
        }
        return new(AtSpan(start), name, definitions, arguments, returns, body, assembly);
    }

    private ConstructorSyntax ParseConstructor()
    {
        int start = Start;
        Take();
        var parameters = ParseParameters(named: true);
        var body = ParseBlock();
        return new(AtSpan(start), parameters, body);
    }

    private SignalSyntax ParseSignal()
    {
        int start = Start;
        Take();
        var definitions = ParseDefinitions(DefinitionContext.Signal);
        var name = Name();
        var parameters = ParseParameters(named: true);
        Expect(TokenKind.Semicolon);
        return new(AtSpan(start), name, definitions, parameters);
    }

    private ImmutableArray<ParameterSyntax> ParseParameters(bool named, bool valueOnly = false)
    {
        Expect(TokenKind.OpenParen);
        var parameters = List(() => ParseParameter(named, valueOnly), TokenKind.CloseParen,
            startsNext: () => named && At(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Colon);
        Expect(TokenKind.CloseParen);
        return parameters;
    }

    private ParameterSyntax ParseParameter(bool named, bool valueOnly = false)
    {
        int start = Start;
        var name = named ? Name() : null;
        if (named)
            Expect(TokenKind.Colon);
        var voidable = valueOnly ? null : MatchWord("voidable");
        var type = ParseType(valueOnly: valueOnly);
        return new(AtSpan(start), name, voidable, type);
    }

    private ImmutableArray<SyntaxToken> ParseQualifiers()
    {
        var qualifiers = ImmutableArray.CreateBuilder<SyntaxToken>();
        while (Kind is TokenKind.ReadonlyKeyword or TokenKind.VolatileKeyword)
        {
            var qualifier = Take();
            if (qualifiers.Any(token => token.Kind == qualifier.Kind))
                Report("Duplicate storage qualifier.", qualifier.Span);
            qualifiers.Add(qualifier);
        }
        return qualifiers.ToImmutable();
    }

    private DefinitionListSyntax? ParseOptionalDefinitions(DefinitionContext context) =>
        At(TokenKind.OpenBracket) ? ParseDefinitions(context) : null;

    private DefinitionListSyntax ParseDefinitions(DefinitionContext context)
    {
        int start = Start;
        if (Expect(TokenKind.OpenBracket).IsMissing)
            return new(AtSpan(start), []);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var entries = List(() =>
        {
            int entry = Start;
            var name = Kind is TokenKind.Identifier or TokenKind.AsmKeyword or TokenKind.AspectKeyword
                ? Take() : Name();
            var spelling = Text(name).ToString();
            if (!AllowsDefinition(context, spelling))
                Report("Definition parameter is not admitted in this list.", name.Span);
            if (!seen.Add(spelling))
                Report("Duplicate definition parameter.", name.Span);

            SyntaxNode? value = null;
            if (spelling is "native" or "extern" or "section" or "alignment" or "capacity" or "aspect" or "failable")
            {
                Expect(TokenKind.Colon);
                value = spelling switch
                {
                    "native" or "extern" or "section" => ParseTextLiteral(),
                    "aspect" => ParseAspectValue(),
                    "failable" => ParseNamedType(allowId: false),
                    _ => ParseExpression(),
                };
            }
            else if (Match(TokenKind.Colon) is not null)
            {
                Report("A flag cannot have a value.", name.Span);
                value = ParseExpression();
            }
            return new DefinitionParameterSyntax(AtSpan(entry), name, value);
        }, TokenKind.CloseBracket, allowEmpty: context is not (DefinitionContext.Signal or DefinitionContext.External));

        if (context == DefinitionContext.Method)
            CheckMethodDefinitions(entries);
        if (context == DefinitionContext.Interface && seen.Contains("failable") &&
            (seen.Contains("get") || seen.Contains("set")))
            Report("An interface accessor cannot declare a failable contract.");
        if (context == DefinitionContext.Interface && seen.Contains("get") && seen.Contains("set"))
            Report("An accessor cannot declare both get and set.");
        if (context == DefinitionContext.Signal && !seen.Contains("capacity"))
            Report("A signal requires a capacity parameter.");
        if (context == DefinitionContext.External && !seen.Contains("extern"))
            Report("Expected exactly one extern parameter.");
        if (context == DefinitionContext.Class && seen.Count > 1)
            Report("Class category flags are mutually exclusive.");
        Expect(TokenKind.CloseBracket);
        return new(AtSpan(start), entries);
    }

    // LANGUAGE.md §11.1. This matrix depends only on the written flags.
    private void CheckMethodDefinitions(ImmutableArray<DefinitionParameterSyntax> entries)
    {
        var encountered = new List<string>();
        foreach (var entry in entries)
        {
            string name = Text(entry.Name).ToString();
            if (AllowsDefinition(DefinitionContext.Method, name) &&
                encountered.Any(previous => previous != name && !CompatibleMethodParameters(name, previous)))
                Report("Incompatible method definition parameters.", entry.Name.Span);
            encountered.Add(name);
        }
    }

    private static bool CompatibleMethodParameters(string name, string other) => name switch
    {
        "static" => other is "inline" or "noinline" or "extern" or "native" or "asm" or "entry" or "panic" or "voidable" or "get" or "set" or "aspect" or "failable" or "section",
        "inline" => other is "static" or "native" or "voidable" or "get" or "set" or "entry" or "override" or "final" or "aspect" or "failable" or "section",
        "noinline" => other is "static" or "extern" or "native" or "asm" or "entry" or "panic" or "voidable" or "get" or "set" or "override" or "final" or "aspect" or "failable" or "section",
        "extern" => other is "static" or "noinline",
        "native" => other is "static" or "asm" or "inline" or "noinline" or "entry" or "aspect" or "section",
        "asm" => other is "static" or "native" or "noinline" or "section",
        "entry" => other is "static" or "native" or "inline" or "noinline" or "aspect" or "section",
        "panic" => other is "static" or "noinline" or "section",
        "voidable" => other is "static" or "inline" or "noinline" or "get" or "abstract" or "override" or "final" or "aspect" or "failable" or "section",
        "get" => other is "static" or "inline" or "noinline" or "voidable" or "abstract" or "override" or "final" or "aspect" or "section",
        "set" => other is "static" or "inline" or "noinline" or "abstract" or "override" or "final" or "aspect" or "section",
        "abstract" => other is "voidable" or "get" or "set" or "failable",
        "override" => other is "inline" or "noinline" or "voidable" or "final" or "get" or "set" or "aspect" or "failable" or "section",
        "final" => other is "override" or "inline" or "noinline" or "voidable" or "get" or "set" or "aspect" or "failable" or "section",
        "aspect" => other is "static" or "inline" or "noinline" or "native" or "entry" or "voidable" or "get" or "set" or "override" or "final" or "failable" or "section",
        "failable" => other is "static" or "inline" or "noinline" or "voidable" or "abstract" or "override" or "final" or "aspect" or "section",
        "section" => other is "static" or "inline" or "noinline" or "native" or "asm" or "entry" or "panic" or "voidable" or "failable" or "get" or "set" or "override" or "final" or "aspect",
        _ => false,
    };

    private static bool AllowsDefinition(DefinitionContext context, string name) => context switch
    {
        DefinitionContext.Class => name is "static" or "abstract" or "final",
        DefinitionContext.Allocator => name == "static",
        DefinitionContext.Variable => name is "static" or "voidable" or "replace" or "embedded" or "alignment" or "section" or "native",
        DefinitionContext.New => name == "section",
        DefinitionContext.Method => name is "static" or "inline" or "noinline" or "asm" or "entry" or "panic" or "voidable" or
            "get" or "set" or "abstract" or "override" or "final" or "native" or "extern" or "section" or "aspect" or "failable",
        DefinitionContext.Interface => name is "get" or "set" or "voidable" or "failable",
        DefinitionContext.Callable => name is "voidable" or "failable",
        DefinitionContext.Signal => name is "static" or "capacity",
        DefinitionContext.External => name == "extern",
        _ => false,
    };

    private bool HasDefinition(DefinitionListSyntax? definitions, string name) =>
        definitions is not null && definitions.Items.Any(parameter => Text(parameter.Name).SequenceEqual(name));

    private SyntaxNode ParseAspectValue()
    {
        int start = Start;
        if (Match(TokenKind.OpenBracket) is null)
            return ParseApplication();
        var aspects = List(ParseApplication, TokenKind.CloseBracket);
        Expect(TokenKind.CloseBracket);
        return new AspectListSyntax(AtSpan(start), aspects);
    }

    private AspectApplicationSyntax ParseApplication()
    {
        int start = Start;
        var name = Name();
        ImmutableArray<ExpressionSyntax> args = [];
        if (Match(TokenKind.OpenParen) is not null)
        {
            args = List(() => ParseExpression(), TokenKind.CloseParen);
            Expect(TokenKind.CloseParen);
        }
        return new(AtSpan(start), name, args);
    }
}
