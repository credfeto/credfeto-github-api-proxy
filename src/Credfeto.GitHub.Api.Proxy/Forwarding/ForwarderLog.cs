using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

public static partial class ForwarderLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{Method} {Url} -> {StatusCode}")]
    public static partial void RequestCompleted(this ILogger logger, string method, string url, int statusCode);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "{Method} {Url} ({Operation}) -> {StatusCode}")]
    public static partial void GraphQLRequestCompleted(
        this ILogger logger,
        string method,
        string url,
        string operation,
        int statusCode
    );

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "PUBLIC_BASE_SCHEME not set; trusting X-Forwarded-Proto from loopback, linklocal, uniquelocal addresses"
    )]
    public static partial void TrustingForwardedProto(this ILogger logger);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Information,
        Message = "PUBLIC_BASE_SCHEME={Scheme}; rewriting response URLs with this scheme"
    )]
    public static partial void UsingPublicScheme(this ILogger logger, string scheme);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Information,
        Message = "Loaded {Count} credential pairs; forwarding authenticated requests to https://api.github.com with commit/push operations blocked"
    )]
    public static partial void CredentialsLoaded(this ILogger logger, int count);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Error,
        Message = "Merge gate: lookup returned non-2xx status {StatusCode}"
    )]
    public static partial void MergeLookupUnsuccessful(this ILogger logger, int statusCode);

    [LoggerMessage(EventId = 7, Level = LogLevel.Error, Message = "Merge gate: lookup timed out")]
    public static partial void MergeLookupTimedOut(this ILogger logger);

    [LoggerMessage(EventId = 8, Level = LogLevel.Error, Message = "Merge gate: lookup failed: {Error}")]
    public static partial void MergeLookupFailed(this ILogger logger, string error);

    [LoggerMessage(EventId = 9, Level = LogLevel.Error, Message = "Proxy upstream error: {Error}")]
    public static partial void UpstreamError(this ILogger logger, string error);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Warning,
        Message = "Proxy: JSON response for {Method} {Path} exceeded {Limit} bytes; skipping api.github.com URL rewrite for the response body (headers were still rewritten)."
    )]
    public static partial void RewriteSkipped(this ILogger logger, string method, string path, int limit);

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Error,
        Message = "Proxy upstream 5xx error on POST request: {Details}"
    )]
    public static partial void Upstream5xx(this ILogger logger, string details);
}
