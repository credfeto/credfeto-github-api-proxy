using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ResponseCacheKeyTests : TestBase
{
    private const string ORIGIN = "https://proxy.example.com";

    private const string URL = "/repos/alice/myrepo/issues";

    [Fact]
    public static void JoinsTheComponentsWithNul()
    {
        Assert.Equal(
            expected: "GET\0" + URL + "\0abc\0caller\0" + ORIGIN,
            actual: ResponseCacheKey.Build(
                method: "GET",
                url: URL,
                bodyHash: "abc",
                callerId: "caller",
                proxyOrigin: ORIGIN
            )
        );
    }

    [Fact]
    public static void IsStableForTheSameInputs()
    {
        Assert.Equal(
            expected: ResponseCacheKey.Build(
                method: "GET",
                url: URL,
                bodyHash: "abc",
                callerId: "caller-1",
                proxyOrigin: ORIGIN
            ),
            actual: ResponseCacheKey.Build(
                method: "GET",
                url: URL,
                bodyHash: "abc",
                callerId: "caller-1",
                proxyOrigin: ORIGIN
            )
        );
    }

    [Theory]
    [InlineData("POST", URL, "abc", "caller", ORIGIN)]
    [InlineData("GET", "/repos/alice/myrepo/pulls", "abc", "caller", ORIGIN)]
    [InlineData("GET", URL, "def", "caller", ORIGIN)]
    [InlineData("GET", URL, "abc", "caller-2", ORIGIN)]
    [InlineData("GET", URL, "abc", "caller", "https://proxy-two.example.com")]
    public static void EachComponentChangesTheKey(
        string method,
        string url,
        string bodyHash,
        string callerId,
        string proxyOrigin
    )
    {
        Assert.NotEqual(
            expected: ResponseCacheKey.Build(
                method: "GET",
                url: URL,
                bodyHash: "abc",
                callerId: "caller",
                proxyOrigin: ORIGIN
            ),
            actual: ResponseCacheKey.Build(
                method: method,
                url: url,
                bodyHash: bodyHash,
                callerId: callerId,
                proxyOrigin: proxyOrigin
            ),
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void PartialComponentsDoNotCollide()
    {
        Assert.NotEqual(
            expected: ResponseCacheKey.Build(method: "GET\0/x", url: "", bodyHash: "", callerId: "", proxyOrigin: ""),
            actual: ResponseCacheKey.Build(method: "GET", url: "/x", bodyHash: "", callerId: "", proxyOrigin: ""),
            comparer: StringComparer.Ordinal
        );
    }
}
