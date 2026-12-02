using Credfeto.GitHub.Api.Proxy.Helpers;
using FunFair.Test.Common;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

public sealed class LoggingConfigTests : TestBase
{
    [Fact]
    public void CreateLoggerEnablesInformation()
    {
        using Logger logger = LoggingConfig.CreateConfiguration().CreateLogger();

        Assert.True(
            condition: logger.IsEnabled(LogEventLevel.Information),
            userMessage: "Information should be enabled"
        );
    }

    [Fact]
    public void CreateLoggerEnablesVerbose()
    {
        using Logger logger = LoggingConfig.CreateConfiguration().CreateLogger();

        Assert.True(condition: logger.IsEnabled(LogEventLevel.Verbose), userMessage: "Verbose should be enabled");
    }
}
