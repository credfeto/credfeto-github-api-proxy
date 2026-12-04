using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;

internal static partial class GitHubForwarderLoggingExtensions
{
    [LoggerMessage(EventId = 9, Level = LogLevel.Error, Message = "Proxy upstream error: {Error}")]
    public static partial void UpstreamError(this ILogger<GitHubForwarder> logger, string error);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Warning,
        Message = "Proxy: JSON response for {Method} {Path} exceeded {Limit} bytes; skipping api.github.com URL rewrite for the response body (headers were still rewritten)."
    )]
    public static partial void RewriteSkipped(
        this ILogger<GitHubForwarder> logger,
        string method,
        string path,
        int limit
    );

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Error,
        Message = "Proxy upstream 5xx error on POST request: {Details}"
    )]
    public static partial void Upstream5xx(this ILogger<GitHubForwarder> logger, string details);
}
