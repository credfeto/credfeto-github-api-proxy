using System;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static partial class ResponseCachePolicy
{
    private const string GET_METHOD = "GET";

    private const string POST_METHOD = "POST";

    private const string GRAPHQL_PATH = "/graphql";

    public static bool IsCacheable(string method, string url, GraphQLRequest? graphQL)
    {
        if (StringComparer.Ordinal.Equals(x: method, y: GET_METHOD))
        {
            return true;
        }

        return StringComparer.Ordinal.Equals(x: method, y: POST_METHOD)
            && IsGraphQLPath(url)
            && IsGraphQLQuery(graphQL);
    }

    private static bool IsGraphQLPath(string url)
    {
        return url.StartsWith(value: GRAPHQL_PATH, comparisonType: StringComparison.Ordinal)
            && (url.Length == GRAPHQL_PATH.Length || url[GRAPHQL_PATH.Length] == '?');
    }

    private static bool IsGraphQLQuery(GraphQLRequest? graphQL)
    {
        if (graphQL?.Query is not { } query)
        {
            return false;
        }

        return graphQL.Document is { } document
            ? GraphQLMutationParser.ContainsOnlyQueries(document)
            : !MutationOrSubscription().IsMatch(query);
    }

    // Only consulted when the document does not parse: a parsed document is cacheable only when every
    // operation in it is a query, so a mutation after a comment, a fragment or another operation is never
    // answered from the cache instead of reaching GitHub.
    // The JavaScript original's \s includes the byte-order mark and its \b is ASCII-only;
    // both are spelt out here so a BOM-prefixed or Unicode-suffixed mutation is never cached.
    [GeneratedRegex(
        pattern: @"^[\s﻿]*(?:mutation|subscription)(?![A-Za-z0-9_])",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MutationOrSubscription();
}
