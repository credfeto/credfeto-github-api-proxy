using System;
using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

[DebuggerDisplay("MaxRawRequestBytes={MaxRawRequestBytes}, MaxRewriteBytes={MaxRewriteBytes}")]
public sealed record ForwardingLimits(
    int MaxJsonRequestBytes,
    int MaxRawRequestBytes,
    int MaxRewriteBytes,
    int MaxCacheBytes,
    int MaxDiagnosticBytes,
    TimeSpan MergeStateLookupTimeout
)
{
    private const int MEBIBYTE = 1024 * 1024;

    public const int MAX_REQUEST_BODY_BYTES = 50 * MEBIBYTE;

    // GitHub's GraphQL requests can be large, so JSON bodies get a generous limit; raw bodies (git smart-HTTP,
    // uploads) a larger one. Responses up to MaxRewriteBytes are buffered so embedded URLs can be rewritten,
    // and only those up to MaxCacheBytes are kept, which bounds the cache's memory footprint.
    public static ForwardingLimits Default { get; } =
        new(
            MaxJsonRequestBytes: 10 * MEBIBYTE,
            MaxRawRequestBytes: MAX_REQUEST_BODY_BYTES,
            MaxRewriteBytes: 32 * MEBIBYTE,
            MaxCacheBytes: 4 * MEBIBYTE,
            MaxDiagnosticBytes: 64 * 1024,
            MergeStateLookupTimeout: TimeSpan.FromSeconds(10)
        );
}
