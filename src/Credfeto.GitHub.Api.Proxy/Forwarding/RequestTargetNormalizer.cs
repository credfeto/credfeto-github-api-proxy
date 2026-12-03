using System;
using System.Collections.Generic;
using Credfeto.GitHub.Api.Proxy.Policy;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// The blocklists and merge gate match the path they are given, so a dot-segment, backslash or encoded-dot
// path that GitHub would resolve to a gated endpoint has to be collapsed first, the way the WHATWG URL parser
// of the Node server did. The result is then canonicalised by Uri once, and exactly that string is both
// checked and sent upstream, so the checks and GitHub can never see different paths.
public static class RequestTargetNormalizer
{
    private const string CANONICAL_ORIGIN = "https://" + GitHubUpstream.API_HOST;

    private const string ROOT_PATH = "/";

    private const char PATH_SEPARATOR = '/';

    private const char QUERY_SEPARATOR = '?';

    private const char FRAGMENT_SEPARATOR = '#';

    private static readonly IReadOnlySet<string> SingleDotSegments = new HashSet<string>(
        collection: [".", "%2e"],
        comparer: StringComparer.OrdinalIgnoreCase
    );

    private static readonly IReadOnlySet<string> DoubleDotSegments = new HashSet<string>(
        collection: ["..", ".%2e", "%2e.", "%2e%2e"],
        comparer: StringComparer.OrdinalIgnoreCase
    );

    public static RequestTarget Normalize(string rawTarget)
    {
        string target = StripFragment(RemoveTabsAndNewLines(rawTarget));
        int queryStart = target.IndexOf(QUERY_SEPARATOR, StringComparison.Ordinal);
        string path = queryStart < 0 ? target : target[..queryStart];
        string query = queryStart < 0 ? string.Empty : target[queryStart..];

        string normalizedPath = RemoveDotSegments(StripAuthority(path.Replace(oldChar: '\\', newChar: PATH_SEPARATOR)));

        return Canonicalize(EnterprisePathNormalizer.Normalize(normalizedPath + query));
    }

    // The path always starts with a slash once the authority and dot-segments are removed, so it can only ever
    // follow the fixed origin's host; Uri escapes anything it would not accept rather than rejecting it.
    private static RequestTarget Canonicalize(string pathAndQuery)
    {
        Uri uri = new(uriString: CANONICAL_ORIGIN + pathAndQuery, uriKind: UriKind.Absolute);

        return new(PathAndQuery: uri.PathAndQuery, Path: uri.AbsolutePath);
    }

    private static string RemoveTabsAndNewLines(string value)
    {
        return value
            .Replace(oldValue: "\t", newValue: string.Empty, comparisonType: StringComparison.Ordinal)
            .Replace(oldValue: "\n", newValue: string.Empty, comparisonType: StringComparison.Ordinal)
            .Replace(oldValue: "\r", newValue: string.Empty, comparisonType: StringComparison.Ordinal);
    }

    private static string StripFragment(string value)
    {
        int fragmentStart = value.IndexOf(FRAGMENT_SEPARATOR, StringComparison.Ordinal);

        return fragmentStart < 0 ? value : value[..fragmentStart];
    }

    // A path starting with two slashes is read by the URL parser as //authority/path, so the authority is
    // dropped rather than becoming part of the path.
    private static string StripAuthority(string path)
    {
        if (!path.StartsWith(value: "//", comparisonType: StringComparison.Ordinal))
        {
            return path;
        }

        string afterSlashes = path[2..];
        int pathStart = afterSlashes.IndexOf(PATH_SEPARATOR, StringComparison.Ordinal);

        return pathStart < 0 ? ROOT_PATH : afterSlashes[pathStart..];
    }

    private static string RemoveDotSegments(string path)
    {
        string[] segments = path.Split(PATH_SEPARATOR);
        List<string> output = [];

        for (int index = 1; index < segments.Length; index++)
        {
            string segment = segments[index];
            bool isLast = index == segments.Length - 1;

            if (DoubleDotSegments.Contains(segment))
            {
                RemoveLast(output);
                AddTrailingSlash(output: output, isLast: isLast);
            }
            else if (SingleDotSegments.Contains(segment))
            {
                AddTrailingSlash(output: output, isLast: isLast);
            }
            else
            {
                output.Add(segment);
            }
        }

        return output.Count == 0 ? ROOT_PATH : ROOT_PATH + string.Join(separator: PATH_SEPARATOR, values: output);
    }

    private static void RemoveLast(List<string> output)
    {
        if (output.Count != 0)
        {
            output.RemoveAt(output.Count - 1);
        }
    }

    private static void AddTrailingSlash(List<string> output, bool isLast)
    {
        if (isLast)
        {
            output.Add(string.Empty);
        }
    }
}
