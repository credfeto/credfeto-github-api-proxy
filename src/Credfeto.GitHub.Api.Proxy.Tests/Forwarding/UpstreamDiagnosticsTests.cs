using System;
using System.Collections.Generic;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class UpstreamDiagnosticsTests : TestBase
{
    private const string SECRET = "token github-pat-secret";

    [Fact]
    public static void DescribesTheExchangeWithTheAuthorizationRedacted()
    {
        Dictionary<string, IReadOnlyList<string>> requestHeaders = new(StringComparer.Ordinal)
        {
            ["Authorization"] = [SECRET],
            ["Accept"] = ["application/json", "text/plain"],
        };
        Dictionary<string, IReadOnlyList<string>> responseHeaders = new(StringComparer.Ordinal)
        {
            ["x-github-request-id"] = ["id-1"],
        };

        string description = UpstreamDiagnostics.Describe(
            method: "POST",
            path: "/graphql",
            requestHeaders: requestHeaders,
            requestBody: "{}",
            statusCode: 500,
            responseHeaders: responseHeaders,
            responseBody: "oops"u8
        );

        Assert.Equal(
            expected: """{"request":{"method":"POST","path":"/graphql","headers":{"Authorization":"[REDACTED]","Accept":["application/json","text/plain"]},"body":"{}"},"response":{"statusCode":500,"headers":{"x-github-request-id":"id-1"},"body":"oops"}}""",
            actual: description
        );
    }

    [Fact]
    public static void RedactsEveryCredentialOrSessionHeader()
    {
        Dictionary<string, IReadOnlyList<string>> requestHeaders = new(StringComparer.Ordinal)
        {
            ["proxy-authorization"] = [SECRET],
            ["Cookie"] = ["session=abc", "user=alice"],
        };
        Dictionary<string, IReadOnlyList<string>> responseHeaders = new(StringComparer.Ordinal)
        {
            ["Set-Cookie"] = ["session=def"],
        };

        string description = UpstreamDiagnostics.Describe(
            method: "POST",
            path: "/graphql",
            requestHeaders: requestHeaders,
            requestBody: null,
            statusCode: 500,
            responseHeaders: responseHeaders,
            responseBody: []
        );

        Assert.Equal(
            expected: """{"request":{"method":"POST","path":"/graphql","headers":{"proxy-authorization":"[REDACTED]","Cookie":"[REDACTED]"}},"response":{"statusCode":500,"headers":{"Set-Cookie":"[REDACTED]"},"body":""}}""",
            actual: description
        );
    }

    [Fact]
    public static void OmitsAMissingRequestBody()
    {
        IReadOnlyDictionary<string, IReadOnlyList<string>> noHeaders = new Dictionary<string, IReadOnlyList<string>>(
            StringComparer.Ordinal
        );

        string description = UpstreamDiagnostics.Describe(
            method: "POST",
            path: "/repos/alice/myrepo/pulls",
            requestHeaders: noHeaders,
            requestBody: null,
            statusCode: 502,
            responseHeaders: noHeaders,
            responseBody: []
        );

        Assert.Equal(
            expected: """{"request":{"method":"POST","path":"/repos/alice/myrepo/pulls","headers":{}},"response":{"statusCode":502,"headers":{},"body":""}}""",
            actual: description
        );
    }
}
