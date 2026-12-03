using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

public static class UpstreamClient
{
    // Redirects and compressed bodies are passed to the client untouched (after URL rewriting) rather than
    // followed or decoded here, and no cookies are kept between callers sharing the connection pool.
    [SuppressMessage(
        category: "Microsoft.Reliability",
        checkId: "CA2000:Dispose objects before losing scope",
        Justification = "The invoker owns the handler (disposeHandler: true) and disposes it with itself"
    )]
    public static HttpMessageInvoker Create()
    {
        return new(
            handler: new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.None,
            },
            disposeHandler: true
        );
    }
}
