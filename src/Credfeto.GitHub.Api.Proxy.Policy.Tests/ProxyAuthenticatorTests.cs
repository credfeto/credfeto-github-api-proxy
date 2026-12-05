using System;
using System.Collections.Generic;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ProxyAuthenticatorTests : TestBase
{
    private const string PROXY_TOKEN_1 = "fake-proxy-token-abc123";
    private const string GITHUB_PAT_1 = "ghp_realTokenHere";
    private const string PROXY_TOKEN_2 = "fake-proxy-token-xyz789";
    private const string GITHUB_PAT_2 = "ghp_anotherRealToken";

    private const int LINE_SEPARATOR = 0x2028;
    private const int PARAGRAPH_SEPARATOR = 0x2029;

    private static readonly CredentialPair Pair1 = new(ProxyToken: PROXY_TOKEN_1, GitHubPat: GITHUB_PAT_1);
    private static readonly CredentialPair Pair2 = new(ProxyToken: PROXY_TOKEN_2, GitHubPat: GITHUB_PAT_2);

    private static readonly IReadOnlyList<CredentialPair> Credentials = [Pair1, Pair2];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public static void RejectsAMissingHeader(string? authorizationHeader)
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: authorizationHeader,
            credentials: Credentials
        );

        AssertRejected(result: result, expected: "Authorization header required");
    }

    [Theory]
    [InlineData("NotAToken")]
    [InlineData("Basic " + PROXY_TOKEN_1)]
    [InlineData("Bearer" + PROXY_TOKEN_1)]
    [InlineData("Bearer ")]
    [InlineData("Bearer " + PROXY_TOKEN_1 + "\n")]
    [InlineData("Bearer " + PROXY_TOKEN_1 + "\r")]
    [InlineData(" Bearer " + PROXY_TOKEN_1)]
    public static void RejectsAMalformedHeader(string authorizationHeader)
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: authorizationHeader,
            credentials: Credentials
        );

        AssertRejected(result: result, expected: "Malformed Authorization header");
    }

    [Theory]
    [InlineData(LINE_SEPARATOR)]
    [InlineData(PARAGRAPH_SEPARATOR)]
    public static void RejectsAHeaderEndingInAUnicodeLineTerminator(int codePoint)
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: "Bearer " + PROXY_TOKEN_1 + char.ConvertFromUtf32(codePoint),
            credentials: Credentials
        );

        AssertRejected(result: result, expected: "Malformed Authorization header");
    }

    [Theory]
    [InlineData("Bearer unknown-token")]
    [InlineData("Bearer " + GITHUB_PAT_1)]
    [InlineData("Bearer FAKE-PROXY-TOKEN-ABC123")]
    [InlineData("Bearer   ")]
    public static void RejectsATokenThatMatchesNoCredentialPair(string authorizationHeader)
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: authorizationHeader,
            credentials: Credentials
        );

        AssertRejected(result: result, expected: "Invalid proxy token");
    }

    [Theory]
    [InlineData("Bearer " + PROXY_TOKEN_1, PROXY_TOKEN_1, GITHUB_PAT_1)]
    [InlineData("Bearer " + PROXY_TOKEN_2, PROXY_TOKEN_2, GITHUB_PAT_2)]
    [InlineData("Token " + PROXY_TOKEN_1, PROXY_TOKEN_1, GITHUB_PAT_1)]
    [InlineData("token " + PROXY_TOKEN_2, PROXY_TOKEN_2, GITHUB_PAT_2)]
    [InlineData("BEARER " + PROXY_TOKEN_1, PROXY_TOKEN_1, GITHUB_PAT_1)]
    [InlineData("bearer\t" + PROXY_TOKEN_1, PROXY_TOKEN_1, GITHUB_PAT_1)]
    [InlineData("Bearer    " + PROXY_TOKEN_1 + "   ", PROXY_TOKEN_1, GITHUB_PAT_1)]
    public static void SwapsTheProxyTokenForItsOwnGitHubPat(
        string authorizationHeader,
        string expectedCallerId,
        string expectedPat
    )
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: authorizationHeader,
            credentials: Credentials
        );

        AssertAuthenticated(result: result, expectedCallerId: expectedCallerId, expectedPat: expectedPat);
    }

    [Fact]
    public void DoesNotCrossContaminatePairs()
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: "Bearer " + PROXY_TOKEN_1,
            credentials: Credentials
        );

        Assert.NotNull(result.Credential);
        Assert.DoesNotContain(
            expectedSubstring: GITHUB_PAT_2,
            actualString: result.Credential.UpstreamAuthorization,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void RejectsATokenThatIsOnlyAPrefixOfAProxyToken()
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: "Bearer " + PROXY_TOKEN_1[..^1],
            credentials: Credentials
        );

        AssertRejected(result: result, expected: "Invalid proxy token");
    }

    [Fact]
    public void UsesTheFirstPairWhenProxyTokensRepeat()
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: "Bearer " + PROXY_TOKEN_1,
            credentials: [Pair1, Pair1 with { GitHubPat = GITHUB_PAT_2 }]
        );

        AssertAuthenticated(result: result, expectedCallerId: PROXY_TOKEN_1, expectedPat: GITHUB_PAT_1);
    }

    [Fact]
    public void WorksWithASinglePairList()
    {
        ProxyAuthentication result = ProxyAuthenticator.Authenticate(
            authorizationHeader: "Bearer " + PROXY_TOKEN_1,
            credentials: [Pair1]
        );

        AssertAuthenticated(result: result, expectedCallerId: PROXY_TOKEN_1, expectedPat: GITHUB_PAT_1);
    }

    private static void AssertRejected(in ProxyAuthentication result, string expected)
    {
        Assert.False(condition: result.Authenticated, userMessage: "Should be rejected");
        Assert.Null(result.Credential);
        Assert.Equal(expected: expected, actual: result.Failure);
    }

    private static void AssertAuthenticated(in ProxyAuthentication result, string expectedCallerId, string expectedPat)
    {
        Assert.True(condition: result.Authenticated, userMessage: result.Failure);
        Assert.Null(result.Failure);
        Assert.NotNull(result.Credential);
        Assert.Equal(expected: expectedCallerId, actual: result.Credential.ProxyToken);
        Assert.Equal(expected: "token " + expectedPat, actual: result.Credential.UpstreamAuthorization);
    }
}
