using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

public static class ProxyHeaders
{
    public const string ETAG = "etag";

    // HeaderNames has no constant for this one, nor for the X-Forwarded-* headers below.
    private const string PROXY_CONNECTION = "proxy-connection";

    // The proxy chooses the upstream host and credentials itself, forces an identity encoding so JSON bodies
    // can be rewritten, sends its own If-None-Match and never passes on the client's forwarding chain;
    // connection-level headers belong to each hop and are set by the HTTP stacks.
    private static readonly IReadOnlySet<string> ExcludedRequestHeaders = new HashSet<string>(
        collection:
        [
            HeaderNames.Host,
            HeaderNames.Authorization,
            HeaderNames.IfNoneMatch,
            "x-forwarded-for",
            "x-forwarded-host",
            "x-forwarded-proto",
            HeaderNames.AcceptEncoding,
            HeaderNames.ContentLength,
            HeaderNames.TransferEncoding,
            HeaderNames.Connection,
            HeaderNames.KeepAlive,
            HeaderNames.Upgrade,
            PROXY_CONNECTION,
            HeaderNames.TE,
            HeaderNames.Trailer,
            HeaderNames.Expect,
        ],
        comparer: StringComparer.OrdinalIgnoreCase
    );

    // Kestrel frames the response to the client itself, so the upstream connection's framing is dropped.
    private static readonly IReadOnlySet<string> HopByHopResponseHeaders = new HashSet<string>(
        collection:
        [
            HeaderNames.TransferEncoding,
            HeaderNames.Connection,
            HeaderNames.KeepAlive,
            HeaderNames.Upgrade,
            PROXY_CONNECTION,
            HeaderNames.Trailer,
        ],
        comparer: StringComparer.OrdinalIgnoreCase
    );

    public static void CopyRequestHeaders(IHeaderDictionary source, HttpRequestMessage destination)
    {
        foreach ((string name, StringValues values) in source)
        {
            if (ExcludedRequestHeaders.Contains(name))
            {
                continue;
            }

            if (!destination.Headers.TryAddWithoutValidation(name: name, values: values.AsEnumerable()))
            {
                destination.Content?.Headers.TryAddWithoutValidation(name: name, values: values.AsEnumerable());
            }
        }
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Collect(HttpRequestMessage request)
    {
        Dictionary<string, IReadOnlyList<string>> headers = [with(StringComparer.OrdinalIgnoreCase)];
        AddAll(target: headers, source: request.Headers.NonValidated);

        if (request.Content is not null)
        {
            AddAll(target: headers, source: request.Content.Headers.NonValidated);
        }

        return headers;
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Collect(HttpResponseMessage response)
    {
        Dictionary<string, IReadOnlyList<string>> headers = [with(StringComparer.OrdinalIgnoreCase)];
        AddAll(target: headers, source: response.Headers.NonValidated);
        AddAll(target: headers, source: response.Content.Headers.NonValidated);

        return headers;
    }

    // Every URL pointing at api.github.com (Link, Location and the like) is pointed back at the proxy so a
    // client following it never bypasses the proxy.
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Rewrite(
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
        string proxyOrigin
    )
    {
        return headers
            .Where(static header => !HopByHopResponseHeaders.Contains(header.Key))
            .ToDictionary(
                keySelector: static header => header.Key,
                elementSelector: header => RewriteValues(values: header.Value, proxyOrigin: proxyOrigin),
                comparer: StringComparer.OrdinalIgnoreCase
            );
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Overlay(
        IReadOnlyDictionary<string, IReadOnlyList<string>> original,
        IReadOnlyDictionary<string, IReadOnlyList<string>> replacements
    )
    {
        Dictionary<string, IReadOnlyList<string>> merged = new(
            collection: original,
            comparer: StringComparer.OrdinalIgnoreCase
        );

        foreach ((string name, IReadOnlyList<string> values) in replacements)
        {
            merged[name] = values;
        }

        return merged;
    }

    public static string? SingleValue(IReadOnlyDictionary<string, IReadOnlyList<string>> headers, string name)
    {
        return headers.TryGetValue(key: name, out IReadOnlyList<string>? values) && values.Count == 1
            ? values[0]
            : null;
    }

    public static void Apply(
        HttpResponse response,
        int statusCode,
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers
    )
    {
        response.StatusCode = statusCode;

        foreach ((string name, IReadOnlyList<string> values) in headers)
        {
            response.Headers[name] = new StringValues([.. values]);
        }
    }

    private static IReadOnlyList<string> RewriteValues(IReadOnlyList<string> values, string proxyOrigin)
    {
        return [.. values.Select(value => ApiUrlRewriter.RewriteText(text: value, proxyOrigin: proxyOrigin))];
    }

    private static void AddAll(Dictionary<string, IReadOnlyList<string>> target, HttpHeadersNonValidated source)
    {
        foreach ((string name, HeaderStringValues values) in source)
        {
            target[name] = [.. values];
        }
    }
}
