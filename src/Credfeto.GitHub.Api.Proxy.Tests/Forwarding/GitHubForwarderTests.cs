using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Policy;
using FunFair.Test.Common;
using FunFair.Test.Infrastructure.Mocks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class GitHubForwarderTests : TestBase
{
    private const string HOST = "proxy.local";

    private const string REPO_PATH = "/repos/alice/myrepo";

    private const string UPSTREAM_REPO_BODY = """{"url":"https://api.github.com/repos/alice/myrepo"}""";

    private const string PROXIED_REPO_BODY = """{"url":"http://proxy.local/repos/alice/myrepo"}""";

    private const string ETAG = "\"abc\"";

    private const int EVENT_UPSTREAM_ERROR = 9;
    private const int EVENT_REWRITE_SKIPPED = 10;
    private const int EVENT_UPSTREAM_5XX = 11;

    private static readonly CredentialPair Credential = new(ProxyToken: "proxy-token", GitHubPat: "github-pat");

    private static readonly ProxySettings Settings = new(PublicScheme: null, CacheTimeToLive: TimeSpan.FromSeconds(60));

    private readonly ResponseCache _cache;
    private readonly CapturingLogger<GitHubForwarder> _logger = new();
    private readonly FakeTimeProvider _timeProvider = new();

    public GitHubForwarderTests()
    {
        // ETags outlive the responses they validate, so a request after the response expires is revalidated.
        this._cache = new(
            etagStore: new InMemoryExpiringCache<ETagEntry>(
                timeToLive: TimeSpan.FromHours(1),
                timeProvider: this._timeProvider
            ),
            responseStore: new InMemoryExpiringCache<CachedResponse>(
                timeToLive: Settings.CacheTimeToLive,
                timeProvider: this._timeProvider
            ),
            maxTotalBytes: Settings.CacheMaxBytes
        );
    }

    [Fact]
    public async Task RejectsARequestWithoutAHostAsync()
    {
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(Json(HttpStatusCode.OK, "{}")));
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = new() { Request = { Method = "GET" }, Response = { Body = responseBody } };

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: StatusCodes.Status400BadRequest, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"message":"Bad request: missing Host header"}""", actual: ReadBody(responseBody));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RewritesAndCachesAJsonResponseAsync()
    {
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(RepoResponse()));

        await using MemoryStream firstBody = new();
        DefaultHttpContext first = CreateContext(method: "GET", responseBody: firstBody);
        await this.ForwardAsync(
            handler: handler,
            context: first,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        await using MemoryStream secondBody = new();
        DefaultHttpContext second = CreateContext(method: "GET", responseBody: secondBody);
        await this.ForwardAsync(
            handler: handler,
            context: second,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: StatusCodes.Status200OK, actual: first.Response.StatusCode);
        Assert.Equal(expected: PROXIED_REPO_BODY, actual: ReadBody(firstBody));
        Assert.Equal(expected: PROXIED_REPO_BODY.Length, actual: first.Response.ContentLength);
        Assert.Equal(
            expected: "<http://proxy.local/repos/alice/myrepo?page=2>; rel=\"next\"",
            actual: first.Response.Headers["Link"].ToString()
        );

        Assert.Equal(expected: StatusCodes.Status200OK, actual: second.Response.StatusCode);
        Assert.Equal(expected: PROXIED_REPO_BODY, actual: ReadBody(secondBody));

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: "GET", actual: sent.Method);
        Assert.Equal(expected: "https://api.github.com/repos/alice/myrepo", actual: sent.Uri);
        Assert.Equal(expected: "token github-pat", actual: sent.Headers["Authorization"]);
        Assert.Equal(expected: UpstreamHosts.USER_AGENT, actual: sent.Headers["User-Agent"]);
        Assert.False(condition: sent.Headers.ContainsKey("If-None-Match"), userMessage: "No ETag was cached yet");
    }

    [Fact]
    public async Task ReplaysTheStoredResponseWhenGitHubReportsItUnchangedAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (request, _) =>
                Task.FromResult(request.Headers.IfNoneMatch.Count == 0 ? RepoResponse() : NotModified())
        );

        await using MemoryStream firstBody = new();
        await this.ForwardAsync(
            handler: handler,
            context: CreateContext(method: "GET", responseBody: firstBody),
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        this._timeProvider.Advance(Settings.CacheTimeToLive + TimeSpan.FromSeconds(1));

        await using MemoryStream secondBody = new();
        DefaultHttpContext second = CreateContext(method: "GET", responseBody: secondBody);
        await this.ForwardAsync(
            handler: handler,
            context: second,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: StatusCodes.Status200OK, actual: second.Response.StatusCode);
        Assert.Equal(expected: PROXIED_REPO_BODY, actual: ReadBody(secondBody));
        Assert.Equal(expected: "4999", actual: second.Response.Headers["X-RateLimit-Remaining"].ToString());
        Assert.Equal(expected: 2, actual: handler.Requests.Count);
        Assert.Equal(expected: ETAG, actual: handler.Requests[1].Headers["If-None-Match"]);
    }

    [Fact]
    public async Task InjectsTheInstalledVersionIntoTheMetaResponseAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) =>
                Task.FromResult(Json(HttpStatusCode.OK, """{"verifiable_password_authentication":false}"""))
        );
        await using MemoryStream responseBody = new();

        await this.ForwardAsync(
            handler: handler,
            context: CreateContext(method: "GET", responseBody: responseBody),
            request: Get("/meta"),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(
            expected: """{"verifiable_password_authentication":false,"installed_version":"3.30.0"}""",
            actual: ReadBody(responseBody)
        );
    }

    [Fact]
    public async Task DoesNotCacheAnUnsuccessfulResponseAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromResult(Json(HttpStatusCode.NotFound, """{"message":"Not Found"}"""))
        );

        for (int attempt = 0; attempt < 2; attempt++)
        {
            await using MemoryStream responseBody = new();
            DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);
            await this.ForwardAsync(
                handler: handler,
                context: context,
                request: Get(REPO_PATH),
                limits: ForwardingLimits.Default
            );

            Assert.Equal(expected: StatusCodes.Status404NotFound, actual: context.Response.StatusCode);
        }

        Assert.Equal(expected: 2, actual: handler.Requests.Count);
    }

    [Fact]
    public async Task CachesAnUneditedBodyInAnArrayOfExactlyItsLengthAsync()
    {
        const string body = """{"id":1}""";
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(Json(HttpStatusCode.OK, body)));
        await using MemoryStream responseBody = new();

        await this.ForwardAsync(
            handler: handler,
            context: CreateContext(method: "GET", responseBody: responseBody),
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        string key = ResponseCacheKey.Build(
            method: "GET",
            url: REPO_PATH,
            bodyHash: RequestBodyHash.Compute([]),
            callerId: Credential.ProxyToken,
            proxyOrigin: "http://" + HOST
        );
        CachedResponse? cached = this._cache.GetCachedResponse(key);

        Assert.NotNull(cached);
        Assert.Equal(expected: body, actual: Encoding.UTF8.GetString(cached.Body.Span));
        Assert.True(
            MemoryMarshal.TryGetArray(memory: cached.Body, out ArraySegment<byte> segment),
            userMessage: "The cached body should be backed by an array"
        );
        Assert.Equal(expected: cached.Body.Length, actual: segment.Array?.Length);
    }

    [Fact]
    public async Task StreamsAJsonResponseTooLargeToRewriteAsync()
    {
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(RepoResponse()));
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default with
            {
                MaxRewriteBytes = 4,
            }
        );

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: UPSTREAM_REPO_BODY, actual: ReadBody(responseBody));
        Assert.Equal(
            expected: "<http://proxy.local/repos/alice/myrepo?page=2>; rel=\"next\"",
            actual: context.Response.Headers["Link"].ToString()
        );
        Assert.Equal(expected: EVENT_REWRITE_SKIPPED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task StreamsTheResponseToAHeadRequestAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromResult(Json(HttpStatusCode.OK, string.Empty))
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "HEAD", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Null(context.Response.ContentLength);
        Assert.Equal(expected: 0, actual: responseBody.Length);
        Assert.Equal(expected: "HEAD", actual: Assert.Single(handler.Requests).Method);
    }

    [Fact]
    public async Task StreamsANonJsonResponseUnchangedAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            content: "see https://api.github.com/repos/alice/myrepo",
                            encoding: Encoding.UTF8,
                            mediaType: "text/plain"
                        ),
                    }
                )
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get("/repos/alice/myrepo/readme"),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: "see https://api.github.com/repos/alice/myrepo", actual: ReadBody(responseBody));
        Assert.Equal(expected: "text/plain; charset=utf-8", actual: context.Response.Headers.ContentType.ToString());
        Assert.Empty(this._logger.Entries);
    }

    [Fact]
    public async Task ReportsAStreamedServerErrorForAPostWithABoundedCopyOfTheBodyAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.BadGateway)
                    {
                        Content = new StringContent(
                            content: "upstream broke",
                            encoding: Encoding.UTF8,
                            mediaType: "text/plain"
                        ),
                    }
                )
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "POST", responseBody: responseBody);
        context.Request.Headers.ContentType = "text/plain";

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Post(path: "/repos/alice/myrepo/issues", body: "hello", json: null, graphQL: null),
            limits: ForwardingLimits.Default with
            {
                MaxDiagnosticBytes = 8,
            }
        );

        Assert.Equal(expected: StatusCodes.Status502BadGateway, actual: context.Response.StatusCode);
        Assert.Equal(expected: "upstream broke", actual: ReadBody(responseBody));
        Assert.Equal(expected: "hello", actual: Assert.Single(handler.Requests).Body);

        CapturedLogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(expected: EVENT_UPSTREAM_5XX, actual: entry.EventId.Id);
        Assert.Contains(
            expectedSubstring: "\\u003Cbuffer: 5 bytes\\u003E",
            actualString: entry.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"upstream\"",
            actualString: entry.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "broke",
            actualString: entry.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "github-pat",
            actualString: entry.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ReportsABufferedServerErrorForAGraphQLPostAsync()
    {
        const string errorBody = """{"errors":[{"message":"Something went wrong"}]}""";

        using FakeUpstreamHandler handler = new(
            static (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent(
                            content: errorBody,
                            encoding: Encoding.UTF8,
                            mediaType: "application/graphql-response+json"
                        ),
                    }
                )
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "POST", responseBody: responseBody);
        const string requestBody = """{"query":"mutation { addStar }"}""";
        JsonElement json = JsonElement.Parse(requestBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Post(path: "/graphql", body: requestBody, json: json, graphQL: GraphQLRequest.Parse(json)),
            limits: ForwardingLimits.Default with
            {
                MaxDiagnosticBytes = 8,
            }
        );

        Assert.Equal(expected: StatusCodes.Status500InternalServerError, actual: context.Response.StatusCode);
        Assert.Equal(expected: errorBody, actual: ReadBody(responseBody));
        Assert.Equal(expected: EVENT_UPSTREAM_5XX, actual: Assert.Single(this._logger.EventIds()));
        string message = Assert.Single(this._logger.Entries).Message;
        Assert.DoesNotContain(
            expectedSubstring: "Something",
            actualString: message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "addStar",
            actualString: message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\\u003Ctruncated: 32 bytes\\u003E",
            actualString: message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ReportsAServerErrorForAPostWithoutABodyAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "POST", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get("/repos/alice/myrepo/dispatches"),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: StatusCodes.Status503ServiceUnavailable, actual: context.Response.StatusCode);
        CapturedLogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(expected: EVENT_UPSTREAM_5XX, actual: entry.EventId.Id);
        Assert.DoesNotContain(
            expectedSubstring: "buffer:",
            actualString: entry.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ReturnsBadGatewayWhenGitHubCannotBeReachedAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("connection refused"))
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        AssertBadGateway(context: context, responseBody: responseBody);
        Assert.Equal(expected: EVENT_UPSTREAM_ERROR, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task ReturnsBadGatewayWhenAJsonBodyCannotBeReadAsync()
    {
        using FakeUpstreamHandler handler = new(
            static (_, _) => Task.FromResult(FailingResponse(mediaType: "application/json"))
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        AssertBadGateway(context: context, responseBody: responseBody);
        Assert.Equal(expected: EVENT_UPSTREAM_ERROR, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task DisposesTheResponseWhenItsBodyCannotBeOpenedAsync()
    {
        using UnopenableContent content = new();
        using FakeUpstreamHandler handler = new(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })
        );
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        AssertBadGateway(context: context, responseBody: responseBody);
        Assert.Equal(expected: EVENT_UPSTREAM_ERROR, actual: Assert.Single(this._logger.EventIds()));
        Assert.True(condition: content.Disposed, userMessage: "Upstream response should be disposed");
    }

    [Fact]
    public async Task AbortsTheConnectionWhenAStreamedBodyFailsAfterTheHeadersAsync()
    {
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(FailingResponse(mediaType: null)));
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);
        RecordingLifetimeFeature lifetime = new();
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get("/repos/alice/myrepo/tarball"),
            limits: ForwardingLimits.Default
        );

        Assert.True(condition: lifetime.Aborted, userMessage: "Connection should be aborted");
        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: EVENT_UPSTREAM_ERROR, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task SendsTheClientsUserAgentButNeverItsCredentialsAsync()
    {
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(Json(HttpStatusCode.OK, "{}")));
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);
        context.Request.Headers.UserAgent = "gh/2.0";
        context.Request.Headers.Authorization = "token proxy-token";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.1";

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: "gh/2.0", actual: sent.Headers["User-Agent"]);
        Assert.Equal(expected: "token github-pat", actual: sent.Headers["Authorization"]);
        Assert.False(
            condition: sent.Headers.ContainsKey("X-Forwarded-For"),
            userMessage: "Forwarding chain is dropped"
        );
    }

    [Fact]
    public async Task RewritesToHttpsWhenATrustedHopForwardedHttpsAsync()
    {
        using FakeUpstreamHandler handler = new(static (_, _) => Task.FromResult(RepoResponse()));
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(method: "GET", responseBody: responseBody);
        context.Features.Set<IHttpConnectionFeature>(
            new HttpConnectionFeature { RemoteIpAddress = IPAddress.Loopback }
        );
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await this.ForwardAsync(
            handler: handler,
            context: context,
            request: Get(REPO_PATH),
            limits: ForwardingLimits.Default
        );

        Assert.Equal(expected: """{"url":"https://proxy.local/repos/alice/myrepo"}""", actual: ReadBody(responseBody));
    }

    private async Task ForwardAsync(
        FakeUpstreamHandler handler,
        HttpContext context,
        ForwardRequest request,
        ForwardingLimits limits
    )
    {
        using HttpMessageInvoker invoker = new(handler: handler, disposeHandler: false);
        GitHubForwarder forwarder = new(
            invoker: invoker,
            cache: this._cache,
            settings: Settings,
            limits: limits,
            logger: this._logger
        );

        await forwarder.ForwardAsync(context: context, request: request);
    }

    private static DefaultHttpContext CreateContext(string method, Stream responseBody)
    {
        return new() { Request = { Method = method, Host = new(HOST) }, Response = { Body = responseBody } };
    }

    private static ForwardRequest Get(string path)
    {
        return new(
            Target: new(PathAndQuery: path, Path: path),
            Credential: Credential,
            Body: ReadOnlyMemory<byte>.Empty,
            HasBody: false,
            Json: null,
            GraphQL: null
        );
    }

    private static ForwardRequest Post(string path, string body, JsonElement? json, GraphQLRequest? graphQL)
    {
        return new(
            Target: new(PathAndQuery: path, Path: path),
            Credential: Credential,
            Body: Encoding.UTF8.GetBytes(body),
            HasBody: true,
            Json: json,
            GraphQL: graphQL
        );
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body)
    {
        return new(statusCode)
        {
            Content = new StringContent(content: body, encoding: Encoding.UTF8, mediaType: "application/json"),
        };
    }

    private static HttpResponseMessage RepoResponse()
    {
        HttpResponseMessage response = Json(statusCode: HttpStatusCode.OK, body: UPSTREAM_REPO_BODY);
        response.Headers.TryAddWithoutValidation(name: "ETag", value: ETAG);
        response.Headers.TryAddWithoutValidation(
            name: "Link",
            value: "<https://api.github.com/repos/alice/myrepo?page=2>; rel=\"next\""
        );

        return response;
    }

    private static HttpResponseMessage NotModified()
    {
        HttpResponseMessage response = new(HttpStatusCode.NotModified);
        response.Headers.TryAddWithoutValidation(name: "X-RateLimit-Remaining", value: "4999");

        return response;
    }

    private static HttpResponseMessage FailingResponse(string? mediaType)
    {
        StreamContent content = new(new FailingReadStream());

        if (mediaType is not null)
        {
            content.Headers.ContentType = new(mediaType);
        }

        return new(HttpStatusCode.OK) { Content = content };
    }

    private static void AssertBadGateway(HttpContext context, MemoryStream responseBody)
    {
        Assert.Equal(expected: StatusCodes.Status502BadGateway, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"message":"Bad gateway"}""", actual: ReadBody(responseBody));
    }

    private static string ReadBody(MemoryStream responseBody)
    {
        return Encoding.UTF8.GetString(responseBody.ToArray());
    }
}
