using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Clients that follow an absolute api.github.com URL from a response would bypass the proxy and send it a
// proxy-only token, so every such URL in response headers and JSON string values is pointed back at the proxy.
// html_url values are never touched: they use the github.com web host, which the pattern does not match.
public static partial class ApiUrlRewriter
{
    // Values nested deeper than this are left alone, matching the depth bound of the original JSON walk.
    private const int MAX_REWRITE_DEPTH = 51;

    private const int TIMEOUT_MILLISECONDS = 1000;

    private const byte QUOTE = (byte)'"';

    private static readonly byte[] ApiHostUtf8 = Encoding.UTF8.GetBytes(GitHubUpstream.API_HOST);

    // The original parser imposes no practical nesting limit; this reader never recurses, so none is needed here.
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = int.MaxValue };

    public static string RewriteText(string text, string proxyOrigin)
    {
        // An evaluator rather than a replacement string: proxyOrigin comes from the client's Host header, so
        // "$&"-style sequences in it must stay literal instead of being expanded as substitution tokens.
        return text.Contains(value: GitHubUpstream.API_HOST, comparisonType: StringComparison.Ordinal)
            ? ApiGitHubUrl().Replace(input: text, evaluator: _ => proxyOrigin)
            : text;
    }

    public static ReadOnlyMemory<byte> RewriteJsonBody(ReadOnlyMemory<byte> body, string proxyOrigin)
    {
        if (body.Span.IndexOf(ApiHostUtf8) < 0)
        {
            return body;
        }

        try
        {
            return Splice(body: body, replacements: FindReplacements(body: body, proxyOrigin: proxyOrigin));
        }
        catch (JsonException)
        {
            return body;
        }
        catch (InvalidOperationException)
        {
            // Thrown when a string value holds invalid UTF-8 or a lone UTF-16 surrogate escape.
            return body;
        }
    }

    private static List<StringReplacement> FindReplacements(ReadOnlyMemory<byte> body, string proxyOrigin)
    {
        List<StringReplacement> replacements = [];
        Utf8JsonReader reader = new(jsonData: body.Span, options: ReaderOptions);

        if (!reader.Read() || reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
        {
            return replacements;
        }

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.String && reader.CurrentDepth <= MAX_REWRITE_DEPTH)
            {
                AddReplacement(reader: ref reader, proxyOrigin: proxyOrigin, replacements: replacements);
            }
        }

        return replacements;
    }

    private static void AddReplacement(
        ref Utf8JsonReader reader,
        string proxyOrigin,
        List<StringReplacement> replacements
    )
    {
        if (!reader.ValueIsEscaped && reader.ValueSpan.IndexOf(ApiHostUtf8) < 0)
        {
            return;
        }

        string value = reader.GetString() ?? string.Empty;
        string rewritten = RewriteText(text: value, proxyOrigin: proxyOrigin);

        if (StringComparer.Ordinal.Equals(x: value, y: rewritten))
        {
            return;
        }

        int start = (int)reader.TokenStartIndex;
        replacements.Add(
            new(Start: start, Length: (int)reader.BytesConsumed - start, Utf8Json: EncodeJsonString(rewritten))
        );
    }

    private static byte[] EncodeJsonString(string value)
    {
        ReadOnlySpan<byte> encoded = JsonEncodedText.Encode(value).EncodedUtf8Bytes;
        byte[] result = new byte[encoded.Length + 2];
        result[0] = QUOTE;
        encoded.CopyTo(result.AsSpan(1));
        result[^1] = QUOTE;

        return result;
    }

    private static ReadOnlyMemory<byte> Splice(ReadOnlyMemory<byte> body, List<StringReplacement> replacements)
    {
        if (replacements.Count == 0)
        {
            return body;
        }

        int length = body.Length;

        foreach (StringReplacement replacement in replacements)
        {
            length += replacement.Utf8Json.Length - replacement.Length;
        }

        ReadOnlySpan<byte> original = body.Span;
        byte[] result = new byte[length];
        int source = 0;
        int destination = 0;

        foreach (StringReplacement replacement in replacements)
        {
            int unchanged = replacement.Start - source;
            original.Slice(start: source, length: unchanged).CopyTo(result.AsSpan(destination));
            destination += unchanged;
            replacement.Utf8Json.CopyTo(result.AsSpan(destination));
            destination += replacement.Utf8Json.Length;
            source = replacement.Start + replacement.Length;
        }

        original[source..].CopyTo(result.AsSpan(destination));

        return result;
    }

    // Case-sensitive and ASCII-only after the host, like the JavaScript original, so a lookalike host such as
    // api.github.com.evil.com is left alone while api.github.com:443 and api.github.com/... are rewritten.
    [GeneratedRegex(
        pattern: @"https://api\.github\.com(?![A-Za-z0-9_.-])",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: TIMEOUT_MILLISECONDS
    )]
    private static partial Regex ApiGitHubUrl();

    [DebuggerDisplay("Start={Start}, Length={Length}")]
    private readonly record struct StringReplacement(int Start, int Length, byte[] Utf8Json);
}
