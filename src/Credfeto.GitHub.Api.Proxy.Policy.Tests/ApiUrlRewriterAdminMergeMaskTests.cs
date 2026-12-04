using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ApiUrlRewriterAdminMergeMaskTests : TestBase
{
    private const string PROXY_ORIGIN = "https://proxy.example.com";

    private const string API_URL = "https://api.github.com/repos/alice/myrepo/pulls/1";

    private const string PROXY_URL = PROXY_ORIGIN + "/repos/alice/myrepo/pulls/1";

    private const string ADMIN_MERGE_QUERY =
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ viewerCanMergeAsAdmin } } }";

    private const string OTHER_QUERY = "query { viewer { login } }";

    private const string ALIASED_PULL_REQUEST = "{\"data\":{\"repository\":{\"pullRequest\":{\"x\":true}}}}";

    private const string MASKED_ALIASED_PULL_REQUEST = "{\"data\":{\"repository\":{\"pullRequest\":{\"x\":false}}}}";

    [Theory]
    [InlineData("{\"viewerCanMergeAsAdmin\":true}", "{\"viewerCanMergeAsAdmin\":false}")]
    [InlineData(
        "{\"data\":{\"repository\":{\"pullRequest\":{\"number\":7,\"viewerCanMergeAsAdmin\":true}}}}",
        "{\"data\":{\"repository\":{\"pullRequest\":{\"number\":7,\"viewerCanMergeAsAdmin\":false}}}}"
    )]
    [InlineData(
        "{\"nodes\":[{\"viewerCanMergeAsAdmin\":true},{\"viewerCanMergeAsAdmin\":false}]}",
        "{\"nodes\":[{\"viewerCanMergeAsAdmin\":false},{\"viewerCanMergeAsAdmin\":false}]}"
    )]
    [InlineData("{ \"viewerCanMergeAsAdmin\" : true }", "{ \"viewerCanMergeAsAdmin\" : false }")]
    [InlineData("{\"viewerCanMergeAs\\u0041dmin\":true}", "{\"viewerCanMergeAs\\u0041dmin\":false}")]
    [InlineData(
        "{\"\\ud800\":true,\"viewerCanMergeAsAdmin\":true}",
        "{\"\\ud800\":true,\"viewerCanMergeAsAdmin\":false}"
    )]
    [InlineData(
        "{\"viewerCanMergeAsAdmi\\uD800\":true,\"viewerCanMergeAsAdmin\":true}",
        "{\"viewerCanMergeAsAdmi\\uD800\":true,\"viewerCanMergeAsAdmin\":false}"
    )]
    [InlineData(
        "{\"viewerCanMergeAsAdmin\\uD800\":true,\"viewerCanMergeAsAdmin\":true}",
        "{\"viewerCanMergeAsAdmin\\uD800\":true,\"viewerCanMergeAsAdmin\":false}"
    )]
    [InlineData(
        "{\"viewerCanMergeAsAdmin\":true,\"viewerCanMergeAsAdmin\":true}",
        "{\"viewerCanMergeAsAdmin\":false,\"viewerCanMergeAsAdmin\":false}"
    )]
    public static void ForcesTheFieldToFalse(string json, string expected)
    {
        Assert.Equal(expected: expected, actual: Rewrite(json: json, graphQLQuery: ADMIN_MERGE_QUERY));
    }

    [Theory]
    [InlineData("{\"viewerCanMergeAsAdmin\":false}")]
    [InlineData("{\"number\":1}")]
    [InlineData("{\"viewerCanMergeAsAdmin\":[true]}")]
    [InlineData("{\"viewerCanMergeAsAdmin\":{\"enabled\":true}}")]
    [InlineData("{\"viewerCanMergeAsAdmin\":\"true\"}")]
    [InlineData("{\"viewerCanMergeAsAdmin\":null}")]
    [InlineData("{\"other\":true}")]
    [InlineData("[true]")]
    [InlineData("true")]
    [InlineData("not json{ viewerCanMergeAsAdmin")]
    [InlineData("{\"viewerCanMergeAsAdmin\":true} trailing")]
    public static void ReturnsTheSameBodyInstanceWhenNothingIsMasked(string json)
    {
        AssertBodyReturnedUnchanged(json: json, graphQLQuery: ADMIN_MERGE_QUERY);
    }

    [Fact]
    public void MasksAtAnyDepth()
    {
        string json = Nested(depth: 200, value: "{\"viewerCanMergeAsAdmin\":true}");

        Assert.Equal(
            expected: Nested(depth: 200, value: "{\"viewerCanMergeAsAdmin\":false}"),
            actual: Rewrite(json: json, graphQLQuery: ADMIN_MERGE_QUERY)
        );
    }

    [Fact]
    public void MasksAndRewritesUrlsInTheSamePass()
    {
        Assert.Equal(
            expected: "{\"url\":\"" + PROXY_URL + "\",\"viewerCanMergeAsAdmin\":false}",
            actual: Rewrite(
                json: "{\"url\":\"" + API_URL + "\",\"viewerCanMergeAsAdmin\":true}",
                graphQLQuery: ADMIN_MERGE_QUERY
            )
        );
    }

    [Fact]
    public void MasksDespiteAnUndecodableStringElsewhere()
    {
        Assert.Equal(
            expected: "{\"bad\":\"https://api.github.com/\\ud800\",\"viewerCanMergeAsAdmin\":false}",
            actual: Rewrite(
                json: "{\"bad\":\"https://api.github.com/\\ud800\",\"viewerCanMergeAsAdmin\":true}",
                graphQLQuery: ADMIN_MERGE_QUERY
            )
        );
    }

    [Fact]
    public void MasksTheFieldNameInARestResponseThatHasAnApiUrl()
    {
        Assert.Equal(
            expected: "{\"url\":\"" + PROXY_URL + "\",\"viewerCanMergeAsAdmin\":false}",
            actual: Rewrite(json: "{\"url\":\"" + API_URL + "\",\"viewerCanMergeAsAdmin\":true}", graphQLQuery: null)
        );
    }

    [Fact]
    public void LeavesARestResponseWithoutAnApiUrlAlone()
    {
        AssertBodyReturnedUnchanged(json: "{\"viewerCanMergeAsAdmin\":true}", graphQLQuery: null);
    }

    [Fact]
    public void DoesNotMaskAnUnrelatedFieldWithoutAQuery()
    {
        AssertBodyReturnedUnchanged(json: "{\"x\":true}", graphQLQuery: null);
    }

    [Fact]
    public void DoesNotMaskAFieldTheQueryDidNotAlias()
    {
        AssertBodyReturnedUnchanged(
            json: "{\"y\":true}",
            graphQLQuery: "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x: viewerCanMergeAsAdmin } } }"
        );
    }

    [Theory]
    [InlineData("query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x: viewerCanMergeAsAdmin } } }")]
    [InlineData("query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x:viewerCanMergeAsAdmin } } }")]
    [InlineData(
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x: #hide\n viewerCanMergeAsAdmin } } }"
    )]
    [InlineData(
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x #hide\n : viewerCanMergeAsAdmin } } }"
    )]
    [InlineData(
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x: #hide\rviewerCanMergeAsAdmin } } }"
    )]
    [InlineData("query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x:, viewerCanMergeAsAdmin } } }")]
    [InlineData("query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x ,: viewerCanMergeAsAdmin } } }")]
    [InlineData(
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x:\uFEFFviewerCanMergeAsAdmin } } }"
    )]
    [InlineData("query { repository(owner:\"a\",name:\"#\"){ pullRequest(number:1){ x: viewerCanMergeAsAdmin } } }")]
    [InlineData(
        "query { repository(owner:\"a\",name:\"y: #\"){ pullRequest(number:1){ x: viewerCanMergeAsAdmin\nviewerCanMergeAsAdmin } } }"
    )]
    [InlineData(
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ ...f } } } fragment f on PullRequest { x: viewerCanMergeAsAdmin }"
    )]
    public static void MasksAnAliasedField(string graphQLQuery)
    {
        Assert.Equal(
            expected: MASKED_ALIASED_PULL_REQUEST,
            actual: Rewrite(json: ALIASED_PULL_REQUEST, graphQLQuery: graphQLQuery)
        );
    }

    [Fact]
    public void LeavesABodyAloneWhenNeitherTheQueryNorTheBodyNamesTheField()
    {
        AssertBodyReturnedUnchanged(json: "{\"x\":true}", graphQLQuery: OTHER_QUERY);
    }

    [Theory]
    [InlineData("{\"viewerCanMergeAsAdmin\":true}", "{\"viewerCanMergeAsAdmin\":false}")]
    [InlineData("{\"viewerCanMergeAs\\u0041dmin\":true}", "{\"viewerCanMergeAs\\u0041dmin\":false}")]
    public static void MasksTheFieldWhenTheQueryDoesNotNameIt(string json, string expected)
    {
        Assert.Equal(expected: expected, actual: Rewrite(json: json, graphQLQuery: OTHER_QUERY));
    }

    [Theory]
    [InlineData("query { pullRequest(number:1){ x: viewerCanMergeAsAdminExtra } }")]
    [InlineData("query { pullRequest(number:1){ x: y viewerCanMergeAsAdmin } }")]
    [InlineData("query { pullRequest(number:1){ x: #viewerCanMergeAsAdmin\n y } }")]
    public static void DoesNotTreatOtherSelectionsAsAliases(string graphQLQuery)
    {
        AssertBodyReturnedUnchanged(json: ALIASED_PULL_REQUEST, graphQLQuery: graphQLQuery);
    }

    [Theory]
    [InlineData(
        "query { repository(owner:\"x: viewerCanMergeAsAdmin\",name:\"b\"){ pullRequest(number:1){ x: id } } }"
    )]
    [InlineData(
        "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x: id # x: viewerCanMergeAsAdmin\n } } }"
    )]
    public static void DoesNotMaskAnAliasThatOnlyAppearsInAStringOrCommentOfAParsedQuery(string graphQLQuery)
    {
        AssertBodyReturnedUnchanged(json: ALIASED_PULL_REQUEST, graphQLQuery: graphQLQuery);
    }

    [Fact]
    public static void MasksAnAliasedFieldInAQueryThatDoesNotParse()
    {
        Assert.Equal(
            expected: MASKED_ALIASED_PULL_REQUEST,
            actual: Rewrite(
                json: ALIASED_PULL_REQUEST,
                graphQLQuery: "query { repository(owner:\"a\",name:\"b\"){ pullRequest(number:1){ x: viewerCanMergeAsAdmin "
            )
        );
    }

    private static string Rewrite(string json, string? graphQLQuery)
    {
        ReadOnlyMemory<byte> result = ApiUrlRewriter.RewriteJsonBody(
            body: Encoding.UTF8.GetBytes(json),
            proxyOrigin: PROXY_ORIGIN,
            graphQL: Request(graphQLQuery)
        );

        return Encoding.UTF8.GetString(result.Span);
    }

    private static void AssertBodyReturnedUnchanged(string json, string? graphQLQuery)
    {
        ReadOnlyMemory<byte> body = Encoding.UTF8.GetBytes(json);
        ReadOnlyMemory<byte> result = ApiUrlRewriter.RewriteJsonBody(
            body: body,
            proxyOrigin: PROXY_ORIGIN,
            graphQL: Request(graphQLQuery)
        );

        Assert.True(condition: result.Equals(body), userMessage: "Should return the original body");
    }

    private static GraphQLRequest? Request(string? graphQLQuery)
    {
        if (graphQLQuery is null)
        {
            return null;
        }

        JsonObject body = new() { ["query"] = graphQLQuery };

        using JsonDocument document = JsonDocument.Parse(body.ToJsonString());

        return GraphQLRequest.Parse(document.RootElement.Clone());
    }

    private static string Nested(int depth, string value)
    {
        return new string(c: '[', count: depth) + value + new string(c: ']', count: depth);
    }
}
