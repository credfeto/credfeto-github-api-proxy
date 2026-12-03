using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ApiUrlRewriterTests : TestBase
{
    private const string PROXY_ORIGIN = "https://proxy.example.com";

    private const string API_URL = "https://api.github.com/repos/alice/myrepo/issues/1";

    private const string PROXY_URL = PROXY_ORIGIN + "/repos/alice/myrepo/issues/1";

    [Theory]
    [InlineData(
        "https://api.github.com/repos/alice/myrepo/issues?page=2",
        PROXY_ORIGIN + "/repos/alice/myrepo/issues?page=2"
    )]
    [InlineData(
        "<https://api.github.com/repos/alice/myrepo/issues?page=2>; rel=\"next\", <https://api.github.com/repos/alice/myrepo/issues?page=5>; rel=\"last\"",
        "<"
            + PROXY_ORIGIN
            + "/repos/alice/myrepo/issues?page=2>; rel=\"next\", <"
            + PROXY_ORIGIN
            + "/repos/alice/myrepo/issues?page=5>; rel=\"last\""
    )]
    [InlineData("https://api.github.com:443/repos/alice/myrepo", PROXY_ORIGIN + ":443/repos/alice/myrepo")]
    [InlineData("https://api.github.com", PROXY_ORIGIN)]
    [InlineData("https://api.github.com\u00e9/x", PROXY_ORIGIN + "\u00e9/x")]
    public static void RewritesApiGitHubUrls(string text, string expected)
    {
        Assert.Equal(expected: expected, actual: ApiUrlRewriter.RewriteText(text: text, proxyOrigin: PROXY_ORIGIN));
    }

    [Theory]
    [InlineData("https://github.com/alice/myrepo/issues/1")]
    [InlineData("https://api.github.com.evil.com/phish")]
    [InlineData("https://api.github.com-evil.com/phish")]
    [InlineData("https://api.github.com_x/phish")]
    [InlineData("http://api.github.com/repos/alice/myrepo")]
    [InlineData("HTTPS://API.GITHUB.COM/repos/alice/myrepo")]
    [InlineData("https://uploads.github.com/repos/alice/myrepo/releases/1/assets")]
    [InlineData("api.github.com")]
    [InlineData("no urls here")]
    public static void LeavesOtherTextUnchanged(string text)
    {
        Assert.Equal(expected: text, actual: ApiUrlRewriter.RewriteText(text: text, proxyOrigin: PROXY_ORIGIN));
    }

    [Fact]
    public void ReturnsTheSameTextInstanceWhenTheHostIsAbsent()
    {
        const string text = "W/\"etag-value\"";

        Assert.Same(expected: text, actual: ApiUrlRewriter.RewriteText(text: text, proxyOrigin: PROXY_ORIGIN));
    }

    [Fact]
    public void TreatsSubstitutionPatternsInTheOriginLiterally()
    {
        const string trickyOrigin = "https://evil$&$1$`$'.example.com";

        string result = ApiUrlRewriter.RewriteText(
            text: "https://api.github.com/repos/alice/myrepo",
            proxyOrigin: trickyOrigin
        );

        Assert.Equal(expected: trickyOrigin + "/repos/alice/myrepo", actual: result);
    }

    [Theory]
    [InlineData("{\"url\":\"" + API_URL + "\"}", "{\"url\":\"" + PROXY_URL + "\"}")]
    [InlineData(
        "{\"subject\":{\"url\":\"https://api.github.com/notifications/threads/1\"}}",
        "{\"subject\":{\"url\":\"" + PROXY_ORIGIN + "/notifications/threads/1\"}}"
    )]
    [InlineData("[{\"url\":\"" + API_URL + "\"}]", "[{\"url\":\"" + PROXY_URL + "\"}]")]
    [InlineData("[\"" + API_URL + "\",\"" + API_URL + "\"]", "[\"" + PROXY_URL + "\",\"" + PROXY_URL + "\"]")]
    [InlineData(
        "{\"url\":\"" + API_URL + "\",\"html_url\":\"https://github.com/alice/myrepo/issues/1\"}",
        "{\"url\":\"" + PROXY_URL + "\",\"html_url\":\"https://github.com/alice/myrepo/issues/1\"}"
    )]
    [InlineData(
        "{\"body\":\"see https://api.github.com/a and https://api.github.com/b\"}",
        "{\"body\":\"see " + PROXY_ORIGIN + "/a and " + PROXY_ORIGIN + "/b\"}"
    )]
    [InlineData(
        "{\"url\":\"https:\\/\\/api.github.com\\/repos\\/alice\\/myrepo\"}",
        "{\"url\":\"" + PROXY_ORIGIN + "/repos/alice/myrepo\"}"
    )]
    [InlineData(
        "{\"bad\":\"\\ud800\",\"url\":\"" + API_URL + "\",\"https://api.github.com/\\ud800\":1}",
        "{\"bad\":\"\\ud800\",\"url\":\"" + PROXY_URL + "\",\"https://api.github.com/\\ud800\":1}"
    )]
    [InlineData(
        "{\"bad\":\"https://api.github.com/\\ud800\",\"url\":\"" + API_URL + "\"}",
        "{\"bad\":\"https://api.github.com/\\ud800\",\"url\":\"" + PROXY_URL + "\"}"
    )]
    public static void RewritesStringValuesInJsonBodies(string json, string expected)
    {
        Assert.Equal(expected: expected, actual: RewriteJson(json));
    }

    [Fact]
    public void KeepsEveryUnchangedByteExactly()
    {
        const string prefix = "{ \"number\" : 1.50e0,\n  \"title\":\"caf\\u00e9 \\\"quoted\\\"\",\n  \"url\" : ";
        const string suffix = " ,\"dup\":1,\"dup\":2 }";

        Assert.Equal(
            expected: prefix + "\"" + PROXY_URL + "\"" + suffix,
            actual: RewriteJson(prefix + "\"" + API_URL + "\"" + suffix)
        );
    }

    [Theory]
    [InlineData("{\"html_url\":\"https://github.com/alice/myrepo\"}")]
    [InlineData("{\"https://api.github.com/x\":1}")]
    [InlineData("{\"url\":\"https://api.github.com.evil.com/x\"}")]
    [InlineData("{\"url\":\"https://api\\u002egithub.com/x\"}")]
    [InlineData("\"" + API_URL + "\"")]
    [InlineData("not json{ " + API_URL)]
    [InlineData("{\"url\":\"" + API_URL + "\"} trailing")]
    [InlineData("{\"url\":\"" + API_URL + "\"")]
    [InlineData("{\"url\":\"" + API_URL + "\",}")]
    public static void ReturnsTheSameBodyInstanceWhenNothingIsRewritten(string json)
    {
        AssertBodyReturnedUnchanged(Encoding.UTF8.GetBytes(json));
    }

    [Fact]
    public void ReturnsTheSameBodyInstanceForInvalidUtf8InARewrittenString()
    {
        AssertBodyReturnedUnchanged([.. Encoding.UTF8.GetBytes("{\"url\":\"" + API_URL), 0xFF, .. "\"}"u8]);
    }

    [Fact]
    public void RewritesValuesAtTheDeepestWalkedLevel()
    {
        Assert.Equal(
            expected: Nested(depth: 51, value: PROXY_URL),
            actual: RewriteJson(Nested(depth: 51, value: API_URL))
        );
    }

    [Fact]
    public void LeavesValuesBelowTheDeepestWalkedLevelUnchanged()
    {
        AssertBodyReturnedUnchanged(Encoding.UTF8.GetBytes(Nested(depth: 52, value: API_URL)));
    }

    [Fact]
    public void RewritesShallowValuesInDeeplyNestedBodies()
    {
        string deep = new string(c: '[', count: 200) + new string(c: ']', count: 200);

        Assert.Equal(
            expected: "[\"" + PROXY_URL + "\"," + deep + "]",
            actual: RewriteJson("[\"" + API_URL + "\"," + deep + "]")
        );
    }

    [Fact]
    public void EncodesJsonSignificantCharactersInTheOrigin()
    {
        const string trickyOrigin = "https://evil\"\\.example.com";

        ReadOnlyMemory<byte> result = ApiUrlRewriter.RewriteJsonBody(
            body: Encoding.UTF8.GetBytes("{\"url\":\"" + API_URL + "\",\"n\":1}"),
            proxyOrigin: trickyOrigin,
            graphQLQuery: null
        );

        using JsonDocument document = JsonDocument.Parse(result);

        Assert.Equal(
            expected: trickyOrigin + "/repos/alice/myrepo/issues/1",
            actual: document.RootElement.GetProperty("url").GetString()
        );
        Assert.Equal(expected: 1, actual: document.RootElement.GetProperty("n").GetInt32());
        Assert.Equal(expected: 2, actual: document.RootElement.EnumerateObject().Count());
    }

    private static string RewriteJson(string json)
    {
        ReadOnlyMemory<byte> result = ApiUrlRewriter.RewriteJsonBody(
            body: Encoding.UTF8.GetBytes(json),
            proxyOrigin: PROXY_ORIGIN,
            graphQLQuery: null
        );

        return Encoding.UTF8.GetString(result.Span);
    }

    private static void AssertBodyReturnedUnchanged(byte[] body)
    {
        ReadOnlyMemory<byte> expected = body;
        ReadOnlyMemory<byte> result = ApiUrlRewriter.RewriteJsonBody(
            body: body,
            proxyOrigin: PROXY_ORIGIN,
            graphQLQuery: null
        );

        Assert.True(condition: result.Equals(expected), userMessage: "Should return the original body");
    }

    private static string Nested(int depth, string value)
    {
        return new string(c: '[', count: depth) + "\"" + value + "\"" + new string(c: ']', count: depth);
    }
}
