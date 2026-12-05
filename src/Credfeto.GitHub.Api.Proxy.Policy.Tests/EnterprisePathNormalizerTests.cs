using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class EnterprisePathNormalizerTests : TestBase
{
    [Theory]
    [InlineData("/api/v3/user", "/user")]
    [InlineData("/api/v3/repos/alice/myrepo/issues", "/repos/alice/myrepo/issues")]
    [InlineData("/api/v3/repos/alice/myrepo/git/commits", "/repos/alice/myrepo/git/commits")]
    [InlineData(
        "/api/v3/repos/alice/myrepo/actions/runs/12345/jobs?per_page=100",
        "/repos/alice/myrepo/actions/runs/12345/jobs?per_page=100"
    )]
    [InlineData("/api/v3/meta", "/meta")]
    [InlineData("/api/v3/", "/")]
    [InlineData("/api/v3", "/")]
    [InlineData("/api/v3/api/graphql", "/api/graphql")]
    public static void StripsTheEnterpriseRestPrefix(string pathAndQuery, string expected)
    {
        Assert.Equal(expected: expected, actual: EnterprisePathNormalizer.Normalize(pathAndQuery));
    }

    [Theory]
    [InlineData("/api/graphql", "/graphql")]
    [InlineData("/api/graphql?x=1", "/graphql?x=1")]
    public static void RewritesTheEnterpriseGraphQLPath(string pathAndQuery, string expected)
    {
        Assert.Equal(expected: expected, actual: EnterprisePathNormalizer.Normalize(pathAndQuery));
    }

    [Theory]
    [InlineData("/user")]
    [InlineData("/graphql")]
    [InlineData("/repos/alice/myrepo/issues")]
    [InlineData("/")]
    [InlineData("/api/v3x")]
    [InlineData("/api/v3x/user")]
    [InlineData("/api/v3?x=1")]
    [InlineData("/API/V3/user")]
    [InlineData("/api/graphqlx")]
    [InlineData("/api/graphql/")]
    [InlineData("/API/GRAPHQL")]
    [InlineData("/api/v4/user")]
    [InlineData("/repos/alice/myrepo/api/v3/user")]
    public static void LeavesOtherPathsUnchanged(string pathAndQuery)
    {
        Assert.Equal(expected: pathAndQuery, actual: EnterprisePathNormalizer.Normalize(pathAndQuery));
    }
}
