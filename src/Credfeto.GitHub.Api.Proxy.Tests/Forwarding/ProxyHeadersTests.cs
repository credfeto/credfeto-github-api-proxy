using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class ProxyHeadersTests : TestBase
{
    private const string PROXY_ORIGIN = "http://localhost:3000";

    [Fact]
    public static void CopyRequestHeadersSkipsTheExcludedHeaders()
    {
        HeaderDictionary source = new()
        {
            ["Host"] = "localhost:3000",
            ["Authorization"] = "token proxy-token",
            ["Proxy-Authorization"] = "Basic abc",
            ["Cookie"] = "session=1",
            ["If-None-Match"] = "\"abc\"",
            ["X-Forwarded-For"] = "10.0.0.1",
            ["Accept-Encoding"] = "gzip",
            ["Connection"] = "keep-alive",
            ["Accept"] = new StringValues(["application/json", "text/plain"]),
            ["X-GitHub-Api-Version"] = "2022-11-28",
            ["Content-Type"] = "application/json",
        };

        using HttpRequestMessage destination = new() { Content = new ByteArrayContent([]) };

        ProxyHeaders.CopyRequestHeaders(source: source, destination: destination);

        IReadOnlyDictionary<string, IReadOnlyList<string>> copied = ProxyHeaders.Collect(destination);

        Assert.Equal(
            expected: ["Accept", "Content-Type", "X-GitHub-Api-Version"],
            actual: copied.Keys.Order(StringComparer.Ordinal),
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: ["application/json", "text/plain"], actual: copied["accept"]);
        Assert.Equal(expected: ["application/json"], actual: copied["content-type"]);
    }

    [Fact]
    public static void CopyRequestHeadersDropsContentHeadersWhenThereIsNoContent()
    {
        HeaderDictionary source = new() { ["Content-Type"] = "application/json", ["Accept"] = "*/*" };

        using HttpRequestMessage destination = new();

        ProxyHeaders.CopyRequestHeaders(source: source, destination: destination);

        Assert.Equal(
            expected: ["Accept"],
            actual: ProxyHeaders.Collect(destination).Keys,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void CollectReadsResponseAndContentHeaders()
    {
        using HttpResponseMessage response = new() { Content = new StringContent("{}") };
        Assert.True(
            condition: response.Headers.TryAddWithoutValidation(name: "ETag", value: "\"abc\""),
            userMessage: "ETag"
        );

        IReadOnlyDictionary<string, IReadOnlyList<string>> headers = ProxyHeaders.Collect(response);

        Assert.Equal(expected: "\"abc\"", actual: ProxyHeaders.SingleValue(headers: headers, name: ProxyHeaders.ETAG));
        Assert.Equal(
            expected: "text/plain; charset=utf-8",
            actual: ProxyHeaders.SingleValue(headers: headers, name: "Content-Type")
        );
    }

    [Fact]
    public static void RewriteDropsHopByHopHeadersAndPointsUrlsAtTheProxy()
    {
        Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.Ordinal)
        {
            ["Transfer-Encoding"] = ["chunked"],
            ["Connection"] = ["close"],
            ["Link"] = ["<https://api.github.com/repos/alice/myrepo/issues?page=2>; rel=\"next\""],
            ["X-RateLimit-Remaining"] = ["4999"],
        };

        IReadOnlyDictionary<string, IReadOnlyList<string>> rewritten = ProxyHeaders.Rewrite(
            headers: headers,
            proxyOrigin: PROXY_ORIGIN
        );

        Assert.Equal(expected: 2, actual: rewritten.Count);
        Assert.Equal(
            expected: ["<" + PROXY_ORIGIN + "/repos/alice/myrepo/issues?page=2>; rel=\"next\""],
            actual: rewritten["link"]
        );
        Assert.Equal(expected: ["4999"], actual: rewritten["x-ratelimit-remaining"]);
    }

    [Fact]
    public static void OverlayReplacesMatchingHeadersAndKeepsTheRest()
    {
        Dictionary<string, IReadOnlyList<string>> original = new(StringComparer.Ordinal)
        {
            ["ETag"] = ["\"old\""],
            ["Content-Type"] = ["application/json"],
        };
        Dictionary<string, IReadOnlyList<string>> replacements = new(StringComparer.Ordinal) { ["etag"] = ["\"new\""] };

        IReadOnlyDictionary<string, IReadOnlyList<string>> merged = ProxyHeaders.Overlay(
            original: original,
            replacements: replacements
        );

        Assert.Equal(expected: 2, actual: merged.Count);
        Assert.Equal(expected: ["\"new\""], actual: merged["ETag"]);
        Assert.Equal(expected: ["application/json"], actual: merged["Content-Type"]);
    }

    [Fact]
    public static void SingleValueIsNullUnlessThereIsExactlyOneValue()
    {
        Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.Ordinal)
        {
            ["Vary"] = ["Accept", "Authorization"],
        };

        Assert.Null(ProxyHeaders.SingleValue(headers: headers, name: "Vary"));
        Assert.Null(ProxyHeaders.SingleValue(headers: headers, name: "ETag"));
    }

    [Fact]
    public static void ApplySetsTheStatusAndHeaders()
    {
        DefaultHttpContext context = new();
        Dictionary<string, IReadOnlyList<string>> headers = new(StringComparer.Ordinal)
        {
            ["Vary"] = ["Accept", "Authorization"],
            ["ETag"] = ["\"abc\""],
        };

        ProxyHeaders.Apply(response: context.Response, statusCode: StatusCodes.Status201Created, headers: headers);

        Assert.Equal(expected: StatusCodes.Status201Created, actual: context.Response.StatusCode);
        Assert.Equal(expected: ["Accept", "Authorization"], actual: context.Response.Headers.Vary.ToArray());
        Assert.Equal(expected: "\"abc\"", actual: context.Response.Headers.ETag.ToString());
    }
}
