using System;
using System.Net;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

public static class UpstreamClient
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan ResponseHeadersTimeout = TimeSpan.FromSeconds(100);

    // Each part of the handler chain is a container-owned singleton, so the container disposes all of them
    // at shutdown and the invoker is created with disposeHandler: false rather than owning the chain itself.
    public static IServiceCollection AddUpstreamClient(this IServiceCollection services)
    {
        return services
            .AddSingleton(static _ => CreateConnectionHandler())
            .AddSingleton(static services => new ResponseHeadersTimeoutHandler(
                innerHandler: services.GetRequiredService<SocketsHttpHandler>(),
                timeout: ResponseHeadersTimeout,
                timeProvider: services.GetRequiredService<TimeProvider>()
            ))
            .AddSingleton(static services => new HttpMessageInvoker(
                handler: services.GetRequiredService<ResponseHeadersTimeoutHandler>(),
                disposeHandler: false
            ));
    }

    // Redirects and compressed bodies are passed to the client untouched (after URL rewriting) rather than
    // followed or decoded here, and no cookies are kept between callers sharing the connection pool.
    // Connecting and waiting for GitHub to start responding are both bounded, so a stalled upstream ends in
    // the usual upstream-failure response rather than holding the caller's request open.
    public static SocketsHttpHandler CreateConnectionHandler()
    {
        return new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = ConnectTimeout,
        };
    }
}
