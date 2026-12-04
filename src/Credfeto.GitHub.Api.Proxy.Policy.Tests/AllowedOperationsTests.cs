using System.Text.Json;
using System.Text.Json.Nodes;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class AllowedOperationsTests : TestBase
{
    [Theory]
    [InlineData("GET", "/repos/alice/myrepo/issues")]
    [InlineData("GET", "/repos/alice/myrepo/issues/42")]
    [InlineData("POST", "/repos/alice/myrepo/issues")]
    [InlineData("PATCH", "/repos/alice/myrepo/issues/42")]
    [InlineData("GET", "/repos/alice/myrepo/issues/42/comments")]
    [InlineData("POST", "/repos/alice/myrepo/issues/42/comments")]
    [InlineData("GET", "/repos/alice/myrepo/pulls")]
    [InlineData("GET", "/repos/alice/myrepo/pulls/7")]
    [InlineData("POST", "/repos/alice/myrepo/pulls")]
    [InlineData("PATCH", "/repos/alice/myrepo/pulls/7")]
    [InlineData("GET", "/repos/alice/myrepo/actions/runs")]
    [InlineData("GET", "/repos/alice/myrepo/actions/runs/99")]
    [InlineData("GET", "/repos/alice/myrepo/actions/workflows")]
    [InlineData("GET", "/repos/alice/myrepo/actions/workflows/12")]
    [InlineData("POST", "/repos/alice/myrepo/actions/workflows/12/dispatches")]
    [InlineData("GET", "/notifications")]
    [InlineData("GET", "/user")]
    [InlineData("GET", "/")]
    [InlineData("GET", "/alice/myrepo.git/info/refs?service=git-upload-pack")]
    [InlineData("POST", "/alice/myrepo.git/git-upload-pack")]
    public static void RestOperationPassesEveryPolicyCheck(string method, string pathAndQuery)
    {
        BlockResult blocklist = RestBlocklist.Check(method: method, pathAndQuery: pathAndQuery);

        Assert.False(condition: blocklist.Blocked, userMessage: "Should not be blocked");
        Assert.Null(blocklist.Reason);

        MergeGateDecision mergeGate = MergeGate.CheckRest(method: method, path: pathAndQuery);

        Assert.Equal(expected: MergeGateDecision.NotGated, actual: mergeGate);
    }

    [Theory]
    [InlineData("query { viewer { login } }")]
    [InlineData("{ viewer { login } }")]
    [InlineData("query { repository(owner:\"alice\",name:\"myrepo\") { issues(first:10) { nodes { title } } } }")]
    [InlineData("query { repository(owner:\"alice\",name:\"myrepo\") { pullRequest(number:7) { title state } } }")]
    [InlineData("mutation { createIssue(input:{repositoryId:\"R_x\",title:\"T\"}) { issue { number } } }")]
    [InlineData("mutation { updateIssue(input:{id:\"I_x\",title:\"T\"}) { issue { number } } }")]
    [InlineData("mutation { addComment(input:{subjectId:\"x\",body:\"hi\"}) { commentEdge { node { id } } } }")]
    [InlineData(
        "mutation { createPullRequest(input:{repositoryId:\"R_x\",baseRefName:\"main\",headRefName:\"f\",title:\"T\"}) { pullRequest { number } } }"
    )]
    [InlineData("mutation { updatePullRequest(input:{pullRequestId:\"PR_x\",title:\"t\"}) { pullRequest { id } } }")]
    [InlineData("mutation { enablePullRequestAutoMerge(input:{pullRequestId:\"PR_x\"}) { clientMutationId } }")]
    [InlineData("mutation { disablePullRequestAutoMerge(input:{pullRequestId:\"PR_x\"}) { clientMutationId } }")]
    public static void GraphQLOperationPassesEveryPolicyCheck(string query)
    {
        GraphQLRequest body = QueryBody(query);

        BlockResult blocklist = GraphQLBlocklist.Check(body);

        Assert.False(condition: blocklist.Blocked, userMessage: "Should not be blocked");
        Assert.Null(blocklist.Reason);

        MergeGateDecision mergeGate = MergeGate.CheckGraphQL(body);

        Assert.Equal(expected: MergeGateDecision.NotGated, actual: mergeGate);
    }

    private static GraphQLRequest QueryBody(string query)
    {
        JsonObject body = new() { ["query"] = query };

        using JsonDocument document = JsonDocument.Parse(body.ToJsonString());

        return GraphQLRequest.Parse(document.RootElement.Clone());
    }
}
