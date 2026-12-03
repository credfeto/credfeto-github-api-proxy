using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class UpstreamClientTests : TestBase
{
    private static readonly Uri RequestUri = new("https://api.github.com/repos/owner/repo");

    private readonly FakeTimeProvider _timeProvider = new();

    [Fact]
    public void CreatesAnInvoker()
    {
        using HttpMessageInvoker invoker = UpstreamClient.Create(this._timeProvider);

        Assert.NotNull(invoker);
    }

    [Fact]
    public async Task ReturnsTheResponseWhenGitHubAnswersInTimeAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))
        );

        using HttpResponseMessage response = await this.SendAsync(
            handler: handler,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: HttpStatusCode.OK, actual: response.StatusCode);
    }

    [Fact]
    public async Task TurnsATimeoutIntoAnUpstreamFailureAsync()
    {
        using FakeUpstreamHandler handler = new(
            async (_, cancellationToken) =>
            {
                this._timeProvider.Advance(UpstreamClient.ResponseHeadersTimeout);
                await Task.Delay(delay: Timeout.InfiniteTimeSpan, cancellationToken: cancellationToken);

                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        );

        HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            this.SendAsync(handler: handler, cancellationToken: this.CancellationToken())
        );

        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }

    [Fact]
    public async Task PropagatesTheCallersCancellationAsync()
    {
        using CancellationTokenSource caller = new();
        using FakeUpstreamHandler handler = new(
            async (_, cancellationToken) =>
            {
                await caller.CancelAsync();
                await Task.Delay(delay: Timeout.InfiniteTimeSpan, cancellationToken: cancellationToken);

                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            this.SendAsync(handler: handler, cancellationToken: caller.Token)
        );
    }

    private async Task<HttpResponseMessage> SendAsync(FakeUpstreamHandler handler, CancellationToken cancellationToken)
    {
        using ResponseHeadersTimeoutHandler timeoutHandler = new(
            innerHandler: handler,
            timeout: UpstreamClient.ResponseHeadersTimeout,
            timeProvider: this._timeProvider
        );
        using HttpMessageInvoker invoker = new(handler: timeoutHandler, disposeHandler: false);
        using HttpRequestMessage request = new(method: HttpMethod.Get, requestUri: RequestUri);

        return await invoker.SendAsync(request: request, cancellationToken: cancellationToken);
    }
}
