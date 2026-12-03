using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

public static class UpstreamClient
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan ResponseHeadersTimeout = TimeSpan.FromSeconds(100);

    // Redirects and compressed bodies are passed to the client untouched (after URL rewriting) rather than
    // followed or decoded here, and no cookies are kept between callers sharing the connection pool.
    // Connecting and waiting for GitHub to start responding are both bounded, so a stalled upstream ends in
    // the usual upstream-failure response rather than holding the caller's request open.
    [SuppressMessage(
        category: "Microsoft.Reliability",
        checkId: "CA2000:Dispose objects before losing scope",
        Justification = "The invoker owns the handler chain (disposeHandler: true) and disposes it with itself"
    )]
    public static HttpMessageInvoker Create(TimeProvider timeProvider)
    {
        return new(
            handler: new ResponseHeadersTimeoutHandler(
                innerHandler: new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    AutomaticDecompression = DecompressionMethods.None,
                    ConnectTimeout = ConnectTimeout,
                },
                timeout: ResponseHeadersTimeout,
                timeProvider: timeProvider
            ),
            disposeHandler: true
        );
    }
}
