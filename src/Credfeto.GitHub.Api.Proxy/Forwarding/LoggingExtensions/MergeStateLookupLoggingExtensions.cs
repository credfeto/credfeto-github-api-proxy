using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;

internal static partial class MergeStateLookupLoggingExtensions
{
    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Error,
        Message = "Merge gate: lookup returned non-2xx status {StatusCode}"
    )]
    public static partial void MergeLookupUnsuccessful(this ILogger<MergeStateLookup> logger, int statusCode);

    [LoggerMessage(EventId = 7, Level = LogLevel.Error, Message = "Merge gate: lookup timed out")]
    public static partial void MergeLookupTimedOut(this ILogger<MergeStateLookup> logger);

    [LoggerMessage(EventId = 8, Level = LogLevel.Error, Message = "Merge gate: lookup failed: {Error}")]
    public static partial void MergeLookupFailed(this ILogger<MergeStateLookup> logger, string error);
}
