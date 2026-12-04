using System;
using System.Collections.Generic;
using System.Linq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class GraphQLBlocklistTests : TestBase
{
    private const string BATCHED_REASON = "Batched/array GraphQL request bodies are not supported by this proxy";

    private static readonly IReadOnlyList<string> ParserProbeNames =
    [
        "addComment",
        "createRef",
        "deleteRef",
        "updateRef",
        "harmless",
        "ref",
        "viewer",
        "login",
    ];

    [Theory]
    [InlineData("query { viewer { login } }")]
    [InlineData("{ viewer { login } }")]
    [InlineData("# a comment\nquery { viewer { login } }")]
    [InlineData("query One { viewer { login } }\nquery Two { viewer { login } }")]
    [InlineData("query { findMutationTests { id } }")]
    public static void ExtractMutationsReturnsNothingForQueries(string query)
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutations(GraphQLRequests.FromQuery(query));

        Assert.Empty(names);
    }

    [Theory]
    [InlineData("mutation { createCommitOnBranch(input: {}) { clientMutationId } }", "createCommitOnBranch")]
    [InlineData("mutation { mergeBranch(input:{}) { mergeCommit { oid } } }", "mergeBranch")]
    [InlineData(
        "# just a helpful comment\nmutation { createCommitOnBranch(input: {}) { clientMutationId } }",
        "createCommitOnBranch"
    )]
    [InlineData("# one\n  # two\n\nmutation { mergeBranch(input:{}) { mergeCommit { oid } } }", "mergeBranch")]
    [InlineData("query Noop { viewer { login } }\nmutation DoIt { createRef(input:{}) { ref { name } } }", "createRef")]
    public static void ExtractMutationsFindsBlockedMutation(string query, string expected)
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutations(GraphQLRequests.FromQuery(query));

        Assert.Contains(expected: expected, collection: names, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void ExtractMutationsReturnsEveryBlockedMutationPresent()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutations(
            GraphQLRequests.FromQuery(
                "mutation DoStuff { createRef(input:{}) { ref { name } } updateRef(input:{}) { ref { name } } }"
            )
        );

        Assert.Equal(expected: ["createRef", "updateRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationsInspectsEveryMutationWhateverTheOperationName()
    {
        GraphQLRequest body = GraphQLRequests.FromQuery(
            query: "query Noop { viewer { login } }\nmutation DoIt { createRef(input:{}) { ref { name } } }",
            operationName: "Noop"
        );

        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutations(body);

        Assert.Equal(expected: ["createRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesReturnsNothingWhenTheDocumentHasNoMutationOperation()
    {
        GraphQLRequest body = GraphQLRequests.FromQuery(
            query: "query One { viewer { login } }\nquery Two { viewer { login } }",
            operationName: "Two"
        );

        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(request: body, candidateNames: ["viewer"]);

        Assert.Empty(names);
    }

    [Fact]
    public void ExtractMutationNamesFailsClosedOnAnyMentionInAnUnparseableDocument()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery("mutation { updateRef(input: {}) { ref { id } }"),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["updateRef", "ref"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesFailsClosedOnADocumentWithNoDefinitions()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery("# mutation createRef"),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["createRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesUsesTheRealFieldNameNotTheAliasOrNestedFields()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery("mutation { harmless: updateRef(input: {}) { ref { createRef } } }"),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["updateRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesCollectsRootFieldsFromEveryMutationOperation()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery(
                "query Q { viewer { login } } mutation A { addComment } mutation B { createRef }"
            ),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["addComment", "createRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesFollowsInlineFragmentsAndFragmentSpreads()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery(
                "mutation { ... on Mutation { createRef } ...F } fragment F on Mutation { deleteRef }"
            ),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["createRef", "deleteRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesIgnoresASpreadOfAnUndefinedFragment()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery("mutation { addComment ...Missing }"),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["addComment"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesTerminatesOnAFragmentCycle()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery(
                "mutation { ...A } fragment A on Mutation { createRef ...B } fragment B on Mutation { deleteRef ...A }"
            ),
            candidateNames: ParserProbeNames
        );

        Assert.Equal(expected: ["createRef", "deleteRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesReturnsEachCandidateOnce()
    {
        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutationNames(
            GraphQLRequests.FromQuery("mutation { createRef }"),
            candidateNames: ["createRef", "createRef"]
        );

        Assert.Equal(expected: ["createRef"], actual: names);
    }

    [Fact]
    public void ExtractMutationNamesFailsClosedOnADocumentNestedTooDeeplyToParse()
    {
        const int depth = 10_000;
        string query =
            "mutation { updateRef "
            + string.Concat(Enumerable.Repeat(element: "{ a ", count: depth))
            + string.Concat(Enumerable.Repeat(element: "} ", count: depth))
            + "}";

        IReadOnlyList<string> names = GraphQLBlocklist.ExtractMutations(GraphQLRequests.FromQuery(query));

        Assert.Equal(expected: ["updateRef"], actual: names);
    }

    [Theory]
    [InlineData("mutation { createCommitOnBranch(input:{}) { clientMutationId } }", "createCommitOnBranch")]
    [InlineData("mutation { createRef(input:{}) { ref { name } } }", "createRef")]
    [InlineData("mutation { updateRef(input:{}) { ref { name } } }", "updateRef")]
    [InlineData("mutation { deleteRef(input:{}) { clientMutationId } }", "deleteRef")]
    [InlineData(
        "mutation { updateRefs(input:{repositoryId:\"R_x\",refUpdates:[{name:\"refs/heads/main\",afterOid:\"abc\"}]}) { clientMutationId } }",
        "updateRefs"
    )]
    [InlineData("mutation { harmless: updateRefs(input:{}) { clientMutationId } }", "updateRefs")]
    [InlineData("mutation { updateRefs(input:{}) { clientMutationId }", "updateRefs")]
    [InlineData(
        "mutation { createLinkedBranch(input:{issueId:\"I_x\",oid:\"abc\"}) { linkedBranch { id } } }",
        "createLinkedBranch"
    )]
    [InlineData(
        "mutation { revertPullRequest(input:{pullRequestId:\"PR_x\"}) { revertPullRequest { number } } }",
        "revertPullRequest"
    )]
    [InlineData("mutation { mergeBranch(input:{}) { mergeCommit { oid } } }", "mergeBranch")]
    [InlineData(
        "mutation { updatePullRequestBranch(input:{pullRequestId:\"PR_x\"}) { pullRequest { id } } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { updatePullRequestBranch(input:{pullRequestId:\"PR_x\",updateMethod:REBASE}) { pullRequest { id } } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { updatePullRequestBranch(input:{pullRequestId:\"PR_x\",updateMethod:MERGE}) { pullRequest { id } } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { harmless: updatePullRequestBranch(input:{pullRequestId:\"PR_x\"}) { clientMutationId } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { addComment(input:{subjectId:\"x\",body:\"hi\"}) { clientMutationId } updatePullRequestBranch(input:{pullRequestId:\"PR_x\"}) { clientMutationId } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { ...Sneaky }\nfragment Sneaky on Mutation { updatePullRequestBranch(input:{pullRequestId:\"PR_x\"}) { clientMutationId } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { ... on Mutation { updatePullRequestBranch(input:{pullRequestId:\"PR_x\"}) { clientMutationId } } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "# nothing to see\n,,mutation\t\n# still nothing\n{\r\n  ,updatePullRequestBranch # comment\n  (input:{pullRequestId:\"PR_x\"}),{ clientMutationId } }",
        "updatePullRequestBranch"
    )]
    [InlineData(
        "mutation { updatePullRequestBranch(input:{pullRequestId:\"PR_x\"} { clientMutationId }",
        "updatePullRequestBranch"
    )]
    public static void CheckBlocksGitMutations(string query, string mutationName)
    {
        BlockResult result = GraphQLBlocklist.Check(GraphQLRequests.FromQuery(query));

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
        Assert.Contains(
            expectedSubstring: $"'{mutationName}'",
            actualString: result.Reason,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void CheckBlocksAMutationSelectedAwayFromByOperationName()
    {
        GraphQLRequest body = GraphQLRequests.FromQuery(
            query: "query Noop { viewer { login } }\nmutation Update { updatePullRequestBranch(input:{pullRequestId:\"PR_x\"}) { clientMutationId } }",
            operationName: "Noop"
        );

        BlockResult result = GraphQLBlocklist.Check(body);

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
    }

    [Fact]
    public void CheckBlocksAMutationWhoseInputIsAVariable()
    {
        GraphQLRequest body = GraphQLRequests.FromJson(
            """
            {
              "query": "mutation Update($input: UpdatePullRequestBranchInput!) { updatePullRequestBranch(input: $input) { pullRequest { id } } }",
              "variables": { "input": { "pullRequestId": "PR_x", "updateMethod": "REBASE" } }
            }
            """
        );

        BlockResult result = GraphQLBlocklist.Check(body);

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
    }

    [Theory]
    [InlineData("mutation { createIssue(input:{repositoryId:\"x\",title:\"y\"}) { issue { number } } }")]
    [InlineData("mutation { addComment(input:{subjectId:\"x\",body:\"hi\"}) { commentEdge { node { id } } } }")]
    [InlineData("mutation { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }")]
    [InlineData("query { viewer { login } }")]
    [InlineData(
        "query GetPR($owner:String!,$name:String!,$num:Int!) {\n  repository(owner:$owner,name:$name) {\n    pullRequest(number:$num) { title state }\n  }\n}"
    )]
    [InlineData("query { search(query:\"updatePullRequestBranch\", type:ISSUE, first:1) { issueCount } }")]
    [InlineData("# avoid updatePullRequestBranch, it pushes commits\nquery { viewer { login } }")]
    [InlineData(
        "mutation { addComment(input:{subjectId:\"x\",body:\"please run updatePullRequestBranch\"}) { clientMutationId } }"
    )]
    [InlineData("mutation { updatePullRequest(input:{pullRequestId:\"PR_x\",title:\"t\"}) { pullRequest { id } } }")]
    [InlineData("query { node(id:\"PR_x\") { ... on PullRequest { title mergeStateStatus } } }")]
    [InlineData("Mutation { updateRef(input:{}) { clientMutationId }")]
    [InlineData("xmutation { updateRef(input:{}) { clientMutationId }")]
    public static void CheckAllows(string query)
    {
        BlockResult result = GraphQLBlocklist.Check(GraphQLRequests.FromQuery(query));

        Assert.False(condition: result.Blocked, userMessage: "Should not be blocked");
        Assert.Null(result.Reason);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"string\"")]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("{\"noQuery\": true}")]
    [InlineData("{\"query\": 42}")]
    [InlineData("{\"query\": null}")]
    public static void CheckAllowsABodyWithNoQueryString(string json)
    {
        BlockResult result = GraphQLBlocklist.Check(GraphQLRequests.FromJson(json));

        Assert.False(condition: result.Blocked, userMessage: "Should not be blocked");
    }

    [Fact]
    public void CheckFailsClosedOnABatchedRequest()
    {
        GraphQLRequest body = GraphQLRequests.FromJson(
            """
            [{ "query": "mutation { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }" }]
            """
        );

        BlockResult result = GraphQLBlocklist.Check(body);

        Assert.True(condition: result.Blocked, userMessage: "Should be blocked");
        Assert.Equal(expected: BATCHED_REASON, actual: result.Reason);
    }

    [Fact]
    public void CheckGivesTheFullReasonForAGitObjectMutation()
    {
        BlockResult result = GraphQLBlocklist.Check(
            GraphQLRequests.FromQuery("mutation { createRef(input:{}) { ref { name } } }")
        );

        Assert.Equal(
            expected: "GraphQL mutation 'createRef' creates or manipulates git objects",
            actual: result.Reason
        );
    }
}
