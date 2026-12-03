using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

[DebuggerDisplay("Requests={Requests.Count}")]
internal sealed class FakeUpstreamHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;
    private readonly ConcurrentQueue<SentRequest> _requests = new();

    public FakeUpstreamHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        this._respond = respond;
    }

    public IReadOnlyList<SentRequest> Requests => [.. this._requests];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

        this._requests.Enqueue(
            new(
                Method: request.Method.Method,
                Uri: request.RequestUri?.OriginalString ?? string.Empty,
                Headers: request.Headers.ToDictionary(
                    keySelector: static header => header.Key,
                    elementSelector: static header => string.Join(separator: ',', values: header.Value),
                    comparer: StringComparer.OrdinalIgnoreCase
                ),
                Body: body
            )
        );

        return await this._respond(request, cancellationToken);
    }
}
