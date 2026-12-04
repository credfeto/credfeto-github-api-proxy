using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;

internal static partial class ProxyStartupServiceLoggingExtensions
{
    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "PUBLIC_BASE_SCHEME not set; trusting X-Forwarded-Proto from loopback, linklocal, uniquelocal addresses"
    )]
    public static partial void TrustingForwardedProto(this ILogger<ProxyStartupService> logger);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Information,
        Message = "PUBLIC_BASE_SCHEME={Scheme}; rewriting response URLs with this scheme"
    )]
    public static partial void UsingPublicScheme(this ILogger<ProxyStartupService> logger, string scheme);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Information,
        Message = "Loaded {Count} credential pairs; forwarding authenticated requests to https://api.github.com with commit/push operations blocked"
    )]
    public static partial void CredentialsLoaded(this ILogger<ProxyStartupService> logger, int count);
}
