using System;
using System.Collections.Generic;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using FunFair.Test.Common;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class ProxySettingsTests : TestBase
{
    [Fact]
    public static void DefaultsWhenNothingIsConfigured()
    {
        ProxySettings settings = ProxySettings.FromConfiguration(BuildConfiguration(scheme: null, ttl: null));

        Assert.Null(settings.PublicScheme);
        Assert.Equal(expected: TimeSpan.FromSeconds(60), actual: settings.CacheTimeToLive);
        Assert.Equal(expected: TimeSpan.FromDays(1), actual: settings.ETagTimeToLive);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("http", "http")]
    [InlineData("https", "https")]
    public static void ReadsThePublicScheme(string value, string? expected)
    {
        ProxySettings settings = ProxySettings.FromConfiguration(BuildConfiguration(scheme: value, ttl: null));

        Assert.Equal(expected: expected, actual: settings.PublicScheme);
    }

    [Theory]
    [InlineData("ftp")]
    [InlineData("HTTPS")]
    public static void RejectsAnInvalidPublicScheme(string value)
    {
        InvalidPublicBaseSchemeException exception = Assert.Throws<InvalidPublicBaseSchemeException>(() =>
            ProxySettings.FromConfiguration(BuildConfiguration(scheme: value, ttl: null))
        );

        Assert.Contains(
            expectedSubstring: value,
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("300", 300)]
    [InlineData("86400", 86_400)]
    public static void ReadsTheCacheTimeToLive(string value, int expectedSeconds)
    {
        ProxySettings settings = ProxySettings.FromConfiguration(BuildConfiguration(scheme: null, ttl: value));

        Assert.Equal(expected: TimeSpan.FromSeconds(expectedSeconds), actual: settings.CacheTimeToLive);
        Assert.Equal(expected: TimeSpan.FromDays(1), actual: settings.ETagTimeToLive);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("86401")]
    [InlineData("+5")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("sixty")]
    public static void RejectsAnInvalidCacheTimeToLive(string value)
    {
        InvalidCacheTtlException exception = Assert.Throws<InvalidCacheTtlException>(() =>
            ProxySettings.FromConfiguration(BuildConfiguration(scheme: null, ttl: value))
        );

        Assert.Contains(
            expectedSubstring: value,
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void ETagsLiveAsLongAsALongerCacheTimeToLive()
    {
        ProxySettings settings = new(PublicScheme: null, CacheTimeToLive: TimeSpan.FromDays(2));

        Assert.Equal(expected: TimeSpan.FromDays(2), actual: settings.ETagTimeToLive);
    }

    private static IConfiguration BuildConfiguration(string? scheme, string? ttl)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection([
                new KeyValuePair<string, string?>(key: "PUBLIC_BASE_SCHEME", value: scheme),
                new KeyValuePair<string, string?>(key: "CACHE_TTL_SECONDS", value: ttl),
            ])
            .Build();
    }
}
