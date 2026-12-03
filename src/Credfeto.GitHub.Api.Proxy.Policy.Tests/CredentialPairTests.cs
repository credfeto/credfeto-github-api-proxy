using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class CredentialPairTests : TestBase
{
    private const string PROXY_TOKEN = "fake-proxy-token-abc123";
    private const string GITHUB_PAT = "ghp_realTokenHere";

    [Fact]
    public void UpstreamAuthorizationUsesTheTokenScheme()
    {
        CredentialPair pair = new(ProxyToken: PROXY_TOKEN, GitHubPat: GITHUB_PAT);

        Assert.Equal(expected: "token " + GITHUB_PAT, actual: pair.UpstreamAuthorization);
    }

    [Fact]
    public void ToStringDoesNotRevealTheTokens()
    {
        string text = new CredentialPair(ProxyToken: PROXY_TOKEN, GitHubPat: GITHUB_PAT).ToString();

        Assert.DoesNotContain(
            expectedSubstring: PROXY_TOKEN,
            actualString: text,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: GITHUB_PAT,
            actualString: text,
            comparisonType: StringComparison.Ordinal
        );
    }
}
