// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text;
using Vyr.Compiler.Diagnostics;

namespace Vyr.Compiler.Source;

// Identity is independent of path. Separate snapshots can use the same identity.
public sealed class SourceIdentity(string? path = null)
{
    public string? Path { get; } = path;
}

public readonly record struct TextSpan
{
    public TextSpan(int start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > int.MaxValue - start)
            throw new ArgumentOutOfRangeException(nameof(length));
        Start = start;
        Length = length;
    }

    public int Start { get; }
    public int Length { get; }
    public int End => Start + Length;
}

public readonly record struct LinePosition(int Line, int Column);
public readonly record struct SourceLocation(SourceText Source, TextSpan Span)
{
    public LinePosition Start => Source.GetLinePosition(Span.Start);
    public LinePosition End => Source.GetLinePosition(Span.End);
}

public sealed record SourceLoadResult(SourceText? Source, SourceDiagnostic? Diagnostic);

public sealed class SourceText
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly ImmutableArray<int> _lineStarts;

    private SourceText(SourceIdentity identity, string text)
    {
        Identity = identity;
        HasUtf8Bom = text.Length > 0 && text[0] == '\uFEFF';
        Text = HasUtf8Bom ? text[1..] : text;

        var lineStarts = ImmutableArray.CreateBuilder<int>();
        lineStarts.Add(0);
        for (int i = 0; i < Text.Length; i++)
        {
            if (Text[i] == '\r' && i + 1 < Text.Length && Text[i + 1] == '\n')
                i++;
            else if (Text[i] is not ('\r' or '\n'))
                continue;
            lineStarts.Add(i + 1);
        }
        _lineStarts = lineStarts.ToImmutable();
    }

    public SourceIdentity Identity { get; }
    public string? Path => Identity.Path;
    public string Text { get; }
    public bool HasUtf8Bom { get; }
    public int Length => Text.Length;
    public ImmutableArray<int> LineStarts => _lineStarts;

    public static SourceLoadResult Decode(ReadOnlySpan<byte> bytes, SourceIdentity? identity = null)
    {
        identity ??= new SourceIdentity();
        try
        {
            return new(new SourceText(identity, StrictUtf8.GetString(bytes)), null);
        }
        catch (DecoderFallbackException error)
        {
            return new(null, new("VYR2001", DiagnosticSeverity.Error, DiagnosticCategory.Source,
                "Source contains malformed UTF-8.", identity, ByteOffset: error.Index));
        }
    }

    public static SourceLoadResult ReadFile(string path)
    {
        var identity = new SourceIdentity(path);
        try
        {
            return Decode(File.ReadAllBytes(path), identity);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new(null, new("VYR2002", DiagnosticSeverity.Error, DiagnosticCategory.Source,
                error.Message, identity));
        }
    }

    public LinePosition GetLinePosition(int offset)
    {
        if ((uint)offset > (uint)Length)
            throw new ArgumentOutOfRangeException(nameof(offset));

        int index = _lineStarts.BinarySearch(offset);
        int line = index >= 0 ? index : ~index - 1;
        return new(line, offset - _lineStarts[line]);
    }

    public ReadOnlySpan<char> Slice(TextSpan span) => Text.AsSpan(span.Start, span.Length);
}
