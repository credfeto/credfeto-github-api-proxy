using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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

public sealed class ProxyRequestHandlerTests : TestBase
{
    private const string HOST = "proxy.local";

    private const string PROXY_AUTHORIZATION = "token proxy-token";

    private const string JSON_MEDIA_TYPE = "application/json";

    private const string REPO_PATH = "/repos/alice/myrepo";

    private const string MERGE_PATH = "/repos/alice/myrepo/pulls/1/merge";

    private const string UPSTREAM_ORIGIN = "https://api.github.com";

    private const string UPSTREAM_GRAPHQL = UPSTREAM_ORIGIN + "/graphql";

    private const string UPSTREAM_BODY = """{"ok":true}""";

    private const string CREATE_REF_BODY = """{"query":"mutation { createRef(input:{}) { ref { name } } }"}""";

    private const string INLINE_MERGE_BODY =
        """{"query":"mutation { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }"}""";

    private const string CREATE_PULL_REQUEST_BODY =
        """{"query":"mutation CreatePullRequest($input: CreatePullRequestInput!) { createPullRequest(input: $input) { pullRequest { number url } } }","variables":{"input":{"repositoryId":"R_base123","baseRefName":"main","headRefName":"feature","title":"t"}}}""";

    private const int EVENT_REQUEST_COMPLETED = 1;
    private const int EVENT_GRAPHQL_REQUEST_COMPLETED = 2;

    private static readonly CredentialPair Credential = new(ProxyToken: "proxy-token", GitHubPat: "github-pat");

    private static readonly ProxySettings Settings = new(PublicScheme: null, CacheTimeToLive: TimeSpan.FromSeconds(60));

    private readonly ResponseCache _cache;
    private readonly CapturingLogger<ProxyRequestHandler> _logger = new();
    private readonly FakeTimeProvider _timeProvider = new();

