using System.Text.Json;
using System.Text.Json.Nodes;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ResponseCachePolicyTests : TestBase
{
    [Theory]
    [InlineData("/repos/alice/myrepo/issues")]
    [InlineData("/repos/alice/myrepo/actions/runs?per_page=10")]
    [InlineData("/graphql")]
    public static void GetIsCacheable(string url)
    {
        Assert.True(
            ResponseCachePolicy.IsCacheable(method: "GET", url: url, graphQL: null),
            userMessage: "GET should be cacheable"
        );
    }

    [Theory]
    [InlineData("/graphql", "query { viewer { login } }")]
    [InlineData("/graphql", "query ListIssues { repository { issues { nodes { number } } } }")]
    [InlineData("/graphql", "  query { viewer { login } }")]
    [InlineData("/graphql", "{ viewer { login } }")]
    [InlineData("/graphql?foo=bar", "query { viewer { login } }")]
    [InlineData("/graphql", "query { findMutationTests { id } }")]
    [InlineData("/graphql", "query { items(filter: \"mutation test\") { id } }")]
    [InlineData("/graphql", "mutations { x }")]
    [InlineData("/graphql", "subscription_x { x }")]
    [InlineData("/graphql", "# mutation\nquery A { viewer { login } } query B { viewer { name } }")]
    public static void GraphQLQueryIsCacheable(string url, string query)
    {
        Assert.True(
            ResponseCachePolicy.IsCacheable(method: "POST", url: url, graphQL: QueryBody(query)),
            userMessage: "GraphQL query should be cacheable"
        );
    }

    [Theory]
    [InlineData("mutation { createIssue(input:{}) { issue { number } } }")]
    [InlineData("  mutation CreateIssue { createIssue(input:{}) { issue { number } } }")]
    [InlineData("MUTATION { createIssue(input:{}) { issue { number } } }")]
    [InlineData("subscription { onIssueAdded { number } }")]
    [InlineData("  subscription OnIssueAdded { onIssueAdded { number } }")]
    [InlineData("﻿mutation { createIssue(input:{}) { issue { number } } }")]
    [InlineData("\n\tmutation{x}")]
    [InlineData("mutationé { x }")]
    [InlineData("mutation")]
    [InlineData("# create one\nmutation { createIssue(input:{}) { issue { number } } }")]
    [InlineData("fragment F on Mutation { createIssue(input:{}) { issue { number } } } mutation { ...F }")]
    [InlineData("query A { viewer { login } } mutation B { createIssue(input:{}) { issue { number } } }")]
    [InlineData("query A { viewer { login } } subscription B { onIssueAdded { number } }")]
    public static void GraphQLMutationOrSubscriptionIsNotCacheable(string query)
    {
        Assert.False(
            ResponseCachePolicy.IsCacheable(method: "POST", url: "/graphql", graphQL: QueryBody(query)),
            userMessage: "Mutation or subscription should not be cacheable"
        );
    }

    [Theory]
    [InlineData("POST", "/repos/alice/myrepo/issues", "{\"title\":\"bug\"}")]
    [InlineData("POST", "/graphql/", "{\"query\":\"query { viewer { login } }\"}")]
    [InlineData("POST", "/GRAPHQL", "{\"query\":\"query { viewer { login } }\"}")]
    [InlineData("PATCH", "/repos/alice/myrepo/issues/1", "{\"state\":\"closed\"}")]
    [InlineData("PUT", "/repos/alice/myrepo/issues/1", "{}")]
    [InlineData("DELETE", "/repos/alice/myrepo/issues/1", "{}")]
    [InlineData("get", "/repos/alice/myrepo/issues", "{}")]
    [InlineData("post", "/graphql", "{\"query\":\"query { viewer { login } }\"}")]
    [InlineData("POST", "/graphql", "null")]
    [InlineData("POST", "/graphql", "\"raw-string\"")]
    [InlineData("POST", "/graphql", "[{\"query\":\"query { viewer { login } }\"}]")]
    [InlineData("POST", "/graphql", "{\"noQuery\":true}")]
    [InlineData("POST", "/graphql", "{\"query\":42}")]
    [InlineData("POST", "/graphql", "{\"query\":null}")]
    public static void OtherRequestsAreNotCacheable(string method, string url, string body)
    {
        Assert.False(
            ResponseCachePolicy.IsCacheable(method: method, url: url, graphQL: Parse(body)),
            userMessage: "Request should not be cacheable"
        );
    }

    [Fact]
    public static void PostGraphQLWithoutBodyIsNotCacheable()
    {
        Assert.False(
            ResponseCachePolicy.IsCacheable(method: "POST", url: "/graphql", graphQL: null),
            userMessage: "Missing body should not be cacheable"
        );
    }

    [Fact]
    public static void RepeatedQueryPropertyUsesTheLastValue()
    {
        GraphQLRequest body = Parse("{\"query\":\"query { a }\",\"query\":\"mutation { b }\"}");

        Assert.False(
            ResponseCachePolicy.IsCacheable(method: "POST", url: "/graphql", graphQL: body),
            userMessage: "Last query value is a mutation"
        );
    }

    private static GraphQLRequest QueryBody(string query)
    {
        JsonObject body = new() { ["query"] = query };

        return Parse(body.ToJsonString());
    }

    private static GraphQLRequest Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return GraphQLRequest.Parse(document.RootElement.Clone());
    }
}
