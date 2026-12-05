using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Tests.Forwarding;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

// Runs the whole server over real HTTP, with only the connection to GitHub replaced by a fake upstream, so the
// endpoint routing, authentication, policy checks, merge gate and forwarding are exercised together.
public sealed class EndToEndSmokeTests : TestBase
{
    private const string PROXY_TOKEN = "proxy-token";

    private const string GITHUB_PAT = "github-pat";

    private const string UPSTREAM_ORIGIN = "https://api.github.com";

    private const string UPSTREAM_BODY = """{"ok":true}""";

    private const string JSON_MEDIA_TYPE = "application/json";

    private const string MERGE_PATH = "/repos/alice/myrepo/pulls/1/merge";

    private const string GRAPHQL_MERGE_BODY =
        """{"query":"mutation { mergePullRequest(input:{pullRequestId:\"PR_x\"}) { pullRequest { merged } } }"}""";

    [Theory]
    [InlineData("POST", "/alice/myrepo.git/git-receive-pack", null)]
    [InlineData("GET", "/alice/myrepo.git/info/refs?service=git-receive-pack", null)]
    [InlineData("POST", "/repos/alice/myrepo/git/refs", "{}")]
    [InlineData("PATCH", "/repos/alice/myrepo/git/refs/heads/main", "{}")]
    [InlineData("DELETE", "/repos/alice/myrepo/git/refs/heads/main", null)]
    public async Task RefusesPushesAndRefUpdatesAsync(string method, string path, string? body)
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "CLEAN");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: method,
            path: path,
            body: body,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: HttpStatusCode.Forbidden, actual: response.StatusCode);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ForwardsARestRequestWithThePatSwappedInAsync()
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "CLEAN");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "GET",
            path: "/repos/alice/myrepo/issues",
            body: null,
            cancellationToken: this.CancellationToken()
        );

        await AssertForwardedAsync(response: response);

        SentRequest sent = Assert.Single(upstream.Requests);
        Assert.Equal(expected: "GET", actual: sent.Method);
        Assert.Equal(expected: UPSTREAM_ORIGIN + "/repos/alice/myrepo/issues", actual: sent.Uri);
        Assert.Equal(expected: "token " + GITHUB_PAT, actual: sent.Headers["Authorization"]);
    }

    [Fact]
    public async Task ForwardsAGraphQLQueryWithThePatSwappedInAsync()
    {
        const string body = """{"query":"query { viewer { login } }"}""";
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "CLEAN");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "POST",
            path: "/graphql",
            body: body,
            cancellationToken: this.CancellationToken()
        );

        await AssertForwardedAsync(response: response);

        SentRequest sent = Assert.Single(upstream.Requests);
        Assert.Equal(expected: UPSTREAM_ORIGIN + "/graphql", actual: sent.Uri);
        Assert.Equal(expected: "token " + GITHUB_PAT, actual: sent.Headers["Authorization"]);
        Assert.Equal(expected: body, actual: sent.Body);
    }

    [Fact]
    public async Task AllowsCreatingAPullRequestAsync()
    {
        const string body = """{"title":"t","head":"feature","base":"main"}""";
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "CLEAN");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "POST",
            path: "/repos/alice/myrepo/pulls",
            body: body,
            cancellationToken: this.CancellationToken()
        );

        await AssertForwardedAsync(response: response);

        SentRequest sent = Assert.Single(upstream.Requests);
        Assert.Equal(expected: "POST", actual: sent.Method);
        Assert.Equal(expected: UPSTREAM_ORIGIN + "/repos/alice/myrepo/pulls", actual: sent.Uri);
        Assert.Equal(expected: "token " + GITHUB_PAT, actual: sent.Headers["Authorization"]);
    }

    [Fact]
    public async Task DoesNotForwardARequestWithAnUnknownProxyTokenAsync()
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "CLEAN");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpRequestMessage request = new(method: HttpMethod.Get, requestUri: "/repos/alice/myrepo/issues");
        Assert.True(
            request.Headers.TryAddWithoutValidation(name: "Authorization", value: "token not-a-proxy-token"),
            userMessage: "Authorization header should be added"
        );

        using HttpResponseMessage response = await proxy.Client.SendAsync(
            request: request,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: response.StatusCode);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("CLEAN")]
    [InlineData("HAS_HOOKS")]
    [InlineData("UNSTABLE")]
    public async Task MergesAPullRequestInAMergeableStateAsync(string mergeState)
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: mergeState);
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "PUT",
            path: MERGE_PATH,
            body: "{}",
            cancellationToken: this.CancellationToken()
        );

        await AssertForwardedAsync(response: response);

        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        AssertMergeStateLookup(upstream.Requests[0]);

        SentRequest merge = upstream.Requests[1];
        Assert.Equal(expected: "PUT", actual: merge.Method);
        Assert.Equal(expected: UPSTREAM_ORIGIN + MERGE_PATH, actual: merge.Uri);
        Assert.Equal(expected: "token " + GITHUB_PAT, actual: merge.Headers["Authorization"]);
    }

    [Theory]
    [InlineData("BLOCKED")]
    [InlineData("BEHIND")]
    [InlineData("DIRTY")]
    [InlineData("DRAFT")]
    [InlineData("UNKNOWN")]
    [InlineData(null)]
    public async Task RefusesToMergeAPullRequestThatIsNotMergeableAsync(string? mergeState)
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: mergeState);
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "PUT",
            path: MERGE_PATH,
            body: "{}",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: HttpStatusCode.Forbidden, actual: response.StatusCode);
        AssertMergeStateLookup(Assert.Single(upstream.Requests));
    }

    [Fact]
    public async Task ForwardsAGraphQLMergeOfAMergeablePullRequestAsync()
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "CLEAN");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "POST",
            path: "/graphql",
            body: GRAPHQL_MERGE_BODY,
            cancellationToken: this.CancellationToken()
        );

        await AssertForwardedAsync(response: response);

        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        AssertMergeStateLookup(upstream.Requests[0]);
        Assert.Equal(expected: GRAPHQL_MERGE_BODY, actual: upstream.Requests[1].Body);
    }

    [Fact]
    public async Task RefusesAGraphQLMergeOfAPullRequestThatIsNotMergeableAsync()
    {
        FakeUpstreamHandler upstream = CreateUpstream(mergeState: "BLOCKED");
        await using RunningProxy proxy = await this.StartAsync(upstream);

        using HttpResponseMessage response = await proxy.SendAsync(
            method: "POST",
            path: "/graphql",
            body: GRAPHQL_MERGE_BODY,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: HttpStatusCode.Forbidden, actual: response.StatusCode);
        AssertMergeStateLookup(Assert.Single(upstream.Requests));
    }

    private static async Task AssertForwardedAsync(HttpResponseMessage response)
    {
        Assert.Equal(expected: HttpStatusCode.OK, actual: response.StatusCode);
        Assert.Equal(
            expected: UPSTREAM_BODY,
            actual: await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)
        );
    }

    private static void AssertMergeStateLookup(SentRequest lookup)
    {
        Assert.Equal(expected: "POST", actual: lookup.Method);
        Assert.Equal(expected: UPSTREAM_ORIGIN + "/graphql", actual: lookup.Uri);
        Assert.Equal(expected: "token " + GITHUB_PAT, actual: lookup.Headers["Authorization"]);
        Assert.Contains(
            expectedSubstring: "mergeStateStatus",
            actualString: lookup.Body,
            comparisonType: StringComparison.Ordinal
        );
    }

    // The merge state lookup is the only upstream request that asks for mergeStateStatus; no client request here does.
    private static FakeUpstreamHandler CreateUpstream(string? mergeState)
    {
        string lookupBody = mergeState is null
            ? """{"data":{"repository":{"pullRequest":null},"node":null}}"""
            : "{\"data\":{\"repository\":{\"pullRequest\":{\"mergeStateStatus\":\""
                + mergeState
                + "\"}},\"node\":{\"mergeStateStatus\":\""
                + mergeState
                + "\"}}}";

        return new(
            async (request, cancellationToken) =>
            {
                string requestBody = request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        content: requestBody.Contains(
                            value: "mergeStateStatus",
                            comparisonType: StringComparison.Ordinal
                        )
                            ? lookupBody
                            : UPSTREAM_BODY,
                        encoding: Encoding.UTF8,
                        mediaType: JSON_MEDIA_TYPE
                    ),
                };
            }
        );
    }

    private async Task<RunningProxy> StartAsync(FakeUpstreamHandler upstream)
    {
        string credentialsFile = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "credentials-" + Guid.NewGuid().ToString("N") + ".json"
        );
        await File.WriteAllTextAsync(
            path: credentialsFile,
            contents: "[{\"proxyToken\":\"" + PROXY_TOKEN + "\",\"githubPat\":\"" + GITHUB_PAT + "\"}]",
            cancellationToken: this.CancellationToken()
        );

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        _ = builder.Configuration.AddInMemoryCollection([
            new KeyValuePair<string, string?>(key: "CREDENTIALS_FILE", value: credentialsFile),
        ]);
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");

        // Registered after the real upstream client, so it replaces the connection to GitHub.
        _ = builder
            .AddProxyServices()
            .Services.AddSingleton(_ => new HttpMessageInvoker(handler: upstream, disposeHandler: false));

        WebApplication app = builder.Build().MapProxyEndpoints();
        await app.StartAsync(this.CancellationToken());

        string address = AssertReallyNotNull(
            app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()
        )
            .Addresses.First();

        return new(app: app, upstream: upstream, credentialsFile: credentialsFile, baseAddress: new(address));
    }

    private sealed class RunningProxy : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly string _credentialsFile;
        private readonly FakeUpstreamHandler _upstream;

        public RunningProxy(WebApplication app, FakeUpstreamHandler upstream, string credentialsFile, Uri baseAddress)
        {
            this._app = app;
            this._upstream = upstream;
            this._credentialsFile = credentialsFile;
            this.Client = new() { BaseAddress = baseAddress };
        }

        public HttpClient Client { get; }

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this._app.StopAsync(TestContext.Current.CancellationToken);
            await this._app.DisposeAsync();
            this._upstream.Dispose();
            File.Delete(this._credentialsFile);
        }

        public async Task<HttpResponseMessage> SendAsync(
            string method,
            string path,
            string? body,
            CancellationToken cancellationToken
        )
        {
            using HttpRequestMessage request = new(method: new(method), requestUri: path);
            Assert.True(
                request.Headers.TryAddWithoutValidation(name: "Authorization", value: "token " + PROXY_TOKEN),
                userMessage: "Authorization header should be added"
            );

            if (body is not null)
            {
                request.Content = new StringContent(content: body, encoding: Encoding.UTF8, mediaType: JSON_MEDIA_TYPE);
            }

            return await this.Client.SendAsync(request: request, cancellationToken: cancellationToken);
        }
    }
}
