using System;
using System.Linq;
using Credfeto.GitHub.Api.Proxy.Helpers.Exceptions;
using Serilog;
using Serilog.Events;

namespace Credfeto.GitHub.Api.Proxy.Helpers;

public static class LoggingConfig
{
    public const string LOG_LEVEL_SETTING = "LOG_LEVEL";

    public const LogEventLevel DEFAULT_LEVEL = LogEventLevel.Information;

    // The framework sources log routing and HTTP client details below Warning; they stay quiet unless debugging.
    private const LogEventLevel QUIET_FRAMEWORK_LEVEL = LogEventLevel.Warning;

    private static readonly string[] FrameworkSources = ["Microsoft.AspNetCore", "System.Net.Http.HttpClient"];

    public static LoggerConfiguration CreateConfiguration(string? logLevel)
    {
        LogEventLevel level = ParseLevel(logLevel);
        LogEventLevel frameworkLevel = FrameworkLevel(level);

        LoggerConfiguration configuration = new LoggerConfiguration().MinimumLevel.Is(level);

        foreach (string source in FrameworkSources)
        {
            configuration = configuration.MinimumLevel.Override(source: source, minimumLevel: frameworkLevel);
        }

        return configuration
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithProcessId()
            .Enrich.WithThreadId()
            .WriteTo.Console();
    }

    public static LogEventLevel ParseLevel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DEFAULT_LEVEL;
        }

        // Letters only, so a numeric value (which Enum.TryParse would accept) is rejected rather than guessed at.
        return value.All(char.IsAsciiLetter) && Enum.TryParse(value: value, ignoreCase: true, out LogEventLevel level)
            ? level
            : throw new InvalidLogLevelException($"Invalid {LOG_LEVEL_SETTING}: \"{value}\"");
    }

    public static LogEventLevel FrameworkLevel(LogEventLevel level)
    {
        // Debug and Verbose apply to the framework too, so troubleshooting shows routing and HTTP client detail.
        if (level < LogEventLevel.Information)
        {
            return level;
        }

        return level > QUIET_FRAMEWORK_LEVEL ? level : QUIET_FRAMEWORK_LEVEL;
    }
}
