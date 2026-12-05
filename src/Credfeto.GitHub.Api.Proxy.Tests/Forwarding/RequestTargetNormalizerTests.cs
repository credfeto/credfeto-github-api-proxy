using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class RequestTargetNormalizerTests : TestBase
{
    [Theory]
    [InlineData("/repos/alice/myrepo/pulls/1/merge", "/repos/alice/myrepo/pulls/1/merge")]
    [InlineData("/", "/")]
    [InlineData("/repos/alice/myrepo/./pulls/../pulls/1/merge", "/repos/alice/myrepo/pulls/1/merge")]
    [InlineData("/repos/alice/myrepo/%2E/pulls/%2e%2E/pulls/1/merge", "/repos/alice/myrepo/pulls/1/merge")]
    [InlineData("/repos/alice/x/.%2e/myrepo/pulls/1/merge", "/repos/alice/myrepo/pulls/1/merge")]
    [InlineData("/repos/alice/x/%2E./myrepo/pulls/1/merge", "/repos/alice/myrepo/pulls/1/merge")]
    [InlineData("/repos/alice/..", "/repos/")]
    [InlineData("/repos/alice/.", "/repos/alice/")]
    [InlineData("/..", "/")]
    [InlineData("/../../repos", "/repos")]
    [InlineData("\\repos\\alice\\myrepo", "/repos/alice/myrepo")]
    [InlineData("//evil.example.com/repos/alice", "/repos/alice")]
    [InlineData("//evil.example.com", "/")]
    [InlineData("/repos/alice#fragment", "/repos/alice")]
    [InlineData("/re\tpos/al\nice\r", "/repos/alice")]
    [InlineData("/repos/alice?page=../2", "/repos/alice?page=../2")]
    [InlineData("/api/v3/repos/alice?page=2", "/repos/alice?page=2")]
    [InlineData("/api/v3", "/")]
    [InlineData("/api/graphql", "/graphql")]
    [InlineData("evil.example.com/repos/alice", "/repos/alice")]
    [InlineData("/api/v3//evil.example.com/repos", "//evil.example.com/repos")]
    [InlineData("/repos/a b", "/repos/a%20b")]
    public static void NormalizesThePathAndQuery(string rawTarget, string expected)
    {
        RequestTarget target = RequestTargetNormalizer.Normalize(rawTarget);

        Assert.Equal(expected: expected, actual: target.PathAndQuery);
    }

    [Fact]
    public static void SeparatesThePathFromTheQuery()
    {
        RequestTarget target = RequestTargetNormalizer.Normalize("/repos/alice/./myrepo?per_page=100");

        Assert.Equal(expected: "/repos/alice/myrepo", actual: target.Path);
        Assert.Equal(expected: "/repos/alice/myrepo?per_page=100", actual: target.PathAndQuery);
    }
}
