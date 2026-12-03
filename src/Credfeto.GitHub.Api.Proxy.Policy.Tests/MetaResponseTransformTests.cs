using System;
using System.Text;
using System.Text.Json.Nodes;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class MetaResponseTransformTests : TestBase
{
    private const string SYNTHETIC_VERSION = "3.30.0";

    [Theory]
    [InlineData("/meta")]
    [InlineData("/meta?per_page=1")]
    [InlineData("/meta?")]
    public static void AppliesToGetMeta(string pathAndQuery)
    {
        Assert.True(
            MetaResponseTransform.AppliesTo(method: "GET", pathAndQuery: pathAndQuery),
            userMessage: "GET /meta should be transformed"
        );
    }

    [Fact]
    public void AppliesToEnterpriseMetaOnceNormalized()
    {
        Assert.True(
            MetaResponseTransform.AppliesTo(
                method: "GET",
                pathAndQuery: EnterprisePathNormalizer.Normalize("/api/v3/meta")
            ),
            userMessage: "GET /api/v3/meta should be transformed after normalisation"
        );
    }

    [Theory]
    [InlineData("HEAD", "/meta")]
    [InlineData("POST", "/meta")]
    [InlineData("get", "/meta")]
    [InlineData("GET", "/meta/")]
    [InlineData("GET", "/META")]
    [InlineData("GET", "/metadata")]
    [InlineData("GET", "/repos/alice/myrepo/meta")]
    [InlineData("GET", "/api/v3/meta")]
    [InlineData("GET", "/")]
    [InlineData("GET", "?/meta")]
    public static void DoesNotApplyToOtherRequests(string method, string pathAndQuery)
    {
        Assert.False(
            MetaResponseTransform.AppliesTo(method: method, pathAndQuery: pathAndQuery),
            userMessage: "Only GET /meta should be transformed"
        );
    }

    [Fact]
    public void AddsInstalledVersionWhenAbsent()
    {
        JsonObject result = Transform("{\"verifiable_password_authentication\":true}");

        Assert.Equal(expected: SYNTHETIC_VERSION, actual: InstalledVersion(result));
        Assert.True(
            result["verifiable_password_authentication"]?.GetValue<bool>(),
            userMessage: "Existing fields should be preserved"
        );
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ }")]
    [InlineData(" {\n} ")]
    public static void AddsInstalledVersionToAnEmptyObject(string body)
    {
        JsonObject result = Transform(body);

        Assert.Equal(expected: SYNTHETIC_VERSION, actual: InstalledVersion(result));
        Assert.Single(result);
    }

    [Theory]
    [InlineData("{\"installed_version\":\"\"}")]
    [InlineData("{\"installed_version\":null}")]
    [InlineData("{\"installed_version\":3}")]
    [InlineData("{\"installed_version\":true}")]
    [InlineData("{\"installed_version\":{\"major\":3}}")]
    [InlineData("{\"installed_version\":[\"3.15.0\"]}")]
    [InlineData("{\"installed_version\" : \"\" , \"hooks\":[]}")]
    [InlineData("{\"installed_versio\\u006e\":\"\"}")]
    public static void ReplacesAnInstalledVersionThatIsNotANonEmptyString(string body)
    {
        JsonObject result = Transform(body);

        Assert.Equal(expected: SYNTHETIC_VERSION, actual: InstalledVersion(result));
    }

    [Fact]
    public void ReplacesOnlyTheLastOfDuplicateInstalledVersions()
    {
        string result = TransformText("{\"installed_version\":\"3.15.0\",\"installed_version\":\"\"}");

        Assert.Equal(
            expected: "{\"installed_version\":\"3.15.0\",\"installed_version\":\"" + SYNTHETIC_VERSION + "\"}",
            actual: result
        );
    }

    [Theory]
    [InlineData("{\"installed_version\\uD800\":1}")]
    [InlineData("{\"installed_versio\\uDC00\":\"\"}")]
    [InlineData("{\"installed_versio\\uD800x\":\"\"}")]
    public static void AddsInstalledVersionWhenALongNameHoldsALoneSurrogateEscape(string body)
    {
        string result = TransformText(body);

        Assert.EndsWith(
            expectedEndString: ",\"installed_version\":\"" + SYNTHETIC_VERSION + "\"}",
            actualString: result,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddsInstalledVersionWhenANameHoldsALoneSurrogateEscape()
    {
        string result = TransformText("{\"\\uD800\":\"\\uDC00\"}");

        Assert.Equal(
            expected: "{\"\\uD800\":\"\\uDC00\",\"installed_version\":\"" + SYNTHETIC_VERSION + "\"}",
            actual: result
        );
    }

    [Fact]
    public void AddsInstalledVersionWhenNamesOrValuesHoldInvalidUtf8()
    {
        byte[] body = [.. "{\""u8, 0xFF, .. "\":\""u8, 0xC3, .. "\"}"u8];

        ReadOnlyMemory<byte> result = MetaResponseTransform.InjectInstalledVersion(body);

        Assert.True(
            result.Span.EndsWith(",\"installed_version\":\"3.30.0\"}"u8),
            userMessage: "The synthetic version should be appended"
        );
    }

    [Fact]
    public void ReplacesTheValueInPlaceKeepingOtherFields()
    {
        string result = TransformText("{\"a\":1,\"installed_version\":\"\",\"b\":[2]}");

        Assert.Equal(
            expected: "{\"a\":1,\"installed_version\":\"" + SYNTHETIC_VERSION + "\",\"b\":[2]}",
            actual: result
        );
    }

    [Fact]
    public void AppendsTheFieldBeforeTheClosingBrace()
    {
        string result = TransformText("{\"a\":1} ");

        Assert.Equal(expected: "{\"a\":1,\"installed_version\":\"" + SYNTHETIC_VERSION + "\"} ", actual: result);
    }

    [Theory]
    [InlineData("{\"installed_version\":\"3.15.0\"}")]
    [InlineData("{\"installed_version\":\"\\u0033\"}")]
    [InlineData("{\"installed_version\":\"\",\"installed_version\":\"3.15.0\"}")]
    [InlineData("{\"installed_version\":\"3.15.0\",\"nested\":{\"installed_version\":\"\"}}")]
    public static void LeavesANonEmptyInstalledVersionUnchanged(string body)
    {
        AssertReturnedUntouched(body);
    }

    [Fact]
    public void IgnoresInstalledVersionInNestedObjects()
    {
        JsonObject result = Transform(
            "{\"nested\":{\"installed_version\":\"3.15.0\"},\"list\":[{\"installed_version\":\"1\"}]}"
        );

        Assert.Equal(expected: SYNTHETIC_VERSION, actual: InstalledVersion(result));
        Assert.Equal(expected: "3.15.0", actual: result["nested"]?["installed_version"]?.GetValue<string>());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[\"a\",\"b\"]")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("{\"a\":")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{} {}")]
    [InlineData("{}x")]
    [InlineData("{\"installed_version\":\"\"} trailing")]
    public static void ReturnsInvalidOrNonObjectBodiesUnchanged(string body)
    {
        AssertReturnedUntouched(body);
    }

    [Fact]
    public void PreservesAllOtherFieldsOfARealisticMetaResponse()
    {
        JsonObject result = Transform(
            "{\"verifiable_password_authentication\":false,\"github_services_sha\":\"abc123\",\"hooks\":[\"192.30.252.0/22\"]}"
        );

        Assert.False(
            result["verifiable_password_authentication"]?.GetValue<bool>(),
            userMessage: "verifiable_password_authentication should be preserved"
        );
        Assert.Equal(expected: "abc123", actual: result["github_services_sha"]?.GetValue<string>());
        Assert.Equal(
            expected: "192.30.252.0/22",
            actual: Assert.Single(result["hooks"]!.AsArray())?.GetValue<string>()
        );
        Assert.Equal(expected: SYNTHETIC_VERSION, actual: InstalledVersion(result));
    }

    private static void AssertReturnedUntouched(string body)
    {
        ReadOnlyMemory<byte> original = Encoding.UTF8.GetBytes(body);

        ReadOnlyMemory<byte> result = MetaResponseTransform.InjectInstalledVersion(original);

        Assert.True(result.Equals(original), userMessage: "The original body should be returned untouched");
    }

    private static string TransformText(string body)
    {
        return Encoding.UTF8.GetString(MetaResponseTransform.InjectInstalledVersion(Encoding.UTF8.GetBytes(body)).Span);
    }

    private static JsonObject Transform(string body)
    {
        JsonNode? node = JsonNode.Parse(TransformText(body));

        return Assert.IsType<JsonObject>(node);
    }

    private static string? InstalledVersion(JsonObject result)
    {
        return result["installed_version"]?.GetValue<string>();
    }
}
