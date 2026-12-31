// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;

namespace Vyr.LanguageServer;

/// <summary>
/// Minimal, allocation-safe <c>Content-Length</c> framed JSON-RPC 2.0 transport
/// over arbitrary <see cref="Stream"/> pairs (standard input/output in production,
/// pipes in integration tests). Writes are serialized with a lock so concurrent
/// diagnostic notifications can never interleave with request responses.
/// </summary>
public sealed class JsonRpcTransport(Stream input, Stream output) : IDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public async Task<JsonDocument?> ReadMessageAsync(CancellationToken cancellationToken)
    {
        int contentLength = -1;
        while (true)
        {
            string? line = await ReadHeaderLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
                return null;
            if (line.Length == 0)
                break;
            const string prefix = "Content-Length:";
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(line[prefix.Length..].Trim(), out int parsed) && parsed >= 0)
            {
                contentLength = parsed;
            }
        }

        if (contentLength < 0)
            return null;

        byte[] buffer = new byte[contentLength];
        int offset = 0;
        while (offset < contentLength)
        {
            int read = await input.ReadAsync(buffer.AsMemory(offset, contentLength - offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return null;
            offset += read;
        }

        return JsonDocument.Parse(buffer);
    }

    public async Task SendResponseAsync(JsonElement id, object? result, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            writer.WritePropertyName("result");
            JsonSerializer.Serialize(writer, result, JsonOptions);
            writer.WriteEndObject();
        }
        await WriteFrameAsync(stream.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    public async Task SendErrorAsync(JsonElement? id, int code, string message, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            if (id is { } validId)
                validId.WriteTo(writer);
            else
                writer.WriteNullValue();
            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        await WriteFrameAsync(stream.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    public async Task SendNotificationAsync<T>(string method, T @params, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            JsonSerializer.Serialize(writer, @params, JsonOptions);
            writer.WriteEndObject();
        }
        await WriteFrameAsync(stream.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteFrameAsync(byte[] payload, CancellationToken cancellationToken)
    {
        byte[] header = Utf8NoBom.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<string?> ReadHeaderLineAsync(CancellationToken cancellationToken)
    {
        var bytes = new List<byte>(64);
        byte[] single = new byte[1];
        while (true)
        {
            int read = await input.ReadAsync(single.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return bytes.Count == 0 ? null : Utf8NoBom.GetString(bytes.ToArray());
            byte b = single[0];
            if (b == '\n')
                break;
            if (b != '\r')
                bytes.Add(b);
        }
        return Utf8NoBom.GetString(bytes.ToArray());
    }

    public void Dispose() => _writeLock.Dispose();
}
