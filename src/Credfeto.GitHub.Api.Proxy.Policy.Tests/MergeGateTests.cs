using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class MergeGateTests : TestBase
{
    private const string MERGE_STATE_BY_NUMBER_QUERY =
        "query($owner:String!,$repo:String!,$number:Int!){repository(owner:$owner,name:$repo){pullRequest(number:$number){mergeStateStatus}}}";

    private const string MERGE_STATE_BY_ID_QUERY = "query($id:ID!){node(id:$id){... on PullRequest{mergeStateStatus}}}";

    private const string UNDETERMINED_REASON =
        "Could not determine target pull request for mergePullRequest mutation; failing closed";

    private const string UNKNOWN_STATE_REASON =
        "PR merge is not cleanly mergeable (mergeStateStatus: unknown); admin-bypass merges are blocked";

    private const string MUTATION_VAR_INPUT =
        "mutation($input: MergePullRequestInput!) { mergePullRequest(input: $input) { pullRequest { merged } } }";

    private const string INLINE_MERGE =
        "mutation { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }";

    [Theory]
    [InlineData("CLEAN")]
    [InlineData("HAS_HOOKS")]
    [InlineData("UNSTABLE")]
    public static void AllowsMergeableStates(string state)
    {
        BlockResult result = MergeGate.CheckMergeState(state);

        Assert.False(condition: result.Blocked, userMessage: "Should not be blocked");
        Assert.Null(result.Reason);
    }

    [Theory]
    [InlineData("BLOCKED")]
    [InlineData("BEHIND")]
    [InlineData("DIRTY")]
    [InlineData("DRAFT")]
    [InlineData("UNKNOWN")]
    [InlineData("clean")]
    public static void DeniesUnmergeableStates(string state)
    {
        BlockResult result = MergeGate.CheckMergeState(state);

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
        Assert.Equal(
            expected: "PR merge is not cleanly mergeable (mergeStateStatus: "
                + state
                + "); admin-bypass merges are blocked",
            actual: result.Reason
        );
    }

    [Fact]
    public static void DeniesAMissingStateAsUnknown()
    {
        BlockResult result = MergeGate.CheckMergeState(null);

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
        Assert.Equal(expected: UNKNOWN_STATE_REASON, actual: result.Reason);
    }

    [Theory]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/42/merge")]
    [InlineData("put", "/repos/alice/myrepo/pulls/42/merge")]
    [InlineData("PUT", "/REPOS/alice/myrepo/PULLS/42/MERGE")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/42/merge/")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/42/merge?x=1")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/042/merge")]
    public static void CheckRestLooksUpTheMergeState(string method, string path)
    {
        MergeGateDecision decision = MergeGate.CheckRest(method: method, path: path);

        Assert.Equal(expected: MergeGateAction.LookUpMergeState, actual: decision.Action);
        Assert.Null(decision.Reason);

        JsonElement lookup = Parse(decision.LookupRequestBody ?? "null");
        Assert.Equal(expected: MERGE_STATE_BY_NUMBER_QUERY, actual: lookup.GetProperty("query").GetString());

        JsonElement variables = lookup.GetProperty("variables");
        Assert.Equal(expected: "alice", actual: variables.GetProperty("owner").GetString());
        Assert.Equal(expected: "myrepo", actual: variables.GetProperty("repo").GetString());
        Assert.Equal(expected: 42, actual: variables.GetProperty("number").GetInt32());
    }

    [Theory]
    [InlineData("GET", "/repos/alice/myrepo/pulls/42/merge")]
    [InlineData("POST", "/repos/alice/myrepo/pulls/42/merge")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/42")]
    [InlineData("PUT", "/repos/alice/myrepo/contents/README.md")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/abc/merge")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/42/merge/extra")]
    [InlineData("PUT", "/repos/alice/myrepo/pulls/42/merge\n")]
    [InlineData("GET", "/repositories/123456/pulls/42/merge")]
    [InlineData("PUT", "/repositories/123456/pulls/42")]
    [InlineData("PUT", "/repositories/123456/pulls/42/merge/extra")]
    public static void CheckRestDoesNotGateOtherRequests(string method, string path)
    {
        MergeGateDecision decision = MergeGate.CheckRest(method: method, path: path);

        Assert.Equal(expected: MergeGateDecision.NotGated, actual: decision);
    }

    [Theory]
    [InlineData("/repos/alice/myrepo/pulls/2147483648/merge")]
    [InlineData("/repos/alice/myrepo/pulls/99999999999999999999999/merge")]
    public static void CheckRestFailsClosedOnAPullRequestNumberGitHubCannotHold(string path)
    {
        MergeGateDecision decision = MergeGate.CheckRest(method: "PUT", path: path);

        Assert.Equal(expected: MergeGateAction.Block, actual: decision.Action);
        Assert.Equal(expected: UNKNOWN_STATE_REASON, actual: decision.Reason);
        Assert.Null(decision.LookupRequestBody);
    }

    [Theory]
    [InlineData("PUT", "/repositories/123456/pulls/42/merge")]
    [InlineData("put", "/Repositories/123456/PULLS/42/MERGE")]
    [InlineData("PUT", "/repositories/123456/pulls/42/merge/")]
    [InlineData("PUT", "/repositories/123456/pulls/42/merge?x=1")]
    [InlineData("PUT", "/repositories/123456/pulls/abc/merge")]
    public static void CheckRestFailsClosedOnAMergeThroughTheRepositoryIdAlias(string method, string path)
    {
        MergeGateDecision decision = MergeGate.CheckRest(method: method, path: path);

        Assert.Equal(expected: MergeGateAction.Block, actual: decision.Action);
        Assert.Contains(
            expectedSubstring: "/repositories/:repository_id",
            actualString: decision.Reason,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Null(decision.LookupRequestBody);
    }

    [Fact]
    public static void CheckRestWritesTheRepositoryNamesAsJsonStrings()
    {
        MergeGateDecision decision = MergeGate.CheckRest(method: "PUT", path: "/repos/a\"b/c\\d/pulls/1/merge");

        JsonElement variables = Parse(decision.LookupRequestBody ?? "null").GetProperty("variables");

        Assert.Equal(expected: "a\"b", actual: variables.GetProperty("owner").GetString());
        Assert.Equal(expected: "c\\d", actual: variables.GetProperty("repo").GetString());
    }

    [Fact]
    public static void CheckGraphQLGatesAMergeMutation()
    {
        Assert.NotEqual(
            expected: MergeGateDecision.NotGated,
            actual: MergeGate.CheckGraphQL(GraphQLRequests.FromQuery(INLINE_MERGE))
        );
    }

    [Theory]
    [InlineData(
        "mutation { enablePullRequestAutoMerge(input:{pullRequestId:\"PR_x\"}) { pullRequest { autoMergeRequest { enabledAt } } } }"
    )]
    [InlineData("query { viewer { login } }")]
    public static void CheckGraphQLDoesNotGateNonMergeOperations(string query)
    {
        Assert.Equal(
            expected: MergeGateDecision.NotGated,
            actual: MergeGate.CheckGraphQL(GraphQLRequests.FromQuery(query))
        );
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"string\"")]
    [InlineData("[]")]
    public static void CheckGraphQLDoesNotGateANonObjectBody(string json)
    {
        Assert.Equal(
            expected: MergeGateDecision.NotGated,
            actual: MergeGate.CheckGraphQL(GraphQLRequests.FromJson(json))
        );
    }

    [Theory]
    [InlineData(
        "# admin bypass attempt\nmutation { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }"
    )]
    [InlineData(
        "query Noop { viewer { login } }\nmutation DoIt { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }"
    )]
    public static void CheckGraphQLSeesPastCommentsAndOtherOperations(string query)
    {
        Assert.NotEqual(
            expected: MergeGateDecision.NotGated,
            actual: MergeGate.CheckGraphQL(GraphQLRequests.FromQuery(query: query, operationName: "DoIt"))
        );
    }

    [Fact]
    public static void ExtractsThePullRequestIdFromTheVariableBoundToInput()
    {
        GraphQLRequest body = GraphQLRequests.FromQuery(
            query: MUTATION_VAR_INPUT,
            variables: Variables("input", "PR_kwABC")
        );

        Assert.Equal(expected: "PR_kwABC", actual: LookedUpPullRequestId(body));
    }

    [Theory]
    [InlineData("mutation { mergePullRequest(input: {pullRequestId: \"PR_kwABC\"}) { pullRequest { merged } } }")]
    [InlineData("mutation { mergePullRequest ( input : { pullRequestId : \"PR_kwABC\" } ) { clientMutationId } }")]
    [InlineData("mutation { mergePullRequest﻿(input:﻿{pullRequestId:\"PR_kwABC\"}) { clientMutationId } }")]
    [InlineData(
        "mutation { mergePullRequest(input: { mergeMethod: SQUASH, pullRequestId: \"PR_kwABC\" }) { clientMutationId } }"
    )]
    public static void ExtractsThePullRequestIdFromAnInlineInput(string query)
    {
        Assert.Equal(expected: "PR_kwABC", actual: LookedUpPullRequestId(GraphQLRequests.FromQuery(query)));
    }

    [Fact]
    public static void DoesNotTrustAnUnreferencedVariablesInput()
    {
        GraphQLRequest body = GraphQLRequests.FromQuery(
            query: "mutation { mergePullRequest(input: {pullRequestId: \"PR_REAL_TARGET\"}) { clientMutationId } }",
            variables: Variables("input", "PR_DECOY_CLEAN")
        );

        Assert.Equal(expected: "PR_REAL_TARGET", actual: LookedUpPullRequestId(body));
    }

    [Fact]
    public static void ResolvesWhicheverVariableTheInputArgumentReferences()
    {
        JsonObject variables = new()
        {
            ["input"] = new JsonObject { ["pullRequestId"] = "PR_DECOY_CLEAN" },
            ["x"] = new JsonObject { ["pullRequestId"] = "PR_REAL_TARGET" },
        };
        GraphQLRequest body = GraphQLRequests.FromQuery(
            query: "mutation($x: MergePullRequestInput!) { mergePullRequest(input: $x) { pullRequest { merged } } }",
            variables: variables
        );

        Assert.Equal(expected: "PR_REAL_TARGET", actual: LookedUpPullRequestId(body));
    }

    [Theory]
    [InlineData("{\"query\": \"" + MUTATION_VAR_INPUT + "\"}")]
    [InlineData("{\"query\": \"" + MUTATION_VAR_INPUT + "\", \"variables\": {}}")]
    [InlineData("{\"query\": \"" + MUTATION_VAR_INPUT + "\", \"variables\": []}")]
    [InlineData("{\"query\": \"" + MUTATION_VAR_INPUT + "\", \"variables\": {\"input\": \"PR_x\"}}")]
    [InlineData(
        "{\"query\": \"" + MUTATION_VAR_INPUT + "\", \"variables\": {\"input\": {\"mergeMethod\": \"MERGE\"}}}"
    )]
    [InlineData("{\"query\": \"" + MUTATION_VAR_INPUT + "\", \"variables\": {\"input\": {\"pullRequestId\": 123}}}")]
    [InlineData("{\"variables\": {\"input\": {\"pullRequestId\": \"PR_kwABC\"}}}")]
    [InlineData("{\"query\": 42}")]
    [InlineData("null")]
    [InlineData("[]")]
    public static void FailsClosedWhenTheVariablePullRequestIdCannotBeResolved(string json)
    {
        Assert.Null(LookedUpPullRequestId(GraphQLRequests.FromJson(json)));
    }

    [Theory]
    [InlineData(
        "mutation { a: mergePullRequest(input: {pullRequestId: \"PR_a\"}) { clientMutationId } b: mergePullRequest(input: {pullRequestId: \"PR_b\"}) { clientMutationId } }"
    )]
    [InlineData("mutation { mergePullRequest(input: PR_x) { clientMutationId } }")]
    [InlineData("mutation { mergePullRequest(input: {pullRequestId: \"PR_x\"")]
    [InlineData("mutation { mergePullRequest(input: {clientMutationId: \"x\"}) { clientMutationId } }")]
    [InlineData("mutation { mergePullRequest(input: {pullRequestId: PR_x}) { clientMutationId } }")]
    [InlineData("mutation { mergePullRequest(input: {clientMutationId: \"x\" # pullRequestId: \"PR_x\" }")]
    [InlineData("mutation { mergePullRequest(input: {clientMutationId: \"\"\" pullRequestId: \"PR_x\" }")]
    [InlineData("mutation { mergePullRequest(input: {clientMutationId: \" pullRequestId: \\\"PR_x\\\" }")]
    [InlineData("mutation { mergePullRequest(input: {clientMutationId: \"\\")]
    public static void FailsClosedWhenTheInlinePullRequestIdCannotBeResolved(string query)
    {
        AssertFailsClosed(GraphQLRequests.FromQuery(query));
    }

    [Theory]
    [InlineData(
        "mutation {\n  mergePullRequest(input: {\n    clientMutationId: \"x\" # pullRequestId: \"PR_DECOY_CLEAN\" }\n    pullRequestId: \"PR_REAL_TARGET\"\n  }) {\n    pullRequest { merged }\n  }\n}"
    )]
    [InlineData(
        "mutation { mergePullRequest(input: { clientMutationId: \"\"\" pullRequestId: \"PR_DECOY_CLEAN\" } \"\"\" pullRequestId: \"PR_REAL_TARGET\" }) { clientMutationId } }"
    )]
    [InlineData(
        "mutation { mergePullRequest(input: { clientMutationId: {fake: \"x\", pullRequestId: \"PR_DECOY_CLEAN\"}, pullRequestId: \"PR_REAL_TARGET\" }) { clientMutationId } }"
    )]
    [InlineData(
        "mutation { mergePullRequest(input: { clientMutationId: \"a \\\" } pullRequestId: \\\"PR_DECOY_CLEAN\\\"\", pullRequestId: \"PR_REAL_TARGET\" }) { clientMutationId } }"
    )]
    public static void DoesNotLetADecoyPullRequestIdShadowTheRealField(string query)
    {
        Assert.Equal(expected: "PR_REAL_TARGET", actual: LookedUpPullRequestId(GraphQLRequests.FromQuery(query)));
    }

    [Theory]
    [InlineData(
        "# mergePullRequest(input:{pullRequestId:\"PR_DECOY_CLEAN\"})\nmutation { mergePullRequest,(input:{pullRequestId:\"PR_REAL_TARGET\"}){clientMutationId} }"
    )]
    [InlineData(
        "# mergePullRequest(input:{pullRequestId:\"PR_DECOY_CLEAN\"})\nmutation { mergePullRequest # hidden\n(input:{pullRequestId:\"PR_REAL_TARGET\"}){clientMutationId} }"
    )]
    [InlineData(
        "mutation { c: addComment(input:{body:\"mergePullRequest(input:{pullRequestId:\\\"PR_DECOY_CLEAN\\\"})\"}){clientMutationId} mergePullRequest,(input:{pullRequestId:\"PR_REAL_TARGET\"}){clientMutationId} }"
    )]
    [InlineData(
        "mutation { c: addComment(input:{body:\"\"\"mergePullRequest(input:{pullRequestId:\"PR_DECOY_CLEAN\"})\"\"\"}){clientMutationId} mergePullRequest,(input:{pullRequestId:\"PR_REAL_TARGET\"}){clientMutationId} }"
    )]
    [InlineData(
        "mutation { ...M } fragment M on Mutation { mergePullRequest(input:{pullRequestId:\"PR_REAL_TARGET\"}){clientMutationId} }"
    )]
    [InlineData("mutation { mergePullRequest(input:{pullRequestId:\"PR_REAL\\u005FTARGET\"}){clientMutationId} }")]
    public static void ReadsTheCallGitHubWouldRunNotOneHiddenInACommentOrString(string query)
    {
        Assert.Equal(expected: "PR_REAL_TARGET", actual: LookedUpPullRequestId(GraphQLRequests.FromQuery(query)));
    }

    [Theory]
    [InlineData(
        "mutation { mergePullRequest(input:{pullRequestId:\"PR_a\"}, input:{pullRequestId:\"PR_b\"}){clientMutationId} }"
    )]
    [InlineData(
        "mutation { mergePullRequest(input:{pullRequestId:\"PR_a\", pullRequestId:\"PR_b\"}){clientMutationId} }"
    )]
    [InlineData(
        "mutation A { mergePullRequest(input:{pullRequestId:\"PR_a\"}){clientMutationId} } mutation B { mergePullRequest(input:{pullRequestId:\"PR_b\"}){clientMutationId} }"
    )]
    [InlineData("mutation { mergePullRequest { clientMutationId } }")]
    [InlineData("mutation { mergePullRequest,(input:{pullRequestId:\"PR_x\"}){clientMutationId} ")]
    public static void FailsClosedWhenTheCallIsAmbiguousOrUnparseable(string query)
    {
        AssertFailsClosed(GraphQLRequests.FromQuery(query));
    }

    [Fact]
    public static void CheckGraphQLBlocksAMergeHiddenBehindAComma()
    {
        MergeGateDecision decision = MergeGate.CheckGraphQL(
            GraphQLRequests.FromQuery(
                "# mergePullRequest(input:{pullRequestId:\"PR_DECOY_CLEAN\"})\nmutation { mergePullRequest,(input:{pullRequestId:\"PR_REAL_TARGET\"}){clientMutationId} }"
            )
        );

        JsonElement lookup = Parse(decision.LookupRequestBody ?? "null");
        Assert.Equal(expected: "PR_REAL_TARGET", actual: lookup.GetProperty("variables").GetProperty("id").GetString());
    }

    [Fact]
    public static void CheckGraphQLDoesNotGateOtherOperations()
    {
        MergeGateDecision decision = MergeGate.CheckGraphQL(
            GraphQLRequests.FromQuery("mutation { addComment(input:{}) { clientMutationId } }")
        );

        Assert.Equal(expected: MergeGateDecision.NotGated, actual: decision);
    }

    [Fact]
    public static void CheckGraphQLLooksUpTheMergeStateById()
    {
        MergeGateDecision decision = MergeGate.CheckGraphQL(GraphQLRequests.FromQuery(INLINE_MERGE));

        Assert.Equal(expected: MergeGateAction.LookUpMergeState, actual: decision.Action);
        Assert.Null(decision.Reason);

        JsonElement lookup = Parse(decision.LookupRequestBody ?? "null");
        Assert.Equal(expected: MERGE_STATE_BY_ID_QUERY, actual: lookup.GetProperty("query").GetString());
        Assert.Equal(expected: "PR_x", actual: lookup.GetProperty("variables").GetProperty("id").GetString());
    }

    [Fact]
    public static void CheckGraphQLFailsClosedWhenThePullRequestCannotBeDetermined()
    {
        MergeGateDecision decision = MergeGate.CheckGraphQL(GraphQLRequests.FromQuery(MUTATION_VAR_INPUT));

        Assert.Equal(expected: MergeGateAction.Block, actual: decision.Action);
        Assert.Equal(expected: UNDETERMINED_REASON, actual: decision.Reason);
        Assert.Null(decision.LookupRequestBody);
    }

    [Theory]
    [InlineData("{\"data\":{\"repository\":{\"pullRequest\":{\"mergeStateStatus\":\"CLEAN\"}}}}", "CLEAN")]
    [InlineData("{\"data\":{\"node\":{\"mergeStateStatus\":\"BLOCKED\"}}}", "BLOCKED")]
    [InlineData(
        "{\"data\":{\"repository\":{\"pullRequest\":{\"mergeStateStatus\":null}},\"node\":{\"mergeStateStatus\":\"DIRTY\"}}}",
        "DIRTY"
    )]
    [InlineData(
        "{\"data\":{\"repository\":{\"pullRequest\":{\"mergeStateStatus\":\"BEHIND\"}},\"node\":{\"mergeStateStatus\":\"CLEAN\"}}}",
        "BEHIND"
    )]
    public static void ParsesTheMergeStateStatus(string json, string expected)
    {
        Assert.Equal(expected: expected, actual: MergeGate.ParseMergeStateStatus(json));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"data\":null}")]
    [InlineData("{\"data\":\"x\"}")]
    [InlineData("{\"data\":{\"repository\":null}}")]
    [InlineData("{\"data\":{\"repository\":{\"pullRequest\":null}}}")]
    [InlineData("{\"data\":{\"repository\":{\"pullRequest\":[]}}}")]
    [InlineData("{\"data\":{\"repository\":{\"pullRequest\":{}}}}")]
    [InlineData("{\"data\":{\"repository\":{\"pullRequest\":{\"mergeStateStatus\":5}}}}")]
    [InlineData(
        "{\"data\":{\"repository\":{\"pullRequest\":{\"mergeStateStatus\":5}},\"node\":{\"mergeStateStatus\":\"CLEAN\"}}}"
    )]
    [InlineData("{\"data\":{\"node\":null}}")]
    [InlineData("{\"errors\":[{\"message\":\"Bad credentials\"}]}")]
    public static void ParsesAnUnusableResponseAsNoMergeState(string json)
    {
        Assert.Null(MergeGate.ParseMergeStateStatus(json));
    }

    private static JsonObject Variables(string name, string pullRequestId)
    {
        return new() { [name] = new JsonObject { ["pullRequestId"] = pullRequestId } };
    }

    private static string? LookedUpPullRequestId(GraphQLRequest request)
    {
        MergeGateDecision decision = MergeGate.CheckGraphQL(request);

        if (decision.Action != MergeGateAction.LookUpMergeState)
        {
            return null;
        }

        return Parse(decision.LookupRequestBody ?? "null").GetProperty("variables").GetProperty("id").GetString();
    }

    private static void AssertFailsClosed(GraphQLRequest request)
    {
        MergeGateDecision decision = MergeGate.CheckGraphQL(request);

        Assert.Equal(expected: MergeGateAction.Block, actual: decision.Action);
        Assert.Equal(expected: UNDETERMINED_REASON, actual: decision.Reason);
    }

    private static JsonElement Parse(string json)
    {
        return JsonElement.Parse(json);
    }
}
