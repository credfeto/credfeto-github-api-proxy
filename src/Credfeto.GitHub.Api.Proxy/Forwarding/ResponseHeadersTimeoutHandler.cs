using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Bounds how long GitHub may take to start answering, so a stalled upstream cannot hold a request and its
// connection open indefinitely. Running out of time becomes an HttpRequestException, which callers already treat
// as an upstream failure; the caller's own cancellation still surfaces as cancellation. Only the wait for the
// response headers is bounded: a large download or git clone may stream its body for as long as it needs.
[DebuggerDisplay("Timeout={_timeout}")]
public sealed class ResponseHeadersTimeoutHandler : DelegatingHandler
{
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _timeProvider;

    public ResponseHeadersTimeoutHandler(HttpMessageHandler innerHandler, TimeSpan timeout, TimeProvider timeProvider)
        : base(innerHandler)
    {
        this._timeout = timeout;
        this._timeProvider = timeProvider;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        using CancellationTokenSource timeout = new(delay: this._timeout, timeProvider: this._timeProvider);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            token1: cancellationToken,
            token2: timeout.Token
        );

        try
        {
            return await base.SendAsync(request: request, cancellationToken: linked.Token);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Covers both this handler's timeout and the connection's ConnectTimeout, which also surfaces as a
            // cancellation the caller did not ask for.
            throw new HttpRequestException(message: "GitHub did not respond in time", inner: exception);
        }
    }
}