    public ProxyRequestHandlerTests()
    {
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

    [Theory]
    [InlineData("GET", "/health")]
    [InlineData("HEAD", "/HEALTH/")]
    public async Task AnswersTheHealthCheckWithoutForwardingAsync(string method, string path)
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(
            method: method,
            path: path,
            body: null,
            contentType: null,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"status":"ok"}""", actual: ReadBody(responseBody));
        Assert.Empty(handler.Requests);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task ForwardsAnAuthenticatedRequestWithoutABodyAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "GET",
            path: REPO_PATH + "/./issues",
            body: null,
            contentType: null,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: UPSTREAM_BODY, actual: ReadBody(responseBody));

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: UPSTREAM_ORIGIN + REPO_PATH + "/issues", actual: sent.Uri);
        Assert.Equal(expected: "token github-pat", actual: sent.Headers["Authorization"]);

        CapturedLogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: entry.EventId.Id);
        Assert.Equal(expected: "GET " + REPO_PATH + "/issues -> 200", actual: entry.Message);
    }

    [Fact]
    public async Task NormalisesTheRequestLineAsSentRatherThanTheDecodedPathAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "GET",
            path: "/decoded",
            body: null,
            contentType: null,
            responseBody: responseBody
        );
        AssertReallyNotNull(context.Features.Get<IHttpRequestFeature>()).RawTarget =
            "/repos/alice/x/%2e%2E/myrepo?page=2";

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: UPSTREAM_ORIGIN + REPO_PATH + "?page=2", actual: sent.Uri);
    }

    [Fact]
    public async Task FallsBackToTheParsedPathForAnAbsoluteFormTargetAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "GET",
            path: REPO_PATH,
            body: null,
            contentType: null,
            responseBody: responseBody
        );
        AssertReallyNotNull(context.Features.Get<IHttpRequestFeature>()).RawTarget = "http://evil.example.com/user";

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: UPSTREAM_ORIGIN + REPO_PATH, actual: sent.Uri);
    }

    [Fact]
    public async Task ForwardsARawBodyUnchangedAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: "hello",
            contentType: "text/plain",
            responseBody: responseBody
        );
        context.Request.ContentLength = 5;

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: "hello", actual: sent.Body);
    }

    [Fact]
    public async Task ForwardsAChunkedRawBodyAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: "hello",
            contentType: "text/plain",
            responseBody: responseBody
        );
        context.Request.Headers.TransferEncoding = "chunked";

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: "hello", actual: sent.Body);
    }

    [Fact]
    public async Task RejectsABodyWhoseDeclaredLengthIsTooLargeAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: "{}",
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );
        context.Request.ContentLength = 2;

        await this.HandleAsync(
            handler: handler,
            context: context,
            limits: ForwardingLimits.Default with
            {
                MaxJsonRequestBytes = 1,
            }
        );

        AssertTooLarge(context: context, responseBody: responseBody, handler: handler);
    }

    [Fact]
    public async Task RejectsABodyThatGrowsPastTheLimitWhileReadingAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: "hello",
            contentType: "text/plain",
            responseBody: responseBody
        );

        await this.HandleAsync(
            handler: handler,
            context: context,
            limits: ForwardingLimits.Default with
            {
                MaxRawRequestBytes = 4,
            }
        );

        AssertTooLarge(context: context, responseBody: responseBody, handler: handler);
    }

    [Fact]
    public async Task RejectsABodyKestrelStoppedForBeingTooLargeAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: null,
            contentType: "text/plain",
            responseBody: responseBody
        );
        context.Request.Body = new FailingReadStream(
            new BadHttpRequestException(
                message: "Request body too large",
                statusCode: StatusCodes.Status413PayloadTooLarge
            )
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        AssertTooLarge(context: context, responseBody: responseBody, handler: handler);
    }

    [Fact]
    public async Task PropagatesAnyOtherBadRequestFromKestrelAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: null,
            contentType: "text/plain",
            responseBody: responseBody
        );
        context.Request.Body = new FailingReadStream(
            new BadHttpRequestException(
                message: "Unexpected end of request content",
                statusCode: StatusCodes.Status400BadRequest
            )
        );

        await Assert.ThrowsAsync<BadHttpRequestException>(() =>
            this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default)
        );

        Assert.Empty(handler.Requests);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("42")]
    public async Task RejectsABodyThatIsNotAJsonObjectOrArrayAsync(string body)
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: body,
            contentType: "application/json; charset=utf-8",
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status400BadRequest, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"message":"Bad request: invalid JSON body"}""", actual: ReadBody(responseBody));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(null, "Authorization header required")]
    [InlineData("Basic cHJveHk=", "Malformed Authorization header")]
    [InlineData("token not-a-proxy-token", "Invalid proxy token")]
    public async Task RejectsARequestThatDoesNotPresentAProxyTokenAsync(string? authorization, string message)
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(
            method: "GET",
            path: REPO_PATH,
            body: null,
            contentType: null,
            responseBody: responseBody
        );

        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status401Unauthorized, actual: context.Response.StatusCode);
        Assert.Equal(expected: "{\"message\":\"" + message + "\"}", actual: ReadBody(responseBody));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(JSON_MEDIA_TYPE)]
    [InlineData("text/plain")]
    public async Task RejectsAnUnauthenticatedRequestWithoutReadingItsBodyAsync(string contentType)
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateContext(
            method: "POST",
            path: "/graphql",
            body: null,
            contentType: contentType,
            responseBody: responseBody
        );
        context.Request.ContentLength = ForwardingLimits.MAX_REQUEST_BODY_BYTES + 1L;
        context.Request.Body = new FailingReadStream();

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status401Unauthorized, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"message":"Authorization header required"}""", actual: ReadBody(responseBody));
        Assert.Empty(handler.Requests);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task BlocksARestOperationThatWritesGitObjectsAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/git/refs",
            body: "{}",
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        JsonElement blocked = AssertBlocked(context: context, responseBody: responseBody, handler: handler);
        Assert.Equal(expected: "POST", actual: blocked.GetProperty("method").GetString());
        Assert.Equal(expected: REPO_PATH + "/git/refs", actual: blocked.GetProperty("path").GetString());
    }

    [Fact]
    public async Task ForwardsARestMergeOfACleanPullRequestAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "PUT",
            path: MERGE_PATH,
            body: "{}",
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: 2, actual: handler.Requests.Count);
        Assert.Equal(expected: UPSTREAM_GRAPHQL, actual: handler.Requests[0].Uri);
        Assert.Equal(expected: "token github-pat", actual: handler.Requests[0].Headers["Authorization"]);
        Assert.Equal(expected: UPSTREAM_ORIGIN + MERGE_PATH, actual: handler.Requests[1].Uri);
    }

    [Theory]
    [InlineData("DIRTY")]
    [InlineData(null)]
    public async Task BlocksARestMergeThatIsNotCleanAsync(string? mergeState)
    {
        using FakeUpstreamHandler handler = CreateUpstream(mergeState);
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "PUT",
            path: MERGE_PATH,
            body: "{}",
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        JsonElement blocked = AssertBlockedAfterLookup(context: context, responseBody: responseBody, handler: handler);
        Assert.Contains(
            expectedSubstring: "mergeStateStatus: " + (mergeState ?? "unknown"),
            actualString: blocked.GetProperty("reason").GetString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task BlocksARestMergeOfAPullRequestNumberGitHubCannotHoldAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "PUT",
            path: "/repos/alice/myrepo/pulls/99999999999/merge",
            body: null,
            contentType: null,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        JsonElement blocked = AssertBlocked(context: context, responseBody: responseBody, handler: handler);
        Assert.False(
            condition: blocked.TryGetProperty(propertyName: "method", out _),
            userMessage: "Merge blocks omit the method"
        );
    }

    [Theory]
    [InlineData(JSON_MEDIA_TYPE)]
    [InlineData("text/plain")]
    public async Task BlocksAGraphQLMutationThatWritesGitObjectsWhateverItsContentTypeAsync(string contentType)
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/graphql",
            body: CREATE_REF_BODY,
            contentType: contentType,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        JsonElement blocked = AssertBlocked(context: context, responseBody: responseBody, handler: handler);
        Assert.Equal(
            expected: "GraphQL mutation 'createRef' creates or manipulates git objects",
            actual: blocked.GetProperty("reason").GetString()
        );

        CapturedLogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(expected: EVENT_GRAPHQL_REQUEST_COMPLETED, actual: entry.EventId.Id);
        Assert.Equal(expected: "POST /graphql (mutation) -> 403", actual: entry.Message);
    }

    [Fact]
    public async Task BlocksABatchedGraphQLRequestAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/api/graphql",
            body: "[" + CREATE_REF_BODY + "]",
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        _ = AssertBlocked(context: context, responseBody: responseBody, handler: handler);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task ForwardsAGraphQLMergeOfACleanPullRequestAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/graphql",
            body: INLINE_MERGE_BODY,
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: 2, actual: handler.Requests.Count);
        Assert.Contains(
            expectedSubstring: "PR_x",
            actualString: handler.Requests[0].Body,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: INLINE_MERGE_BODY, actual: handler.Requests[1].Body);
    }

    [Fact]
    public async Task BlocksAGraphQLMergeThatIsNotCleanAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream("BLOCKED");
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/graphql",
            body: INLINE_MERGE_BODY,
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        _ = AssertBlockedAfterLookup(context: context, responseBody: responseBody, handler: handler);
    }

    [Fact]
    public async Task FillsTheHeadRepositoryOfACreatePullRequestMutationAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/graphql",
            body: CREATE_PULL_REQUEST_BODY,
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Contains(
            expectedSubstring: "\"headRepositoryId\":\"R_base123\"",
            actualString: sent.Body,
            comparisonType: StringComparison.Ordinal
        );

        CapturedLogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(expected: "POST /graphql (mutation:CreatePullRequest) -> 200", actual: entry.Message);
    }

    [Theory]
    [InlineData("""{"query":"{ viewer { login } }"}""")]
    [InlineData("""{"query":1}""")]
    [InlineData("{}")]
    public async Task LogsAGraphQLRequestWithoutAnOperationTypeAsAPlainRequestAsync(string body)
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/graphql/",
            body: body,
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(expected: body, actual: sent.Body);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Fact]
    public async Task ForwardsAnEmptyGraphQLPostWithoutParsingItAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: "/graphql",
            body: null,
            contentType: JSON_MEDIA_TYPE,
            responseBody: responseBody
        );

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Single(handler.Requests);
        Assert.Equal(expected: EVENT_REQUEST_COMPLETED, actual: Assert.Single(this._logger.EventIds()));
    }

    [Theory]
    [InlineData("/graphql")]
    [InlineData("/GraphQL/")]
    public async Task AnswersARepeatedGraphQLQueryFromTheCacheOnAnyGraphQLPathAsync(string path)
    {
        using FakeUpstreamHandler handler = CreateUpstream();

        for (int attempt = 0; attempt < 2; ++attempt)
        {
            await using MemoryStream responseBody = new();
            DefaultHttpContext context = CreateAuthorizedContext(
                method: "POST",
                path: path,
                body: """{"query":"{ viewer { login } }"}""",
                contentType: JSON_MEDIA_TYPE,
                responseBody: responseBody
            );

            await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

            Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
            Assert.Equal(expected: UPSTREAM_BODY, actual: ReadBody(responseBody));
        }

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task DoesNotReadABodyDeclaredEmptyAsync()
    {
        using FakeUpstreamHandler handler = CreateUpstream();
        await using MemoryStream responseBody = new();
        DefaultHttpContext context = CreateAuthorizedContext(
            method: "POST",
            path: REPO_PATH + "/issues",
            body: null,
            contentType: "text/plain",
            responseBody: responseBody
        );
        context.Request.ContentLength = 0;
        context.Request.Body = new FailingReadStream();

        await this.HandleAsync(handler: handler, context: context, limits: ForwardingLimits.Default);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Single(handler.Requests);
    }

    private static FakeUpstreamHandler CreateUpstream(string? mergeState = "CLEAN")
    {
        string lookupBody = mergeState is null
            ? """{"data":{"node":null}}"""
            : "{\"data\":{\"node\":{\"mergeStateStatus\":\"" + mergeState + "\"}}}";

        return new((request, _) => Task.FromResult(Json(IsMergeStateLookup(request) ? lookupBody : UPSTREAM_BODY)));
    }

    // The lookup is the only upstream request the proxy sends with its own body rather than the client's.
    private static bool IsMergeStateLookup(HttpRequestMessage request)
    {
        return request.Content is StringContent;
    }

    private async Task HandleAsync(FakeUpstreamHandler handler, HttpContext context, ForwardingLimits limits)
    {
        using HttpMessageInvoker invoker = new(handler: handler, disposeHandler: false);
        CredentialStore credentials = new();
        credentials.Replace([Credential]);

        ProxyRequestHandler proxy = new(
            credentials: credentials,
            mergeStateLookup: new(
                invoker: invoker,
                limits: limits,
                timeProvider: this._timeProvider,
                logger: this.GetTypedLogger<MergeStateLookup>()
            ),
            forwarder: new(
                invoker: invoker,
                cache: this._cache,
                settings: Settings,
                limits: limits,
                logger: this.GetTypedLogger<GitHubForwarder>()
            ),
            limits: limits,
            logger: this._logger
        );

        await proxy.HandleAsync(context);
    }

    private static DefaultHttpContext CreateAuthorizedContext(
        string method,
        string path,
        string? body,
        string? contentType,
        Stream responseBody
    )
    {
        DefaultHttpContext context = CreateContext(
            method: method,
            path: path,
            body: body,
            contentType: contentType,
            responseBody: responseBody
        );
        context.Request.Headers.Authorization = PROXY_AUTHORIZATION;

        return context;
    }

    private static DefaultHttpContext CreateContext(
        string method,
        string path,
        string? body,
        string? contentType,
        Stream responseBody
    )
    {
        int queryStart = path.IndexOf(value: '?', comparisonType: StringComparison.Ordinal);

        return new()
        {
            Request =
            {
                Method = method,
                Host = new(HOST),
                Path = queryStart < 0 ? path : path[..queryStart],
                QueryString = queryStart < 0 ? QueryString.Empty : new(path[queryStart..]),
                ContentType = contentType,
                Body = new MemoryStream(Encoding.UTF8.GetBytes(body ?? string.Empty)),
            },
            Response = { Body = responseBody },
        };
    }

    private static HttpResponseMessage Json(string body)
    {
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(content: body, encoding: Encoding.UTF8, mediaType: JSON_MEDIA_TYPE),
        };
    }

    private static void AssertTooLarge(HttpContext context, MemoryStream responseBody, FakeUpstreamHandler handler)
    {
        Assert.Equal(expected: StatusCodes.Status413PayloadTooLarge, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"message":"Request body too large"}""", actual: ReadBody(responseBody));
        Assert.Empty(handler.Requests);
    }

    private static JsonElement AssertBlocked(
        HttpContext context,
        MemoryStream responseBody,
        FakeUpstreamHandler handler
    )
    {
        Assert.Empty(handler.Requests);

        return AssertBlockedResponse(context: context, responseBody: responseBody);
    }

    private static JsonElement AssertBlockedAfterLookup(
        HttpContext context,
        MemoryStream responseBody,
        FakeUpstreamHandler handler
    )
    {
        SentRequest lookup = Assert.Single(handler.Requests);
        Assert.Equal(expected: UPSTREAM_GRAPHQL, actual: lookup.Uri);

        return AssertBlockedResponse(context: context, responseBody: responseBody);
    }

    private static JsonElement AssertBlockedResponse(HttpContext context, MemoryStream responseBody)
    {
        Assert.Equal(expected: StatusCodes.Status403Forbidden, actual: context.Response.StatusCode);

        using JsonDocument document = JsonDocument.Parse(responseBody.ToArray());
        JsonElement blocked = document.RootElement.Clone();
        Assert.Equal(expected: "Operation blocked by proxy policy", actual: blocked.GetProperty("message").GetString());

        return blocked;
    }

    private static string ReadBody(MemoryStream responseBody)
    {
        return Encoding.UTF8.GetString(responseBody.ToArray());
    }
}
