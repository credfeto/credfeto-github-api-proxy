using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using FunFair.Test.Infrastructure.Mocks;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class MergeStateLookupTests : TestBase
{
    private const string LOOKUP_BODY =
        """{"query":"query { node(id: \"PR_1\") { ... on PullRequest { mergeStateStatus } } }"}""";

    private const string UPSTREAM_AUTHORIZATION = "token github-pat";

    private const int EVENT_UNSUCCESSFUL = 6;
    private const int EVENT_TIMED_OUT = 7;
    private const int EVENT_FAILED = 8;

    private readonly CapturingLogger<MergeStateLookup> _logger = new();
    private readonly FakeTimeProvider _timeProvider = new();

    [Fact]
    public async Task ReturnsTheMergeStateGitHubReportsAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) =>
                Task.FromResult(
                    Respond(statusCode: HttpStatusCode.OK, body: """{"data":{"node":{"mergeStateStatus":"CLEAN"}}}""")
                )
        );

        string? state = await this.LookUpAsync(handler: handler, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "CLEAN", actual: state);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: "POST", actual: sent.Method);
        Assert.Equal(expected: "https://api.github.com/graphql", actual: sent.Uri);
        Assert.Equal(expected: UPSTREAM_AUTHORIZATION, actual: sent.Headers["Authorization"]);
        Assert.Equal(expected: UpstreamHosts.USER_AGENT, actual: sent.Headers["User-Agent"]);
        Assert.Equal(expected: LOOKUP_BODY, actual: sent.Body);
        Assert.Empty(this._logger.Entries);
    }

    [Fact]
    public async Task ReturnsNullWhenGitHubRejectsTheLookupAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromResult(Respond(statusCode: HttpStatusCode.BadGateway, body: "{}"))
        );

        string? state = await this.LookUpAsync(handler: handler, cancellationToken: this.CancellationToken());

        Assert.Null(state);
        Assert.Equal(expected: [EVENT_UNSUCCESSFUL], actual: this._logger.EventIds());
    }

    [Fact]
    public async Task ReturnsNullWhenTheLookupTimesOutAsync()
    {
        using FakeUpstreamHandler handler = new(
            async (_, cancellationToken) =>
            {
                this._timeProvider.Advance(ForwardingLimits.Default.MergeStateLookupTimeout);
                await Task.Delay(delay: Timeout.InfiniteTimeSpan, cancellationToken: cancellationToken);

                return Respond(statusCode: HttpStatusCode.OK, body: "{}");
            }
        );

        string? state = await this.LookUpAsync(handler: handler, cancellationToken: this.CancellationToken());

        Assert.Null(state);
        Assert.Equal(expected: [EVENT_TIMED_OUT], actual: this._logger.EventIds());
    }

    [Fact]
    public async Task ReturnsNullWhenTheRequestFailsAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("connection refused"))
        );

        string? state = await this.LookUpAsync(handler: handler, cancellationToken: this.CancellationToken());

        Assert.Null(state);
        CapturedLogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(expected: EVENT_FAILED, actual: entry.EventId.Id);
        Assert.Contains(
            expectedSubstring: "connection refused",
            actualString: entry.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ReturnsNullWhenTheResponseCannotBeReadAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromException<HttpResponseMessage>(new IOException("connection reset"))
        );

        string? state = await this.LookUpAsync(handler: handler, cancellationToken: this.CancellationToken());

        Assert.Null(state);
        Assert.Equal(expected: [EVENT_FAILED], actual: this._logger.EventIds());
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

                return Respond(statusCode: HttpStatusCode.OK, body: "{}");
            }
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            this.LookUpAsync(handler: handler, cancellationToken: caller.Token).AsTask()
        );

        Assert.Empty(this._logger.Entries);
    }

    private async ValueTask<string?> LookUpAsync(FakeUpstreamHandler handler, CancellationToken cancellationToken)
    {
        using HttpMessageInvoker invoker = new(handler: handler, disposeHandler: false);
        MergeStateLookup lookup = new(
            invoker: invoker,
            limits: ForwardingLimits.Default,
            timeProvider: this._timeProvider,
            logger: this._logger
        );

        return await lookup.LookUpAsync(
            lookupRequestBody: LOOKUP_BODY,
            upstreamAuthorization: UPSTREAM_AUTHORIZATION,
            cancellationToken: cancellationToken
        );
    }

    private static HttpResponseMessage Respond(HttpStatusCode statusCode, string body)
    {
        return new(statusCode) { Content = new StringContent(body) };
    }
}
