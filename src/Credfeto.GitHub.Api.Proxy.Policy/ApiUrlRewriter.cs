using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Clients that follow an absolute api.github.com URL from a response would bypass the proxy and send it a
// proxy-only token, so every such URL in response headers and JSON string values is pointed back at the proxy.
// html_url values are never touched: they use the github.com web host, which the pattern does not match.
// The same pass reports viewerCanMergeAsAdmin as false, so a client is never told it could bypass branch protection.
public static partial class ApiUrlRewriter
{
    // Values nested deeper than this are left alone, matching the depth bound of the original JSON walk.
    private const int MAX_REWRITE_DEPTH = 51;

    private const byte QUOTE = (byte)'"';

    private const byte BACKSLASH = (byte)'\\';

    private static readonly byte[] ApiHostUtf8 = Encoding.UTF8.GetBytes(GitHubUpstream.API_HOST);

    private static readonly byte[] FieldNameUtf8 = Encoding.UTF8.GetBytes(AdminMergeMaskKeys.FIELD_NAME);

    private static readonly byte[] FalseUtf8 = "false"u8.ToArray();

    public static string RewriteText(string text, string proxyOrigin)
    {
        // An evaluator rather than a replacement string: proxyOrigin comes from the client's Host header, so
        // "$&"-style sequences in it must stay literal instead of being expanded as substitution tokens.
        return text.Contains(value: GitHubUpstream.API_HOST, comparisonType: StringComparison.Ordinal)
            ? ApiGitHubUrl().Replace(input: text, evaluator: _ => proxyOrigin)
            : text;
    }

    // graphQLQuery is the request's query for a GraphQL response, or null for REST. Admin-merge masking runs in
    // the same pass as the URL rewrite; without a query only the field's own name is masked, as the original did.
    public static ReadOnlyMemory<byte> RewriteJsonBody(
        ReadOnlyMemory<byte> body,
        string proxyOrigin,
        string? graphQLQuery
    )
    {
        ReadOnlySpan<byte> span = body.Span;

        if (span.IndexOf(ApiHostUtf8) < 0 && (graphQLQuery is null || CannotHoldMaskedField(span, graphQLQuery)))
        {
            return body;
        }

        try
        {
            List<JsonBodySplice.Edit> replacements = FindReplacements(
                body: body,
                proxyOrigin: proxyOrigin,
                maskKeys: AdminMergeMaskKeys.ForQuery(graphQLQuery)
            );

            return JsonBodySplice.Apply(body: body, edits: CollectionsMarshal.AsSpan(replacements));
        }
        catch (JsonException)
        {
            return body;
        }
    }

    // With no alias in the query only the field's own name is masked, and with no escape in the body that name
    // can only appear verbatim, so a body without it has nothing to mask and the reader pass can be skipped.
    private static bool CannotHoldMaskedField(ReadOnlySpan<byte> body, string graphQLQuery)
    {
        return !graphQLQuery.Contains(value: AdminMergeMaskKeys.FIELD_NAME, comparisonType: StringComparison.Ordinal)
            && body.IndexOf(FieldNameUtf8) < 0
            && body.IndexOf(BACKSLASH) < 0;
    }

    private static List<JsonBodySplice.Edit> FindReplacements(
        ReadOnlyMemory<byte> body,
        string proxyOrigin,
        IReadOnlySet<string> maskKeys
    )
    {
        List<JsonBodySplice.Edit> replacements = [];
        Utf8JsonReader reader = new(jsonData: body.Span, options: JsonBodySplice.ReaderOptions);

        if (!reader.Read() || reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
        {
            return replacements;
        }

        bool valueIsMasked = false;

        while (reader.Read())
        {
            bool isMaskedValue = valueIsMasked;
            valueIsMasked = false;

            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    valueIsMasked = IsMaskKey(reader: in reader, maskKeys: maskKeys);

                    break;

                // Masking ignores the URL depth bound: this reader never recurses, so no depth can hide the field.
                case JsonTokenType.True when isMaskedValue:
                    replacements.Add(CreateReplacement(reader: in reader, utf8Json: FalseUtf8));

                    break;

                case JsonTokenType.String when reader.CurrentDepth <= MAX_REWRITE_DEPTH:
                    AddUrlReplacement(reader: in reader, proxyOrigin: proxyOrigin, replacements: replacements);

                    break;
            }
        }

        return replacements;
    }

    private static bool IsMaskKey(in Utf8JsonReader reader, IReadOnlySet<string> maskKeys)
    {
        try
        {
            foreach (string key in maskKeys)
            {
                if (reader.ValueTextEquals(key))
                {
                    return true;
                }
            }

            return false;
        }
        catch (InvalidOperationException)
        {
            // Thrown when the name holds a lone UTF-16 surrogate escape, which can never match an ASCII GraphQL name.
            return false;
        }
    }

    private static JsonBodySplice.Edit CreateReplacement(in Utf8JsonReader reader, byte[] utf8Json)
    {
        int start = (int)reader.TokenStartIndex;

        return new(Start: start, Length: (int)reader.BytesConsumed - start, Utf8Json: utf8Json);
    }

    private static void AddUrlReplacement(
        in Utf8JsonReader reader,
        string proxyOrigin,
        List<JsonBodySplice.Edit> replacements
    )
    {
        if (!reader.ValueIsEscaped && reader.ValueSpan.IndexOf(ApiHostUtf8) < 0)
        {
            return;
        }

        if (!TryGetString(reader: in reader, out string value))
        {
            return;
        }

        string rewritten = RewriteText(text: value, proxyOrigin: proxyOrigin);

        if (StringComparer.Ordinal.Equals(x: value, y: rewritten))
        {
            return;
        }

        replacements.Add(CreateReplacement(reader: in reader, utf8Json: EncodeJsonString(rewritten)));
    }

    private static bool TryGetString(in Utf8JsonReader reader, out string value)
    {
        try
        {
            value = reader.GetString() ?? string.Empty;

            return true;
        }
        catch (InvalidOperationException)
        {
            // Thrown when the value holds invalid UTF-8 or a lone UTF-16 surrogate escape. Only that value is left
            // alone, so one undecodable string can neither switch off masking nor stop other URLs being rewritten.
            value = string.Empty;

            return false;
        }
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

    // Case-sensitive and ASCII-only after the host, like the JavaScript original, so a lookalike host such as
    // api.github.com.evil.com is left alone while api.github.com:443 and api.github.com/... are rewritten.
    [GeneratedRegex(
        pattern: @"https://api\.github\.com(?![A-Za-z0-9_.-])",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex ApiGitHubUrl();
}
