using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class RestBlocklistTests : TestBase
{
    [Theory]
    [InlineData("POST", "/repos/alice/myrepo/git/blobs")]
    [InlineData("POST", "/repos/alice/myrepo/git/trees")]
    [InlineData("POST", "/repos/alice/myrepo/git/commits")]
    [InlineData("POST", "/repos/alice/myrepo/git/refs")]
    [InlineData("PATCH", "/repos/alice/myrepo/git/refs/heads/main")]
    [InlineData("DELETE", "/repos/alice/myrepo/git/refs/heads/feature")]
    [InlineData("PUT", "/repos/alice/myrepo/contents/README.md")]
    [InlineData("DELETE", "/repos/alice/myrepo/contents/src/index.ts")]
    [InlineData("POST", "/alice/myrepo.git/git-receive-pack")]
    [InlineData("GET", "/alice/myrepo.git/info/refs?service=git-receive-pack")]
    [InlineData("POST", "/repos/alice/myrepo/merges")]
    [InlineData("POST", "/repos/alice/myrepo/merge-upstream")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/7/update-branch")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/7/update-branch/")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/7/update-branch?expected_head_sha=abc")]
    [InlineData("put", "/Repos/Alice/MyRepo/PULLS/7/Update-Branch")]
    [InlineData("POST", "/repositories/123456/git/blobs")]
    [InlineData("POST", "/repositories/123456/git/trees")]
    [InlineData("POST", "/repositories/123456/git/commits")]
    [InlineData("POST", "/repositories/123456/git/refs")]
    [InlineData("PATCH", "/repositories/123456/git/refs/heads/main")]
    [InlineData("DELETE", "/repositories/123456/git/refs/heads/feature")]
    [InlineData("PUT", "/repositories/123456/contents/README.md")]
    [InlineData("DELETE", "/repositories/123456/contents/src/index.ts")]
    [InlineData("POST", "/repositories/123456/merges")]
    [InlineData("POST", "/repositories/123456/merge-upstream")]
    [InlineData("PUT", "/repositories/123456/pulls/7/update-branch")]
    [InlineData("put", "/Repositories/123456/PULLS/7/Update-Branch")]
    public static void Blocks(string method, string pathAndQuery)
    {
        BlockResult result = RestBlocklist.Check(method: method, pathAndQuery: pathAndQuery);

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
        Assert.False(condition: string.IsNullOrWhiteSpace(result.Reason), userMessage: "Should give a reason");
    }

    [Theory]
    [InlineData("GET", "/repos/alice/myrepo/git/commits/abc123")]
    [InlineData("GET", "/repos/alice/myrepo/git/refs")]
    [InlineData("GET", "/repos/alice/myrepo/contents/README.md")]
    [InlineData("GET", "/alice/myrepo.git/info/refs?service=git-upload-pack")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/7/merge")]
    [InlineData("GET", "/repos/alice/myrepo/pulls/7/update-branch")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/7/reviews/1/dismissals")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/7/update-branches")]
    [InlineData("GET", "/repos/alice/myrepo/pulls/7")]
    [InlineData("GET", "/repos/alice/myrepo/issues")]
    [InlineData("POST", "/repos/alice/myrepo/issues")]
    [InlineData("POST", "/repos/alice/myrepo/issues/42/comments")]
    [InlineData("GET", "/repos/alice/myrepo/pulls")]
    [InlineData("POST", "/repos/alice/myrepo/pulls")]
    [InlineData("PATCH", "/repos/alice/myrepo/pulls/7")]
    [InlineData("GET", "/repos/alice/myrepo/actions/runs")]
    [InlineData("GET", "/repos/alice/myrepo/actions/workflows")]
    [InlineData("POST", "/repos/alice/myrepo/actions/workflows/12/dispatches")]
    [InlineData("GET", "/notifications")]
    [InlineData("GET", "/user")]
    [InlineData("GET", "/repositories/123456/git/refs")]
    [InlineData("GET", "/repositories/123456/contents/README.md")]
    [InlineData("GET", "/repositories/123456/pulls/7")]
    [InlineData("POST", "/repositories/123456/issues")]
    public static void Allows(string method, string pathAndQuery)
    {
        BlockResult result = RestBlocklist.Check(method: method, pathAndQuery: pathAndQuery);

        Assert.False(condition: result.Blocked, userMessage: "Should not be blocked");
        Assert.Null(result.Reason);
    }

    [Fact]
    public void UpdateBranchReasonNamesTheEndpoint()
    {
        BlockResult result = RestBlocklist.Check(
            method: "PUT",
            pathAndQuery: "/repos/alice/myrepo/pulls/7/update-branch"
        );

        Assert.Contains(
            expectedSubstring: "update-branch",
            actualString: result.Reason,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("/repos/alice/myrepo/git/refs\n")]
    [InlineData("/repos/alice/myrepo/merges\n")]
    public static void TrailingNewlineIsNotTreatedAsTheEndOfThePath(string pathAndQuery)
    {
        BlockResult result = RestBlocklist.Check(method: "POST", pathAndQuery: pathAndQuery);

        Assert.False(condition: result.Blocked, userMessage: "A trailing newline should not match the end of the path");
    }
}
