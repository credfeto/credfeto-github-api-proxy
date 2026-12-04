using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ResponseCachePolicyTests : TestBase
{
    [Fact]
    public static void GetIsCacheable()
    {
        Assert.True(
            ResponseCachePolicy.IsCacheable(method: "GET", graphQL: null),
            userMessage: "GET should be cacheable"
        );
    }

    [Theory]
    [InlineData("query { viewer { login } }")]
    [InlineData("query ListIssues { repository { issues { nodes { number } } } }")]
    [InlineData("  query { viewer { login } }")]
    [InlineData("{ viewer { login } }")]
    [InlineData("query { findMutationTests { id } }")]
    [InlineData("query { items(filter: \"mutation test\") { id } }")]
    [InlineData("mutations { x }")]
    [InlineData("subscription_x { x }")]
    [InlineData("# mutation\nquery A { viewer { login } } query B { viewer { name } }")]
    public static void GraphQLQueryIsCacheable(string query)
    {
        Assert.True(
            ResponseCachePolicy.IsCacheable(method: "POST", graphQL: GraphQLRequests.FromQuery(query)),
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
            ResponseCachePolicy.IsCacheable(method: "POST", graphQL: GraphQLRequests.FromQuery(query)),
            userMessage: "Mutation or subscription should not be cacheable"
        );
    }

    [Theory]
    [InlineData("POST", "{\"title\":\"bug\"}")]
    [InlineData("PATCH", "{\"state\":\"closed\"}")]
    [InlineData("PUT", "{}")]
    [InlineData("DELETE", "{}")]
    [InlineData("get", "{}")]
    [InlineData("post", "{\"query\":\"query { viewer { login } }\"}")]
    [InlineData("PATCH", "{\"query\":\"query { viewer { login } }\"}")]
    [InlineData("POST", "null")]
    [InlineData("POST", "\"raw-string\"")]
    [InlineData("POST", "[{\"query\":\"query { viewer { login } }\"}]")]
    [InlineData("POST", "{\"noQuery\":true}")]
    [InlineData("POST", "{\"query\":42}")]
    [InlineData("POST", "{\"query\":null}")]
    public static void OtherRequestsAreNotCacheable(string method, string body)
    {
        Assert.False(
            ResponseCachePolicy.IsCacheable(method: method, graphQL: GraphQLRequests.FromJson(body)),
            userMessage: "Request should not be cacheable"
        );
    }

    [Fact]
    public static void PostWithoutAGraphQLRequestIsNotCacheable()
    {
        Assert.False(
            ResponseCachePolicy.IsCacheable(method: "POST", graphQL: null),
            userMessage: "A POST the handler did not recognise as GraphQL should not be cacheable"
        );
    }

    [Fact]
    public static void RepeatedQueryPropertyUsesTheLastValue()
    {
        GraphQLRequest body = GraphQLRequests.FromJson("{\"query\":\"query { a }\",\"query\":\"mutation { b }\"}");

        Assert.False(
            ResponseCachePolicy.IsCacheable(method: "POST", graphQL: body),
            userMessage: "Last query value is a mutation"
        );
    }
}
