using System;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static partial class ResponseCachePolicy
{
    private const string GET_METHOD = "GET";

    private const string POST_METHOD = "POST";

    private const string GRAPHQL_PATH = "/graphql";

    private const string QUERY_PROPERTY = "query";

    private const int TIMEOUT_MILLISECONDS = 1000;

    public static bool IsCacheable(string method, string url, JsonElement? body)
    {
        if (StringComparer.Ordinal.Equals(x: method, y: GET_METHOD))
        {
            return true;
        }

        return StringComparer.Ordinal.Equals(x: method, y: POST_METHOD) && IsGraphQLPath(url) && IsGraphQLQuery(body);
    }

    private static bool IsGraphQLPath(string url)
    {
        return url.StartsWith(value: GRAPHQL_PATH, comparisonType: StringComparison.Ordinal)
            && (url.Length == GRAPHQL_PATH.Length || url[GRAPHQL_PATH.Length] == '?');
    }

    private static bool IsGraphQLQuery(JsonElement? body)
    {
        return body is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty(propertyName: QUERY_PROPERTY, out JsonElement query)
            && query.ValueKind == JsonValueKind.String
            && !MutationOrSubscription().IsMatch(query.GetString() ?? string.Empty);
    }

    // The JavaScript original's \s includes the byte-order mark and its \b is ASCII-only;
    // both are spelt out here so a BOM-prefixed or Unicode-suffixed mutation is never cached.
    [GeneratedRegex(
        pattern: @"^[\s﻿]*(?:mutation|subscription)(?![A-Za-z0-9_])",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MutationOrSubscription();
}
