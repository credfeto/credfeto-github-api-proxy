using System;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// With GH_HOST set to anything other than github.com, gh assumes GitHub Enterprise Server and sends REST calls
// under /api/v3 and GraphQL to /api/graphql; neither is configurable, so both are mapped back to the
// api.github.com shape before authentication, the blocklists and forwarding see the path.
public static class EnterprisePathNormalizer
{
    private const string ENTERPRISE_GRAPHQL_PATH = "/api/graphql";

    private const string GRAPHQL_PATH = "/graphql";

    private const string ENTERPRISE_REST_PREFIX = "/api/v3";

    private const string ROOT_PATH = "/";

    private const char QUERY_SEPARATOR = '?';

    private const char PATH_SEPARATOR = '/';

    public static string Normalize(string pathAndQuery)
    {
        return StripRestPrefix(RewriteGraphQLPath(pathAndQuery));
    }

    private static string RewriteGraphQLPath(string pathAndQuery)
    {
        return IsFollowedBy(pathAndQuery: pathAndQuery, path: ENTERPRISE_GRAPHQL_PATH, separator: QUERY_SEPARATOR)
            ? GRAPHQL_PATH + pathAndQuery[ENTERPRISE_GRAPHQL_PATH.Length..]
            : pathAndQuery;
    }

    private static string StripRestPrefix(string pathAndQuery)
    {
        if (!IsFollowedBy(pathAndQuery: pathAndQuery, path: ENTERPRISE_REST_PREFIX, separator: PATH_SEPARATOR))
        {
            return pathAndQuery;
        }

        string stripped = pathAndQuery[ENTERPRISE_REST_PREFIX.Length..];

        return stripped.Length == 0 ? ROOT_PATH : stripped;
    }

    private static bool IsFollowedBy(string pathAndQuery, string path, char separator)
    {
        return pathAndQuery.StartsWith(value: path, comparisonType: StringComparison.Ordinal)
            && (pathAndQuery.Length == path.Length || pathAndQuery[path.Length] == separator);
    }
}
