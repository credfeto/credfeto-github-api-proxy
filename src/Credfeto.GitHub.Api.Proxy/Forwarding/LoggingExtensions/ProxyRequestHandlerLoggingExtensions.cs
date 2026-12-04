using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;

internal static partial class ProxyRequestHandlerLoggingExtensions
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{Method} {Url} -> {StatusCode}")]
    public static partial void RequestCompleted(
        this ILogger<ProxyRequestHandler> logger,
        string method,
        string url,
        int statusCode
    );

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "{Method} {Url} ({Operation}) -> {StatusCode}")]
    public static partial void GraphQLRequestCompleted(
        this ILogger<ProxyRequestHandler> logger,
        string method,
        string url,
        string operation,
        int statusCode
    );
}
