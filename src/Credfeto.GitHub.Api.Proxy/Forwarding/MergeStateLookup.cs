using System;
using System.Net.Http;
using System.Net.Mime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Every failure returns null, which MergeGate.CheckMergeState treats as unknown and blocks, so the gate fails
// closed whenever GitHub cannot confirm the pull request is mergeable without an admin bypass.
public sealed class MergeStateLookup
{
    private static readonly Uri GraphQLEndpoint = new(
        Uri.UriSchemeHttps + Uri.SchemeDelimiter + GitHubUpstream.API_HOST + "/graphql"
    );

    private readonly HttpMessageInvoker _invoker;
    private readonly ForwardingLimits _limits;
    private readonly ILogger<MergeStateLookup> _logger;
    private readonly TimeProvider _timeProvider;

    public MergeStateLookup(
        HttpMessageInvoker invoker,
        ForwardingLimits limits,
        TimeProvider timeProvider,
        ILogger<MergeStateLookup> logger
    )
    {
        this._invoker = invoker;
        this._limits = limits;
        this._timeProvider = timeProvider;
        this._logger = logger;
    }

    public async ValueTask<string?> LookUpAsync(
        string lookupRequestBody,
        string upstreamAuthorization,
        CancellationToken cancellationToken
    )
    {
        using CancellationTokenSource timeout = new(
            delay: this._limits.MergeStateLookupTimeout,
            timeProvider: this._timeProvider
        );
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            token1: cancellationToken,
            token2: timeout.Token
        );

        try
        {
            return await this.SendAsync(
                lookupRequestBody: lookupRequestBody,
                upstreamAuthorization: upstreamAuthorization,
                cancellationToken: linked.Token
            );
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.MergeLookupTimedOut();

            return null;
        }
        catch (Exception exception) when (GitHubForwarder.IsUpstreamFailure(exception))
        {
            this._logger.MergeLookupFailed(exception.Message);

            return null;
        }
    }

    private async ValueTask<string?> SendAsync(
        string lookupRequestBody,
        string upstreamAuthorization,
        CancellationToken cancellationToken
    )
    {
        using HttpRequestMessage request = new(method: HttpMethod.Post, requestUri: GraphQLEndpoint);
        request.Headers.TryAddWithoutValidation(name: HeaderNames.Authorization, value: upstreamAuthorization);
        request.Headers.TryAddWithoutValidation(name: HeaderNames.UserAgent, value: UpstreamHosts.USER_AGENT);
        request.Content = new StringContent(
            content: lookupRequestBody,
            encoding: Encoding.UTF8,
            mediaType: MediaTypeNames.Application.Json
        );

        using HttpResponseMessage response = await this._invoker.SendAsync(
            request: request,
            cancellationToken: cancellationToken
        );

        if (!response.IsSuccessStatusCode)
        {
            this._logger.MergeLookupUnsuccessful((int)response.StatusCode);

            return null;
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken);

        return MergeGate.ParseMergeStateStatus(body);
    }
}
