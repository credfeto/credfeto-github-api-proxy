using Credfeto.GitHub.Api.Proxy.Helpers;
using Credfeto.GitHub.Api.Proxy.Helpers.Exceptions;
using FunFair.Test.Common;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

public sealed class LoggingConfigTests : TestBase
{
    [Fact]
    public void DefaultEnablesInformation()
    {
        using Logger logger = LoggingConfig.CreateConfiguration(logLevel: null).CreateLogger();

        Assert.True(
            condition: logger.IsEnabled(LogEventLevel.Information),
            userMessage: "Information should be enabled"
        );
    }

    [Fact]
    public void DefaultDisablesDebug()
    {
        using Logger logger = LoggingConfig.CreateConfiguration(logLevel: null).CreateLogger();

        Assert.False(condition: logger.IsEnabled(LogEventLevel.Debug), userMessage: "Debug should be disabled");
    }

    [Fact]
    public void DefaultQuietensAspNetCore()
    {
        using Logger logger = LoggingConfig.CreateConfiguration(logLevel: null).CreateLogger();

        Assert.False(
            condition: logger
                .ForContext(propertyName: "SourceContext", value: "Microsoft.AspNetCore.Routing.EndpointMiddleware")
                .IsEnabled(LogEventLevel.Information),
            userMessage: "ASP.NET Core Information should be disabled"
        );
    }

    [Fact]
    public void DebugEnablesAspNetCoreDebug()
    {
        using Logger logger = LoggingConfig.CreateConfiguration(logLevel: "Debug").CreateLogger();

        Assert.True(
            condition: logger
                .ForContext(propertyName: "SourceContext", value: "Microsoft.AspNetCore.Routing.EndpointMiddleware")
                .IsEnabled(LogEventLevel.Debug),
            userMessage: "ASP.NET Core Debug should be enabled"
        );
    }

    [Theory]
    [InlineData(null, LogEventLevel.Information)]
    [InlineData("", LogEventLevel.Information)]
    [InlineData("  ", LogEventLevel.Information)]
    [InlineData("Verbose", LogEventLevel.Verbose)]
    [InlineData("debug", LogEventLevel.Debug)]
    [InlineData("INFORMATION", LogEventLevel.Information)]
    [InlineData("Warning", LogEventLevel.Warning)]
    [InlineData("Error", LogEventLevel.Error)]
    [InlineData("Fatal", LogEventLevel.Fatal)]
    public static void ParseLevelAcceptsSerilogNames(string? value, LogEventLevel expected)
    {
        Assert.Equal(expected: expected, actual: LoggingConfig.ParseLevel(value));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("Info")]
    [InlineData("Debug ")]
    [InlineData("Trace")]
    public static void ParseLevelRejectsOtherValues(string value)
    {
        Assert.Throws<InvalidLogLevelException>(() => LoggingConfig.ParseLevel(value));
    }

    [Theory]
    [InlineData(LogEventLevel.Verbose, LogEventLevel.Verbose)]
    [InlineData(LogEventLevel.Debug, LogEventLevel.Debug)]
    [InlineData(LogEventLevel.Information, LogEventLevel.Warning)]
    [InlineData(LogEventLevel.Warning, LogEventLevel.Warning)]
    [InlineData(LogEventLevel.Error, LogEventLevel.Error)]
    [InlineData(LogEventLevel.Fatal, LogEventLevel.Fatal)]
    public static void FrameworkLevelFollowsDebugButStaysQuietOtherwise(LogEventLevel level, LogEventLevel expected)
    {
        Assert.Equal(expected: expected, actual: LoggingConfig.FrameworkLevel(level));
    }
}
