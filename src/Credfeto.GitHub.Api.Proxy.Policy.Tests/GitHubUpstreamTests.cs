using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class GitHubUpstreamTests : TestBase
{
    [Theory]
    [InlineData("/uploads/repos/alice/myrepo/releases/1/assets")]
    [InlineData("/uploads")]
    public static void SelectsTheUploadsHostForUploadPaths(string path)
    {
        Assert.Equal(expected: "uploads.github.com", actual: GitHubUpstream.SelectHost(path));
    }

    [Theory]
    [InlineData("/repos/alice/myrepo/releases/1/assets")]
    [InlineData("/user")]
    [InlineData("/graphql")]
    [InlineData("/")]
    [InlineData("/Uploads/repos/alice/myrepo/releases/1/assets")]
    [InlineData("/repos/alice/myrepo/uploads")]
    public static void SelectsTheApiHostForEverythingElse(string path)
    {
        Assert.Equal(expected: "api.github.com", actual: GitHubUpstream.SelectHost(path));
    }
}
