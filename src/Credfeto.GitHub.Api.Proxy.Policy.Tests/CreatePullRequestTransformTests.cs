using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class CreatePullRequestTransformTests : TestBase
{
    private const string CREATE_PR_MUTATION =
        "mutation CreatePullRequest($input: CreatePullRequestInput!) { createPullRequest(input: $input) { pullRequest { number url } } }";

    private const string CREATE_ISSUE_MUTATION =
        "mutation CreateIssue($input: CreateIssueInput!) { createIssue(input: $input) { issue { number } } }";

    private const string VIEWER_QUERY = "query { viewer { login } }";

    [Fact]
    public void AddsHeadRepositoryIdWhenAbsent()
    {
        string result = TransformText(
            CreatePullRequestBody(
                "{\"repositoryId\":\"R_base123\",\"baseRefName\":\"main\",\"headRefName\":\"feature/my-branch\",\"title\":\"My PR\",\"draft\":true}"
            )
        );

        Assert.Equal(
            expected: CreatePullRequestBody(
                "{\"repositoryId\":\"R_base123\",\"baseRefName\":\"main\",\"headRefName\":\"feature/my-branch\",\"title\":\"My PR\",\"draft\":true,\"headRepositoryId\":\"R_base123\"}"
            ),
            actual: result
        );
    }

    [Fact]
    public void ReplacesANullHeadRepositoryIdInPlace()
    {
        string result = TransformText(
            CreatePullRequestBody(
                "{\"repositoryId\":\"R_base456\",\"headRepositoryId\" : null ,\"baseRefName\":\"main\",\"title\":\"PR\"}"
            )
        );

        Assert.Equal(
            expected: CreatePullRequestBody(
                "{\"repositoryId\":\"R_base456\",\"headRepositoryId\" : \"R_base456\" ,\"baseRefName\":\"main\",\"title\":\"PR\"}"
            ),
            actual: result
        );
    }

    [Fact]
    public void CopiesTheRepositoryIdWithItsEscapesIntact()
    {
        string result = TransformText(CreatePullRequestBody("{\"repositoryId\":\"R_\\u0062ase\"}"));

        Assert.Equal(
            expected: CreatePullRequestBody(
                "{\"repositoryId\":\"R_\\u0062ase\",\"headRepositoryId\":\"R_\\u0062ase\"}"
            ),
            actual: result
        );
    }

    [Fact]
    public void PreservesEverythingOutsideTheInputObject()
    {
        string result = TransformText(
            "{ \"operationName\":\"CreatePullRequest\", \"query\":\""
                + CREATE_PR_MUTATION
                + "\", \"variables\":{\"other\":[1,{\"input\":{}}],\"input\":{\"repositoryId\":\"R_x\"}} } "
        );

        Assert.Equal(
            expected: "{ \"operationName\":\"CreatePullRequest\", \"query\":\""
                + CREATE_PR_MUTATION
                + "\", \"variables\":{\"other\":[1,{\"input\":{}}],\"input\":{\"repositoryId\":\"R_x\",\"headRepositoryId\":\"R_x\"}} } ",
            actual: result
        );
    }

    [Theory]
    [InlineData(" \\t\\r\\nmutation { createPullRequest(input: $input) { clientMutationId } }")]
    [InlineData("\uFEFF\u00A0\u2028mutation { createPullRequest(input: $input) { clientMutationId } }")]
    [InlineData("\\u006dutation { createPullRequest(input: $input) { clientMutationId } }")]
    [InlineData("mutationcreatePullRequest")]
    public static void TransformsAnyQueryStartingWithMutationThatMentionsCreatePullRequest(string query)
    {
        string body = Body(query: query, input: "{\"repositoryId\":\"R_x\"}");

        string result = TransformText(body);

        Assert.Equal(
            expected: Body(query: query, input: "{\"repositoryId\":\"R_x\",\"headRepositoryId\":\"R_x\"}"),
            actual: result
        );
    }

    [Fact]
    public void UsesTheLastOfDuplicateProperties()
    {
        string result = TransformText(
            "{\"query\":\"query { viewer { login } }\",\"query\":\""
                + CREATE_PR_MUTATION
                + "\",\"variables\":{\"input\":{\"repositoryId\":\"R_old\",\"headRepositoryId\":\"R_fork\",\"headRepositoryId\":null,\"repositoryId\":\"R_new\"}}}"
        );

        Assert.Equal(
            expected: "{\"query\":\"query { viewer { login } }\",\"query\":\""
                + CREATE_PR_MUTATION
                + "\",\"variables\":{\"input\":{\"repositoryId\":\"R_old\",\"headRepositoryId\":\"R_fork\",\"headRepositoryId\":\"R_new\",\"repositoryId\":\"R_new\"}}}",
            actual: result
        );
    }

    [Fact]
    public void MatchesPropertyNamesAfterSkippingNamesWithALoneSurrogateEscape()
    {
        string result = TransformText(
            "{\"\\uD800\":1,\"query\":\""
                + CREATE_PR_MUTATION
                + "\",\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}}"
        );

        Assert.Equal(
            expected: "{\"\\uD800\":1,\"query\":\""
                + CREATE_PR_MUTATION
                + "\",\"variables\":{\"input\":{\"repositoryId\":\"R_x\",\"headRepositoryId\":\"R_x\"}}}",
            actual: result
        );
    }

    [Theory]
    [InlineData("{\"repositoryId\":\"R_base\",\"headRepositoryId\":\"R_fork\"}")]
    [InlineData("{\"repositoryId\":\"R_base\",\"headRepositoryId\":\"\"}")]
    [InlineData("{\"repositoryId\":\"R_base\",\"headRepositoryId\":false}")]
    [InlineData("{\"repositoryId\":\"R_base\",\"headRepositoryId\":0}")]
    [InlineData("{\"repositoryId\":\"R_base\",\"headRepositoryId\":{}}")]
    [InlineData("{\"repositoryId\":42}")]
    [InlineData("{\"repositoryId\":null}")]
    [InlineData("{\"title\":\"No repository\"}")]
    [InlineData("{}")]
    public static void LeavesInputsThatNeedNoDefaultUnchanged(string input)
    {
        AssertReturnedUntouched(CreatePullRequestBody(input));
    }

    [Theory]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\",\"variables\":{}}")]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\"}")]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\",\"variables\":null}")]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\",\"variables\":[{\"input\":{\"repositoryId\":\"R_x\"}}]}")]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\",\"variables\":{\"input\":null}}")]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\",\"variables\":{\"input\":\"R_x\"}}")]
    [InlineData("{\"query\":\"" + CREATE_PR_MUTATION + "\",\"variables\":{\"input\":[{\"repositoryId\":\"R_x\"}]}}")]
    public static void LeavesBodiesWithoutAnInputObjectUnchanged(string body)
    {
        AssertReturnedUntouched(body);
    }

    [Theory]
    [InlineData(VIEWER_QUERY)]
    [InlineData(CREATE_ISSUE_MUTATION)]
    [InlineData("query { createPullRequest }")]
    [InlineData("# mutation\\nmutation { createPullRequest(input: $input) { clientMutationId } }")]
    [InlineData("\u0085mutation { createPullRequest(input: $input) { clientMutationId } }")]
    [InlineData("Mutation { createPullRequest(input: $input) { clientMutationId } }")]
    [InlineData("mutation { createpullrequest(input: $input) { clientMutationId } }")]
    [InlineData("mutation { createPullRequest(input: $input) { clientMutationId } } # \\uD800")]
    public static void LeavesOtherOperationsUnchanged(string query)
    {
        AssertReturnedUntouched(Body(query: query, input: "{\"repositoryId\":\"R_base\",\"title\":\"Bug\"}"));
    }

    [Theory]
    [InlineData("{\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}}")]
    [InlineData("{\"query\":null,\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}}")]
    [InlineData("{\"query\":[\"mutation createPullRequest\"],\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}}")]
    [InlineData("[{\"query\":\"mutation createPullRequest\",\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}}]")]
    [InlineData("null")]
    [InlineData("\"raw\"")]
    [InlineData("42")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("{\"query\":\"mutation createPullRequest\",\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}")]
    [InlineData(
        "{\"query\":\"mutation createPullRequest\",\"variables\":{\"input\":{\"repositoryId\":\"R_x\"}}} trailing"
    )]
    [InlineData("{\"query\":\"mutation createPullRequest\",\"variables\":{\"input\":{\"repositoryId\":\"R_x\",}}}")]
    public static void LeavesInvalidOrNonGraphQLBodiesUnchanged(string body)
    {
        AssertReturnedUntouched(body);
    }

    private static string CreatePullRequestBody(string input)
    {
        return Body(query: CREATE_PR_MUTATION, input: input);
    }

    private static string Body(string query, string input)
    {
        return "{\"query\":\"" + query + "\",\"variables\":{\"input\":" + input + "}}";
    }

    private static void AssertReturnedUntouched(string body)
    {
        ReadOnlyMemory<byte> original = Encoding.UTF8.GetBytes(body);

        ReadOnlyMemory<byte> result = CreatePullRequestTransform.FillHeadRepositoryId(original);

        Assert.True(result.Equals(original), userMessage: "The original body should be returned untouched");
    }

    private static string TransformText(string body)
    {
        return Encoding.UTF8.GetString(
            CreatePullRequestTransform.FillHeadRepositoryId(Encoding.UTF8.GetBytes(body)).Span
        );
    }
}
