using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Helpers;
using Credfeto.GitHub.Api.Proxy.Helpers.Exceptions;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

public sealed class KestrelConfigTests : TestBase
{
    [Fact]
    public void GetPortDefaultsWhenNotSet()
    {
        Assert.Equal(expected: KestrelConfig.DEFAULT_PORT, actual: KestrelConfig.GetPort(BuildConfiguration(null)));
    }

    [Fact]
    public void GetPortDefaultsWhenBlank()
    {
        Assert.Equal(expected: KestrelConfig.DEFAULT_PORT, actual: KestrelConfig.GetPort(BuildConfiguration(" ")));
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("3000", 3000)]
    [InlineData("8080", 8080)]
    [InlineData("65535", 65535)]
    public static void GetPortReadsTheSetting(string value, int expected)
    {
        Assert.Equal(expected: expected, actual: KestrelConfig.GetPort(BuildConfiguration(value)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("+80")]
    [InlineData("80.5")]
    [InlineData("eighty")]
    public static void GetPortRejectsInvalidValues(string value)
    {
        InvalidPortException exception = Assert.Throws<InvalidPortException>(() =>
            KestrelConfig.GetPort(BuildConfiguration(value))
        );

        Assert.Contains(
            expectedSubstring: value,
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ConfigureKestrelDisablesTheServerHeaderAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();

        _ = builder.WebHost.ConfigureKestrel(BuildConfiguration(null));

        await using WebApplication app = builder.Build();

        KestrelServerOptions options = app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        Assert.False(condition: options.AddServerHeader, userMessage: "Server header should be disabled");
    }

    private static IConfiguration BuildConfiguration(string? port)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(key: "PORT", value: port)])
            .Build();
    }
}
