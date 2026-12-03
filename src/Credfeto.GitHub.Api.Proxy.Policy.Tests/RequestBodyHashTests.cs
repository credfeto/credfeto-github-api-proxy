using System;
using System.Text;
using System.Text.Json;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class RequestBodyHashTests : TestBase
{
    private const string EMPTY_SHA256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private const string HELLO_SHA256 = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";

    [Fact]
    public static void EmptyBodyHashesToTheEmptySha256()
    {
        Assert.Equal(expected: EMPTY_SHA256, actual: RequestBodyHash.Compute(default));
    }

    [Fact]
    public static void RawBodyHashesItsBytesAsLowerCaseHex()
    {
        Assert.Equal(expected: HELLO_SHA256, actual: RequestBodyHash.Compute("hello"u8));
    }

    [Fact]
    public static void SameJsonProducesTheSameHash()
    {
        const string json = "{\"query\":\"query { viewer { login } }\"}";

        Assert.Equal(expected: RequestBodyHash.Compute(Parse(json)), actual: RequestBodyHash.Compute(Parse(json)));
    }

    [Fact]
    public static void DifferentJsonProducesDifferentHashes()
    {
        Assert.NotEqual(
            expected: RequestBodyHash.Compute(Parse("{\"a\":1}")),
            actual: RequestBodyHash.Compute(Parse("{\"a\":2}")),
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void JsonIsHashedWithItsKeysSortedAtEveryLevel()
    {
        JsonElement body = Parse("{\"z\":{\"y\":1,\"x\":[{\"d\":1,\"c\":2}]},\"a\":true,\"B\":null}");

        Assert.Equal(
            expected: RequestBodyHash.Compute("{\"B\":null,\"a\":true,\"z\":{\"x\":[{\"c\":2,\"d\":1}],\"y\":1}}"u8),
            actual: RequestBodyHash.Compute(body)
        );
    }

    [Fact]
    public static void PropertyOrderDoesNotChangeTheHash()
    {
        Assert.Equal(
            expected: RequestBodyHash.Compute(Parse("{\"query\":\"q\",\"variables\":{\"a\":1,\"b\":2}}")),
            actual: RequestBodyHash.Compute(Parse("{\"variables\":{\"b\":2,\"a\":1},\"query\":\"q\"}"))
        );
    }

    [Fact]
    public static void RepeatedPropertyKeepsItsLastValue()
    {
        Assert.Equal(
            expected: RequestBodyHash.Compute(Parse("{\"a\":2}")),
            actual: RequestBodyHash.Compute(Parse("{\"a\":1,\"a\":2}"))
        );
    }

    [Fact]
    public static void JsonPrimitiveIsHashedAsWritten()
    {
        Assert.Equal(
            expected: RequestBodyHash.Compute("\"hello\""u8),
            actual: RequestBodyHash.Compute(Parse("\"hello\""))
        );
    }

    [Fact]
    public static void DeeplyNestedJsonIsHashed()
    {
        string hash = RequestBodyHash.Compute(
            Parse(json: Nested(depth: 200, leaf: "{\"leaf\":\"value\"}"), maxDepth: 256)
        );

        Assert.Equal(expected: 64, actual: hash.Length);
    }

    [Fact]
    public static void KeysBeyondTheSortDepthKeepTheirOrder()
    {
        string unsorted = RequestBodyHash.Compute(
            Parse(json: Nested(depth: 60, leaf: "{\"b\":1,\"a\":2}"), maxDepth: 256)
        );
        string sorted = RequestBodyHash.Compute(
            Parse(json: Nested(depth: 60, leaf: "{\"a\":2,\"b\":1}"), maxDepth: 256)
        );

        Assert.NotEqual(expected: sorted, actual: unsorted, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public static void KeysWithinTheSortDepthAreSorted()
    {
        string unsorted = RequestBodyHash.Compute(
            Parse(json: Nested(depth: 40, leaf: "{\"b\":1,\"a\":2}"), maxDepth: 256)
        );
        string sorted = RequestBodyHash.Compute(
            Parse(json: Nested(depth: 40, leaf: "{\"a\":2,\"b\":1}"), maxDepth: 256)
        );

        Assert.Equal(expected: sorted, actual: unsorted);
    }

    private static string Nested(int depth, string leaf)
    {
        StringBuilder builder = new();

        for (int level = 0; level < depth; level++)
        {
            builder.Append("{\"child\":");
        }

        builder.Append(leaf);
        builder.Append('}', repeatCount: depth);

        return builder.ToString();
    }

    private static JsonElement Parse(string json)
    {
        return Parse(json: json, maxDepth: 64);
    }

    private static JsonElement Parse(string json, int maxDepth)
    {
        using JsonDocument document = JsonDocument.Parse(json: json, new JsonDocumentOptions { MaxDepth = maxDepth });

        return document.RootElement.Clone();
    }
}
