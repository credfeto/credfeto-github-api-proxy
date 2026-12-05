using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Mime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;
using Credfeto.GitHub.Api.Proxy.Models;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Forwards an already authenticated and policy-checked request to GitHub. JSON responses are buffered (up to a
// limit) so api.github.com URLs can be pointed back at the proxy and small ones cached; everything else, such as
// release assets, is streamed so an arbitrarily large body is never held in memory.
public sealed class GitHubForwarder
{
    private static readonly UriCreationOptions SendExactly = new()
    {
        DangerousDisablePathAndQueryCanonicalization = true,
    };

    private static readonly MessageResponse BadGateway = new("Bad gateway");

    private static readonly MessageResponse MissingHost = new("Bad request: missing Host header");

    private readonly ResponseCache _cache;
    private readonly HttpMessageInvoker _invoker;
    private readonly ForwardingLimits _limits;
    private readonly ILogger<GitHubForwarder> _logger;
    private readonly ProxySettings _settings;

    public GitHubForwarder(
        HttpMessageInvoker invoker,
        ResponseCache cache,
        ProxySettings settings,
        ForwardingLimits limits,
        ILogger<GitHubForwarder> logger
    )
    {
        this._invoker = invoker;
        this._cache = cache;
        this._settings = settings;
        this._limits = limits;
        this._logger = logger;
    }

    public async Task ForwardAsync(HttpContext context, ForwardRequest request)
    {
        string? requestHost = context.Request.Headers.Host;

        if (string.IsNullOrEmpty(requestHost))
        {
            await JsonResponseWriter.WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status400BadRequest,
                message: MissingHost
            );

            return;
        }

        string method = context.Request.Method;
        string proxyOrigin =
            ForwardedScheme.Resolve(
                publicScheme: this._settings.PublicScheme,
                // The socket peer, not a forwarded-for address: it decides whether X-Forwarded-Proto is trusted.
                remoteAddress: context.Features.Get<IHttpConnectionFeature>()?.RemoteIpAddress,
                forwardedProto: context.Request.Headers[ProxyHeaders.X_FORWARDED_PROTO]
            )
            + "://"
            + requestHost;

        string? cacheKey = BuildCacheKey(method: method, request: request, proxyOrigin: proxyOrigin);

        if (cacheKey is not null && this._cache.GetCachedResponse(cacheKey) is { } cached)
        {
            await WriteBufferedAsync(context: context, response: cached, headers: cached.Headers);

            return;
        }

        Exchange exchange = new(
            Method: method,
            Request: request,
            ProxyOrigin: proxyOrigin,
            CacheKey: cacheKey,
            ETagEntry: cacheKey is null ? null : this._cache.GetETagEntry(cacheKey)
        );

        using HttpRequestMessage upstreamRequest = BuildUpstreamRequest(context: context, exchange: exchange);

        await this.SendAsync(context: context, exchange: exchange, upstreamRequest: upstreamRequest);
    }

    private static string? BuildCacheKey(string method, ForwardRequest request, string proxyOrigin)
    {
        if (!ResponseCachePolicy.IsCacheable(method: method, graphQL: request.GraphQL))
        {
            return null;
        }

        string bodyHash = request.Json is { } json
            ? RequestBodyHash.Compute(json)
            : RequestBodyHash.Compute(request.Body.Span);

        return ResponseCacheKey.Build(
            method: method,
            url: request.Target.PathAndQuery,
            bodyHash: bodyHash,
            callerId: request.Credential.ProxyToken,
            proxyOrigin: proxyOrigin
        );
    }

    private static HttpRequestMessage BuildUpstreamRequest(HttpContext context, Exchange exchange)
    {
        ForwardRequest request = exchange.Request;
        Uri uri = new(
            uriString: Uri.UriSchemeHttps
                + Uri.SchemeDelimiter
                + GitHubUpstream.SelectHost(request.Target.Path)
                + request.Target.PathAndQuery,
            creationOptions: in SendExactly
        );

        HttpRequestMessage message = new(method: new HttpMethod(exchange.Method), requestUri: uri);

        if (request.HasBody)
        {
            message.Content = new ReadOnlyMemoryContent(request.Body);
        }

        ProxyHeaders.CopyRequestHeaders(source: context.Request.Headers, destination: message);

        message.Headers.TryAddWithoutValidation(
            name: HeaderNames.Authorization,
            value: request.Credential.UpstreamAuthorization
        );

        if (!message.Headers.Contains(HeaderNames.UserAgent))
        {
            message.Headers.TryAddWithoutValidation(name: HeaderNames.UserAgent, value: UpstreamHosts.USER_AGENT);
        }

        if (exchange.ETagEntry is not null)
        {
            message.Headers.TryAddWithoutValidation(name: HeaderNames.IfNoneMatch, value: exchange.ETagEntry.ETag);
        }

        return message;
    }

    private async Task SendAsync(HttpContext context, Exchange exchange, HttpRequestMessage upstreamRequest)
    {
        HttpResponseMessage upstreamResponse;

        try
        {
            upstreamResponse = await this._invoker.SendAsync(
                request: upstreamRequest,
                cancellationToken: context.RequestAborted
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            await this.WriteBadGatewayAsync(context: context, exception: exception);

            return;
        }

        // Owned from here on, so it is disposed however opening or relaying its body ends.
        using (upstreamResponse)
        {
            Stream upstreamBody;

            try
            {
                upstreamBody = await upstreamResponse.Content.ReadAsStreamAsync(context.RequestAborted);
            }
            catch (Exception exception) when (IsUpstreamFailure(exception))
            {
                await this.WriteBadGatewayAsync(context: context, exception: exception);

                return;
            }

            await using (upstreamBody)
            {
                Upstream upstream = new(
                    StatusCode: (int)upstreamResponse.StatusCode,
                    Headers: ProxyHeaders.Collect(upstreamResponse),
                    Body: upstreamBody,
                    ContentLength: upstreamResponse.Content.Headers.ContentLength,
                    Request: upstreamRequest
                );

                await this.WriteResponseAsync(context: context, exchange: exchange, upstream: upstream);
            }
        }
    }

    private Task WriteResponseAsync(HttpContext context, Exchange exchange, Upstream upstream)
    {
        if (upstream.StatusCode == StatusCodes.Status304NotModified && exchange.ETagEntry is not null)
        {
            // The 304's headers (an updated rate limit, for example) replace the stored ones; the stored ones were
            // rewritten when they were cached, so only the fresh ones need rewriting.
            return WriteBufferedAsync(
                context: context,
                response: exchange.ETagEntry.Response,
                headers: ProxyHeaders.Overlay(
                    original: exchange.ETagEntry.Response.Headers,
                    replacements: ProxyHeaders.Rewrite(headers: upstream.Headers, proxyOrigin: exchange.ProxyOrigin)
                )
            );
        }

        // A HEAD response never carries a body, so buffering one would replace GitHub's Content-Length with 0.
        return IsJsonResponse(upstream.Headers) && !HttpMethods.IsHead(exchange.Method)
            ? this.WriteJsonResponseAsync(context: context, exchange: exchange, upstream: upstream)
            : this.StreamResponseAsync(context: context, exchange: exchange, upstream: upstream);
    }

    private async Task WriteJsonResponseAsync(HttpContext context, Exchange exchange, Upstream upstream)
    {
        using MemoryStream buffered = new(this.InitialRewriteCapacity(upstream));
        byte[] chunk = ArrayPool<byte>.Shared.Rent(StreamBuffers.COPY_BUFFER_BYTES);

        try
        {
            int read;

            while ((read = await upstream.Body.ReadAsync(buffer: chunk, cancellationToken: context.RequestAborted)) > 0)
            {
                if (buffered.Length + read > this._limits.MaxRewriteBytes)
                {
                    await this.StreamOverflowAsync(
                        context: context,
                        exchange: exchange,
                        upstream: upstream,
                        alreadyRead: buffered.GetBuffer().AsMemory(start: 0, length: (int)buffered.Length),
                        lastChunk: chunk.AsMemory(start: 0, length: read)
                    );

                    return;
                }

                await buffered.WriteAsync(
                    buffer: chunk.AsMemory(start: 0, length: read),
                    cancellationToken: context.RequestAborted
                );
            }
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            await this.WriteBadGatewayAsync(context: context, exception: exception);

            return;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        await this.WriteRewrittenJsonAsync(
            context: context,
            exchange: exchange,
            upstream: upstream,
            rawBody: buffered.GetBuffer().AsMemory(start: 0, length: (int)buffered.Length)
        );
    }

    // A declared length that fits the rewrite limit sizes the buffer once; an absent or larger one (which overflows
    // to streaming anyway) leaves it to grow, so an upstream header can never make it allocate past the limit.
    private int InitialRewriteCapacity(Upstream upstream)
    {
        return upstream.ContentLength is { } length && length >= 0 && length <= this._limits.MaxRewriteBytes
            ? (int)length
            : 0;
    }

    private Task WriteRewrittenJsonAsync(
        HttpContext context,
        Exchange exchange,
        Upstream upstream,
        ReadOnlyMemory<byte> rawBody
    )
    {
        ReadOnlyMemory<byte> transformed = MetaResponseTransform.AppliesTo(
            method: exchange.Method,
            pathAndQuery: exchange.Request.Target.PathAndQuery
        )
            ? MetaResponseTransform.InjectInstalledVersion(rawBody)
            : rawBody;

        ReadOnlyMemory<byte> body = ApiUrlRewriter.RewriteJsonBody(
            body: transformed,
            proxyOrigin: exchange.ProxyOrigin,
            graphQL: exchange.Request.GraphQL
        );

        // Bodies too large to keep in memory are still rewritten and served, just not stored.
        string? cacheKey =
            IsSuccess(upstream.StatusCode) && rawBody.Length <= this._limits.MaxCacheBytes ? exchange.CacheKey : null;

        // A body nothing edited is still a slice of the read buffer, which can be up to twice its length; the cache
        // counts only the body's length, so what it keeps must be an exact copy.
        CachedResponse response = new(
            StatusCode: upstream.StatusCode,
            Headers: ProxyHeaders.Rewrite(headers: upstream.Headers, proxyOrigin: exchange.ProxyOrigin),
            Body: cacheKey is not null && body.Equals(rawBody) ? body.ToArray() : body
        );

        if (cacheKey is not null)
        {
            this._cache.Store(
                key: cacheKey,
                response: response,
                etag: ProxyHeaders.SingleValue(headers: upstream.Headers, name: ProxyHeaders.ETAG)
            );
        }

        this.ReportUpstream5xx(exchange: exchange, upstream: upstream, responseBody: rawBody.Span);

        return WriteBufferedAsync(context: context, response: response, headers: response.Headers);
    }

    // Too large to rewrite: what was buffered is sent as it is and the rest streamed, so the body (unlike the
    // headers) can still contain api.github.com URLs; the warning makes that bypass observable.
    private Task StreamOverflowAsync(
        HttpContext context,
        Exchange exchange,
        Upstream upstream,
        ReadOnlyMemory<byte> alreadyRead,
        ReadOnlyMemory<byte> lastChunk
    )
    {
        this._logger.RewriteSkipped(
            method: exchange.Method,
            path: exchange.Request.Target.Path,
            limit: this._limits.MaxRewriteBytes
        );

        ApplyRewrittenHeaders(context: context, exchange: exchange, upstream: upstream);

        return this.CopyAfterHeadersAsync(context: context, copy: async () =>
        {
            await context.Response.Body.WriteAsync(buffer: alreadyRead, cancellationToken: context.RequestAborted);
            await context.Response.Body.WriteAsync(buffer: lastChunk, cancellationToken: context.RequestAborted);
            await CopyAsync(
                source: upstream.Body,
                destination: context.Response.Body,
                capture: null,
                captureLimit: 0,
                cancellationToken: context.RequestAborted
            );
        });
    }

    private async Task StreamResponseAsync(HttpContext context, Exchange exchange, Upstream upstream)
    {
        ApplyRewrittenHeaders(context: context, exchange: exchange, upstream: upstream);

        // A bounded copy of a POST's 5xx body is kept for the diagnostic log; the client still gets all of it.
        await using MemoryStream? capture = IsReportable(exchange: exchange, statusCode: upstream.StatusCode)
            ? new MemoryStream()
            : null;

        bool completed = await this.CopyAfterHeadersAsync(context: context, copy: () =>
            CopyAsync(
                source: upstream.Body,
                destination: context.Response.Body,
                capture: capture,
                captureLimit: this._limits.MaxDiagnosticBytes,
                cancellationToken: context.RequestAborted
            )
        );

        if (completed && capture is not null)
        {
            this.ReportUpstream5xx(
                exchange: exchange,
                upstream: upstream,
                responseBody: capture.GetBuffer().AsSpan(start: 0, length: (int)capture.Length)
            );
        }
    }

    private static void ApplyRewrittenHeaders(HttpContext context, Exchange exchange, Upstream upstream)
    {
        ProxyHeaders.Apply(
            response: context.Response,
            statusCode: upstream.StatusCode,
            headers: ProxyHeaders.Rewrite(headers: upstream.Headers, proxyOrigin: exchange.ProxyOrigin)
        );
    }

    // Once the status line has gone the client cannot be told about a failure, so the connection is aborted
    // rather than leaving it with a truncated body that looks complete.
    private async Task<bool> CopyAfterHeadersAsync(HttpContext context, Func<Task> copy)
    {
        try
        {
            await copy();

            return true;
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            this._logger.UpstreamError(exception.Message);
            context.Abort();

            return false;
        }
    }

    private static async Task CopyAsync(
        Stream source,
        Stream destination,
        MemoryStream? capture,
        int captureLimit,
        CancellationToken cancellationToken
    )
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBuffers.COPY_BUFFER_BYTES);

        try
        {
            int read;

            while ((read = await source.ReadAsync(buffer: buffer, cancellationToken: cancellationToken)) > 0)
            {
                if (capture is not null && capture.Length < captureLimit)
                {
                    await capture.WriteAsync(
                        buffer: buffer.AsMemory(
                            start: 0,
                            length: Math.Min(val1: read, val2: captureLimit - (int)capture.Length)
                        ),
                        cancellationToken: cancellationToken
                    );
                }

                await destination.WriteAsync(
                    buffer: buffer.AsMemory(start: 0, length: read),
                    cancellationToken: cancellationToken
                );
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void ReportUpstream5xx(Exchange exchange, Upstream upstream, ReadOnlySpan<byte> responseBody)
    {
        if (!IsReportable(exchange: exchange, statusCode: upstream.StatusCode))
        {
            return;
        }

        ReadOnlySpan<byte> diagnosticBody =
            responseBody.Length > this._limits.MaxDiagnosticBytes
                ? responseBody[..this._limits.MaxDiagnosticBytes]
                : responseBody;

        this._logger.Upstream5xx(
            UpstreamDiagnostics.Describe(
                method: exchange.Method,
                path: exchange.Request.Target.PathAndQuery,
                requestHeaders: ProxyHeaders.Collect(upstream.Request),
                requestBody: this.DescribeRequestBody(exchange.Request),
                statusCode: upstream.StatusCode,
                responseHeaders: upstream.Headers,
                responseBody: diagnosticBody
            )
        );
    }

    // A JSON body is logged only up to MaxDiagnosticBytes, like the response, so one failing request cannot write
    // megabytes of caller data to the log; the marker records how much was cut.
    private string? DescribeRequestBody(ForwardRequest request)
    {
        ReadOnlySpan<byte> body = request.Body.Span;

        if (request.Json is null)
        {
            return body.IsEmpty ? null : $"<buffer: {body.Length} bytes>";
        }

        int limit = this._limits.MaxDiagnosticBytes;

        return body.Length > limit
            ? Encoding.UTF8.GetString(body[..limit]) + $"<truncated: {body.Length} bytes>"
            : Encoding.UTF8.GetString(body);
    }

    private Task WriteBadGatewayAsync(HttpContext context, Exception exception)
    {
        this._logger.UpstreamError(exception.Message);

        return JsonResponseWriter.WriteMessageAsync(
            context: context,
            statusCode: StatusCodes.Status502BadGateway,
            message: BadGateway
        );
    }

    private static async Task WriteBufferedAsync(
        HttpContext context,
        CachedResponse response,
        IReadOnlyDictionary<string, IReadOnlyList<string>> headers
    )
    {
        ProxyHeaders.Apply(response: context.Response, statusCode: response.StatusCode, headers: headers);
        context.Response.ContentLength = response.Body.Length;

        await context.Response.Body.WriteAsync(buffer: response.Body, cancellationToken: context.RequestAborted);
    }

    // A transport failure talking to GitHub, as opposed to a cancellation or a bug in the proxy.
    internal static bool IsUpstreamFailure(Exception exception)
    {
        return exception is HttpRequestException or IOException;
    }

    private static bool IsReportable(Exchange exchange, int statusCode)
    {
        return statusCode >= StatusCodes.Status500InternalServerError && HttpMethods.IsPost(exchange.Method);
    }

    private static bool IsSuccess(int statusCode)
    {
        return statusCode is >= StatusCodes.Status200OK and < StatusCodes.Status300MultipleChoices;
    }

    private static bool IsJsonResponse(IReadOnlyDictionary<string, IReadOnlyList<string>> headers)
    {
        string? contentType = ProxyHeaders.SingleValue(headers: headers, name: HeaderNames.ContentType);

        return contentType is not null
            && (
                contentType.Contains(value: MediaTypeNames.Application.Json, comparisonType: StringComparison.Ordinal)
                || contentType.Contains(value: "application/graphql", comparisonType: StringComparison.Ordinal)
            );
    }

    [DebuggerDisplay("{Method} {ProxyOrigin}")]
    private sealed record Exchange(
        string Method,
        ForwardRequest Request,
        string ProxyOrigin,
        string? CacheKey,
        ETagEntry? ETagEntry
    );

    [DebuggerDisplay("{StatusCode}")]
    private sealed record Upstream(
        int StatusCode,
        IReadOnlyDictionary<string, IReadOnlyList<string>> Headers,
        Stream Body,
        long? ContentLength,
        HttpRequestMessage Request
    );
}
