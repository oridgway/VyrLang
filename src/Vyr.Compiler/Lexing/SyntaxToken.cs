// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lexing;

public readonly record struct SyntaxTrivia(TriviaKind Kind, TextSpan Span, bool IsUnterminated = false);

public sealed record SyntaxToken(
    TokenKind Kind,
    TextSpan Span,
    ImmutableArray<SyntaxTrivia> LeadingTrivia,
    ContextualKeyword Contextual = ContextualKeyword.None,
    string? DecodedText = null,
    bool IsMalformed = false,
    bool IsMissing = false);

public sealed record LexResult(
    SourceText Source,
    ImmutableArray<SyntaxToken> Tokens,
    ImmutableArray<SourceDiagnostic> Diagnostics);
