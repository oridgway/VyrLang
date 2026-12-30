// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Diagnostics;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Syntax;

internal sealed partial class Parser(SourceText source)
{
    private const int MaximumNesting = 128;
    private readonly Lexer _lexer = new(source);
    private readonly List<SyntaxToken> _tokens = [];
    private readonly List<(int Offset, int DiagnosticCount)> _tokenEnds = [];
    private readonly List<SyntaxToken> _missing = [];
    private readonly List<SyntaxToken> _skipped = [];
    private readonly List<SourceDiagnostic> _diagnostics = [];
    private int _index;
    private int _end;
    private int _depth;
    private readonly HashSet<int> _failedTypeTrials = [];
    private SyntaxToken? _pendingAngle;

    internal SyntaxTree Parse()
    {
        var imports = ImmutableArray.CreateBuilder<ImportSyntax>();
        var items = ImmutableArray.CreateBuilder<SyntaxNode>();
        while (At(TokenKind.ImportKeyword))
            imports.Add(ParseImport());
        while (!At(TokenKind.EndOfFile))
        {
            int progress = Start;
            items.Add(ParseModuleItem());
            EnsureProgress(progress);
        }

        var root = new ModuleSyntax(new(source, new(0, source.Length)), imports.ToImmutable(), items.ToImmutable(), Current);
        return new(source, root, [.. _tokens], [.. _missing], [.. _skipped],
            [.. _diagnostics.Concat(_lexer.Diagnostics).OrderBy(diagnostic => diagnostic.Location?.Span.Start)]);
    }

    private SyntaxToken Peek(int ahead)
    {
        if (_pendingAngle is { } angle)
        {
            if (ahead == 0)
                return angle;
            ahead--;
        }

        int wanted = _index + ahead;
        while (_tokens.Count <= wanted)
        {
            if (_tokens.Count > 0 && _tokens[^1].Kind == TokenKind.EndOfFile)
                return _tokens[^1];
            AppendToken(_lexer.ReadToken());
        }
        return _tokens[wanted];
    }

    private SyntaxToken Current => Peek(0);
    private int Start => Current.Span.Start;
    private TokenKind Kind => Current.Kind;
    private bool At(TokenKind kind) => Kind == kind;
    private bool Word(string word) => IsWord(Current, word);
    private bool IsWord(SyntaxToken token, string word) =>
        token.Kind == TokenKind.Identifier && Text(token).SequenceEqual(word);
    private ReadOnlySpan<char> Text(SyntaxToken token) => source.Slice(token.Span);
    private SourceLocation AtSpan(int start) => new(source, new(start, Math.Max(0, _end - start)));

    private SyntaxToken Take()
    {
        var token = Current;
        if (_pendingAngle is not null)
            _pendingAngle = null;
        else if (token.Kind != TokenKind.EndOfFile)
            _index++;
        _end = token.Span.End;
        return token;
    }

    private SyntaxToken? Match(TokenKind kind) => At(kind) ? Take() : null;
    private SyntaxToken? MatchWord(string word) => Word(word) ? Take() : null;
    private SyntaxToken Expect(TokenKind kind) => Match(kind) ?? Missing(kind, $"Expected {kind}.");
    private SyntaxToken ExpectWord(string word) => MatchWord(word) ?? Missing(TokenKind.Identifier, $"Expected '{word}'.");
    private SyntaxToken Name() => Expect(TokenKind.Identifier);

    private SyntaxToken Missing(TokenKind kind, string message)
    {
        var token = new SyntaxToken(kind, new(Start, 0), [], IsMissing: true);
        _missing.Add(token);
        Report(message, token.Span);
        return token;
    }

    private bool ClosingAngle => Kind is TokenKind.Greater or TokenKind.ShiftRight;

    private void Greater()
    {
        if (At(TokenKind.ShiftRight))
        {
            var shift = Take();
            _end--;
            _pendingAngle = new(TokenKind.Greater, new(_end, 1), []);
        }
        else
        {
            Expect(TokenKind.Greater);
        }
    }

    private void Report(string message, TextSpan? span = null, string code = "VYR2201")
    {
        var location = span ?? Current.Span;
        if (_diagnostics.Count > 0 && _diagnostics[^1].Location?.Span.Start == location.Start)
            return;
        _diagnostics.Add(new(code, DiagnosticSeverity.Error, DiagnosticCategory.Syntax,
            message, source.Identity, new SourceLocation(source, location)));
    }

    private SyntaxToken Skip()
    {
        var token = Take();
        if (token.Kind != TokenKind.EndOfFile)
            _skipped.Add(token);
        return token;
    }

    private void EnsureProgress(int previous)
    {
        if (!At(TokenKind.EndOfFile) && Start == previous)
            Skip();
    }

    private bool Enter()
    {
        if (_depth < MaximumNesting)
        {
            _depth++;
            return true;
        }
        Report("Syntax nesting limit exceeded.", code: "VYR2202");
        return false;
    }

    private T? TryMappingHead<T>(Func<T?> parse) where T : class
    {
        int key = Start;
        if (_failedTypeTrials.Contains(key))
            return null;

        // Commit only the input preceding the trial. In particular, a trial can
        // enter a raw assembly body through an expression inside a type extent.
        RewindLookahead();
        int index = _index, end = _end, diagnostics = _diagnostics.Count;
        int missing = _missing.Count, skipped = _skipped.Count;
        var angle = _pendingAngle;
        var lexer = _lexer.SavePosition();
        var result = parse();
        if (result is not null && _missing.Count == missing && _diagnostics.Count == diagnostics)
            return result;

        _index = index;
        _end = end;
        _pendingAngle = angle;
        _tokens.RemoveRange(index, _tokens.Count - index);
        _tokenEnds.RemoveRange(index, _tokenEnds.Count - index);
        _lexer.RestorePosition(lexer);
        _missing.RemoveRange(missing, _missing.Count - missing);
        _skipped.RemoveRange(skipped, _skipped.Count - skipped);
        _diagnostics.RemoveRange(diagnostics, _diagnostics.Count - diagnostics);
        _failedTypeTrials.Add(key);
        return null;
    }

    private void RewindLookahead()
    {
        if (_index == _tokens.Count)
            return;
        _lexer.RestorePosition(_index == 0 ? (0, 0) : _tokenEnds[_index - 1]);
        _tokens.RemoveRange(_index, _tokens.Count - _index);
        _tokenEnds.RemoveRange(_index, _tokenEnds.Count - _index);
    }

    private void AppendToken(SyntaxToken token)
    {
        _tokens.Add(token);
        _tokenEnds.Add(_lexer.SavePosition());
    }

    private ImmutableArray<T> List<T>(Func<T> parse, TokenKind close, bool allowEmpty = true, bool trailing = false,
        Func<bool>? startsNext = null)
    {
        var items = ImmutableArray.CreateBuilder<T>();
        if (allowEmpty && At(close))
            return [];
        do
        {
            int previous = Start;
            items.Add(parse());
            if (Match(TokenKind.Comma) is null)
            {
                if (Start == previous || startsNext?.Invoke() != true)
                    break;
                Missing(TokenKind.Comma, "Expected a comma between list items.");
                continue;
            }
            if (At(close))
            {
                if (!trailing)
                    Report("Trailing comma is prohibited here.");
                break;
            }
        }
        while (!At(TokenKind.EndOfFile));
        return items.ToImmutable();
    }
}
