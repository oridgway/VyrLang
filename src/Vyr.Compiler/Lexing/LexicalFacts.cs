// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

namespace Vyr.Compiler.Lexing;

internal static class LexicalFacts
{
    internal static bool IsIdentifierStart(char c) => char.IsAsciiLetter(c) || c == '_';
    internal static bool IsIdentifierPart(char c) => IsIdentifierStart(c) || char.IsAsciiDigit(c);
    internal static bool IsLineBreak(char c) => c is '\r' or '\n';

    internal static int DigitValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => int.MaxValue,
    };

    internal static TokenKind Keyword(ReadOnlySpan<char> text) => text switch
    {
        "import" => TokenKind.ImportKeyword,
        "export" => TokenKind.ExportKeyword,
        "var" => TokenKind.VarKeyword,
        "const" => TokenKind.ConstKeyword,
        "class" => TokenKind.ClassKeyword,
        "interface" => TokenKind.InterfaceKeyword,
        "allocator" => TokenKind.AllocatorKeyword,
        "aspect" => TokenKind.AspectKeyword,
        "signal" => TokenKind.SignalKeyword,
        "type" => TokenKind.TypeKeyword,
        "layout" => TokenKind.LayoutKeyword,
        "enum" => TokenKind.EnumKeyword,
        "readonly" => TokenKind.ReadonlyKeyword,
        "volatile" => TokenKind.VolatileKeyword,
        "public" => TokenKind.PublicKeyword,
        "private" => TokenKind.PrivateKeyword,
        "protected" => TokenKind.ProtectedKeyword,
        "padding" => TokenKind.PaddingKeyword,
        "function" => TokenKind.FunctionKeyword,
        "constructor" => TokenKind.ConstructorKeyword,
        "this" => TokenKind.ThisKeyword,
        "extends" => TokenKind.ExtendsKeyword,
        "implements" => TokenKind.ImplementsKeyword,
        "super" => TokenKind.SuperKeyword,
        "new" => TokenKind.NewKeyword,
        "construct" => TokenKind.ConstructKeyword,
        "on" => TokenKind.OnKeyword,
        "release" => TokenKind.ReleaseKeyword,
        "defer" => TokenKind.DeferKeyword,
        "asm" => TokenKind.AsmKeyword,
        "if" => TokenKind.IfKeyword,
        "else" => TokenKind.ElseKeyword,
        "switch" => TokenKind.SwitchKeyword,
        "case" => TokenKind.CaseKeyword,
        "default" => TokenKind.DefaultKeyword,
        "while" => TokenKind.WhileKeyword,
        "for" => TokenKind.ForKeyword,
        "break" => TokenKind.BreakKeyword,
        "continue" => TokenKind.ContinueKeyword,
        "return" => TokenKind.ReturnKeyword,
        "fail" => TokenKind.FailKeyword,
        "failed" => TokenKind.FailedKeyword,
        "yield" => TokenKind.YieldKeyword,
        "discard" => TokenKind.DiscardKeyword,
        "assert" => TokenKind.AssertKeyword,
        "view" => TokenKind.ViewKeyword,
        "writable" => TokenKind.WritableKeyword,
        "addr" => TokenKind.AddrKeyword,
        "at" => TokenKind.AtKeyword,
        "as" => TokenKind.AsKeyword,
        "void" => TokenKind.VoidKeyword,
        "never" => TokenKind.NeverKeyword,
        "uninitialized" => TokenKind.UninitializedKeyword,
        "true" => TokenKind.TrueKeyword,
        "false" => TokenKind.FalseKeyword,
        _ => TokenKind.Identifier,
    };

    internal static ContextualKeyword Contextual(ReadOnlySpan<char> text) => text switch
    {
        "static" => ContextualKeyword.Static,
        "abstract" => ContextualKeyword.Abstract,
        "final" => ContextualKeyword.Final,
        "inline" => ContextualKeyword.Inline,
        "noinline" => ContextualKeyword.Noinline,
        "native" => ContextualKeyword.Native,
        "extern" => ContextualKeyword.Extern,
        "entry" => ContextualKeyword.Entry,
        "panic" => ContextualKeyword.Panic,
        "voidable" => ContextualKeyword.Voidable,
        "get" => ContextualKeyword.Get,
        "set" => ContextualKeyword.Set,
        "override" => ContextualKeyword.Override,
        "error" => ContextualKeyword.Error,
        "failable" => ContextualKeyword.Failable,
        "from" => ContextualKeyword.From,
        "before" => ContextualKeyword.Before,
        "after" => ContextualKeyword.After,
        "alignment" => ContextualKeyword.Alignment,
        "section" => ContextualKeyword.Section,
        "replace" => ContextualKeyword.Replace,
        "embedded" => ContextualKeyword.Embedded,
        "capacity" => ContextualKeyword.Capacity,
        "length" => ContextualKeyword.Length,
        "input" => ContextualKeyword.Input,
        "output" => ContextualKeyword.Output,
        "inout" => ContextualKeyword.Inout,
        "clobber" => ContextualKeyword.Clobber,
        _ => ContextualKeyword.None,
    };

    internal static (TokenKind Kind, int Width) Punctuation(ReadOnlySpan<char> text)
    {
        if (text.Length >= 3)
        {
            var kind = text[..3] switch
            {
                "<<=" => TokenKind.ShiftLeftEquals,
                ">>=" => TokenKind.ShiftRightEquals,
                _ => TokenKind.Bad,
            };
            if (kind != TokenKind.Bad)
                return (kind, 3);
        }

        if (text.Length >= 2)
        {
            var kind = text[..2] switch
            {
                ".." => TokenKind.DotDot,
                "<<" => TokenKind.ShiftLeft,
                ">>" => TokenKind.ShiftRight,
                "<=" => TokenKind.LessEquals,
                ">=" => TokenKind.GreaterEquals,
                "==" => TokenKind.EqualsEquals,
                "!=" => TokenKind.BangEquals,
                "&&" => TokenKind.AmpersandAmpersand,
                "||" => TokenKind.PipePipe,
                "+=" => TokenKind.PlusEquals,
                "-=" => TokenKind.MinusEquals,
                "*=" => TokenKind.StarEquals,
                "/=" => TokenKind.SlashEquals,
                "%=" => TokenKind.PercentEquals,
                "&=" => TokenKind.AmpersandEquals,
                "|=" => TokenKind.PipeEquals,
                "^=" => TokenKind.CaretEquals,
                "++" => TokenKind.PlusPlus,
                "--" => TokenKind.MinusMinus,
                _ => TokenKind.Bad,
            };
            if (kind != TokenKind.Bad)
                return (kind, 2);
        }

        return (text[0] switch
        {
            '(' => TokenKind.OpenParen,
            ')' => TokenKind.CloseParen,
            '[' => TokenKind.OpenBracket,
            ']' => TokenKind.CloseBracket,
            '{' => TokenKind.OpenBrace,
            '}' => TokenKind.CloseBrace,
            '.' => TokenKind.Dot,
            ',' => TokenKind.Comma,
            ':' => TokenKind.Colon,
            ';' => TokenKind.Semicolon,
            '?' => TokenKind.Question,
            '+' => TokenKind.Plus,
            '-' => TokenKind.Minus,
            '*' => TokenKind.Star,
            '/' => TokenKind.Slash,
            '%' => TokenKind.Percent,
            '&' => TokenKind.Ampersand,
            '|' => TokenKind.Pipe,
            '^' => TokenKind.Caret,
            '~' => TokenKind.Tilde,
            '!' => TokenKind.Bang,
            '<' => TokenKind.Less,
            '>' => TokenKind.Greater,
            '=' => TokenKind.Equals,
            _ => TokenKind.Bad,
        }, 1);
    }

    internal static bool IsProhibited(TokenKind kind) => kind is
        TokenKind.ShiftLeftEquals or TokenKind.ShiftRightEquals or
        TokenKind.PlusEquals or TokenKind.MinusEquals or TokenKind.StarEquals or
        TokenKind.SlashEquals or TokenKind.PercentEquals or TokenKind.AmpersandEquals or
        TokenKind.PipeEquals or TokenKind.CaretEquals or TokenKind.PlusPlus or TokenKind.MinusMinus;
}
