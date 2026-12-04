using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;
using Credfeto.GitHub.Api.Proxy.Json;
using Credfeto.GitHub.Api.Proxy.Models;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Every request runs the same pipeline as the Node server, except that the caller is authenticated before the
// body is read: normalise the target, answer the health check, authenticate, read the body, apply the REST and
// GraphQL blocklists and merge gates, then forward.
public sealed partial class ProxyRequestHandler
{
    private const string GRAPHQL_PATH = "/graphql";

    private const string HEALTH_PATH = "/health";

    private const string BLOCKED_MESSAGE = "Operation blocked by proxy policy";

    private static readonly HealthResponse Healthy = new("ok");

    private readonly CredentialStore _credentials;
    private readonly GitHubForwarder _forwarder;
    private readonly ForwardingLimits _limits;
    private readonly ILogger<ProxyRequestHandler> _logger;
    private readonly MergeStateLookup _mergeStateLookup;

    public ProxyRequestHandler(
        CredentialStore credentials,
        MergeStateLookup mergeStateLookup,
        GitHubForwarder forwarder,
        ForwardingLimits limits,
        ILogger<ProxyRequestHandler> logger
    )
    {
        this._credentials = credentials;
        this._mergeStateLookup = mergeStateLookup;
        this._forwarder = forwarder;
        this._limits = limits;
        this._logger = logger;
    }

    public async Task HandleAsync(HttpContext context)
    {
        string rawTarget = GetRawTarget(context);
        RequestTarget target = RequestTargetNormalizer.Normalize(rawTarget);
        string? operation = null;

        try
        {
            operation = await this.ProcessAsync(context: context, target: target);
        }
        finally
        {
            this.LogCompleted(context: context, url: target.PathAndQuery, operation: operation);
        }
    }

    private async Task<string?> ProcessAsync(HttpContext context, RequestTarget target)
    {
        if (IsHealthCheck(method: context.Request.Method, path: target.Path))
        {
            await JsonResponseWriter.WriteAsync(
                context: context,
                statusCode: StatusCodes.Status200OK,
                value: Healthy,
                jsonTypeInfo: AppJsonContext.Default.HealthResponse
            );

            return null;
        }

        // Authenticated before the body is read, so an unauthenticated caller cannot make the proxy buffer or
        // parse a request body.
        ProxyAuthentication authentication = ProxyAuthenticator.Authenticate(
            authorizationHeader: context.Request.Headers.Authorization,
            credentials: this._credentials.Credentials
        );

        if (authentication.Credential is not { } credential)
        {
            await JsonResponseWriter.WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status401Unauthorized,
                message: new(authentication.Failure ?? string.Empty)
            );

            return null;
        }

        ParsedBody? body = await this.ReadBodyAsync(context: context, target: target);

        if (body is null)
        {
            return null;
        }

        await this.ForwardIfAllowedAsync(context: context, target: target, body: body, credential: credential);

        return body.Operation;
    }

    private async Task ForwardIfAllowedAsync(
        HttpContext context,
        RequestTarget target,
        ParsedBody body,
        CredentialPair credential
    )
    {
        ReadOnlyMemory<byte>? allowedBody = await this.ApplyPolicyAsync(
            context: context,
            target: target,
            body: body,
            credential: credential
        );

        if (allowedBody is not { } forwardedBody)
        {
            return;
        }

        await this._forwarder.ForwardAsync(
            context: context,
            request: new(
                Target: target,
                Credential: credential,
                Body: forwardedBody,
                HasBody: body.HasBody,
                Json: body.Json,
                GraphQL: body.GraphQL
            )
        );
    }

    // Returns the body to forward, or null when the request was blocked and a 403 has already been written.
    private async ValueTask<ReadOnlyMemory<byte>?> ApplyPolicyAsync(
        HttpContext context,
        RequestTarget target,
        ParsedBody body,
        CredentialPair credential
    )
    {
        string method = context.Request.Method;

        BlockResult restBlock = RestBlocklist.Check(method: method, pathAndQuery: target.PathAndQuery);

        if (restBlock.Blocked)
        {
            await WriteBlockedAsync(context: context, reason: restBlock.Reason, method: method, path: target.Path);

            return null;
        }

        BlockResult restMerge = await this.ApplyMergeGateAsync(
            decision: MergeGate.CheckRest(method: method, path: target.PathAndQuery),
            credential: credential,
            cancellationToken: context.RequestAborted
        );

        if (restMerge.Blocked)
        {
            await WriteBlockedAsync(context: context, reason: restMerge.Reason, method: null, path: null);

            return null;
        }

        // ReadBodyAsync parses every GraphQL POST body, so GraphQL is set exactly when this is a GraphQL POST
        // with a body.
        return body.GraphQL is { } graphQL
            ? await this.ApplyGraphQLPolicyAsync(context: context, body: body, graphQL: graphQL, credential: credential)
            : body.Bytes;
    }

    private async ValueTask<ReadOnlyMemory<byte>?> ApplyGraphQLPolicyAsync(
        HttpContext context,
        ParsedBody body,
        GraphQLRequest graphQL,
        CredentialPair credential
    )
    {
        BlockResult blocklist = GraphQLBlocklist.Check(graphQL);
        BlockResult result = blocklist.Blocked
            ? blocklist
            : await this.ApplyMergeGateAsync(
                decision: MergeGate.CheckGraphQL(graphQL),
                credential: credential,
                cancellationToken: context.RequestAborted
            );

        if (result.Blocked)
        {
            await WriteBlockedAsync(context: context, reason: result.Reason, method: null, path: null);

            return null;
        }

        // Applied after the blocklist so a blocked mutation is never transformed.
        return CreatePullRequestTransform.FillHeadRepositoryId(body.Bytes);
    }

    private async ValueTask<BlockResult> ApplyMergeGateAsync(
        MergeGateDecision decision,
        CredentialPair credential,
        CancellationToken cancellationToken
    )
    {
        return decision.Action switch
        {
            MergeGateAction.Block => BlockResult.Block(decision.Reason ?? string.Empty),
            MergeGateAction.LookUpMergeState => MergeGate.CheckMergeState(
                await this._mergeStateLookup.LookUpAsync(
                    lookupRequestBody: decision.LookupRequestBody ?? string.Empty,
                    upstreamAuthorization: credential.UpstreamAuthorization,
                    cancellationToken: cancellationToken
                )
            ),
            _ => BlockResult.Allowed,
        };
    }

    // Returns null when the body was rejected and an error response has already been written.
    private async ValueTask<ParsedBody?> ReadBodyAsync(HttpContext context, RequestTarget target)
    {
        bool isJsonMediaType = IsJsonMediaType(context.Request.ContentType);
        ReadOnlyMemory<byte>? read = await ReadBytesAsync(
            context: context,
            limit: isJsonMediaType ? this._limits.MaxJsonRequestBytes : this._limits.MaxRawRequestBytes
        );

        if (read is not { } bytes)
        {
            await JsonResponseWriter.WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status413PayloadTooLarge,
                message: new("Request body too large")
            );

            return null;
        }

        bool isGraphQLPost = IsGraphQLPost(method: context.Request.Method, path: target.Path);

        // A GraphQL POST is parsed whatever its content type, so mislabelling the body cannot skip the GraphQL
        // blocklist and merge gate.
        bool parseAsJson = (isJsonMediaType || isGraphQLPost) && bytes.Length != 0;

        if (!parseAsJson)
        {
            return new(Bytes: bytes, HasBody: HasBody(context.Request), Json: null, GraphQL: null);
        }

        JsonElement? json = ParseJson(bytes);

        if (json is not { } element)
        {
            await JsonResponseWriter.WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status400BadRequest,
                message: new("Bad request: invalid JSON body")
            );

            return null;
        }

        return new(
            Bytes: bytes,
            HasBody: true,
            Json: element,
            // Parsed once here and shared by the blocklist, the merge gate, the cache policy and the admin-merge mask.
            GraphQL: isGraphQLPost ? GraphQLRequest.Parse(element) : null
        );
    }

    // Returns the stream's own buffer rather than a copy of it; a declared Content-Length sizes it up front.
    private static async ValueTask<ReadOnlyMemory<byte>?> ReadBytesAsync(HttpContext context, int limit)
    {
        long? contentLength = context.Request.ContentLength;

        if (contentLength > limit)
        {
            return null;
        }

        if (CannotHaveBody(context))
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        byte[] chunk = ArrayPool<byte>.Shared.Rent(StreamBuffers.COPY_BUFFER_BYTES);

        try
        {
            using MemoryStream buffer = new(capacity: (int)(contentLength ?? 0));
            int read;

            while (
                (read = await context.Request.Body.ReadAsync(buffer: chunk, cancellationToken: context.RequestAborted))
                > 0
            )
            {
                if (buffer.Length + read > limit)
                {
                    return null;
                }

                await buffer.WriteAsync(
                    buffer: chunk.AsMemory(start: 0, length: read),
                    cancellationToken: context.RequestAborted
                );
            }

            return new ReadOnlyMemory<byte>(array: buffer.GetBuffer(), start: 0, length: (int)buffer.Length);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            // Kestrel's own request body limit fired first.
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    // A declared empty body, or one the server knows cannot follow (no Content-Length or chunked
    // Transfer-Encoding on HTTP/1.1, END_STREAM on the HTTP/2 headers), needs no read buffer at all.
    private static bool CannotHaveBody(HttpContext context)
    {
        return context.Request.ContentLength == 0
            || context.Features.Get<IHttpRequestBodyDetectionFeature>() is { CanHaveBody: false };
    }

    private static JsonElement? ParseJson(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            JsonElement root = document.RootElement;

            // Like express.json's strict mode, only an object or array is a valid request body.
            return root.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? root.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? DescribeOperation(string? graphQLQuery)
    {
        if (graphQLQuery is null)
        {
            return null;
        }

        Match match = GraphQLOperation().Match(graphQLQuery);

        if (!match.Success)
        {
            return null;
        }

        Group name = match.Groups["name"];

        return name.Success ? match.Groups["type"].Value + ":" + name.Value : match.Groups["type"].Value;
    }

    private void LogCompleted(HttpContext context, string url, string? operation)
    {
        if (operation is null)
        {
            this._logger.RequestCompleted(
                method: context.Request.Method,
                url: url,
                statusCode: context.Response.StatusCode
            );
        }
        else
        {
            this._logger.GraphQLRequestCompleted(
                method: context.Request.Method,
                url: url,
                operation: operation,
                statusCode: context.Response.StatusCode
            );
        }
    }

    // Kestrel has already decoded and collapsed Request.Path, so the request line as sent is normalised here
    // instead, matching what GitHub would make of it; an absolute-form target falls back to the parsed path.
    private static string GetRawTarget(HttpContext context)
    {
        string? rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;

        return rawTarget is ['/', ..] ? rawTarget : context.Request.GetEncodedPathAndQuery();
    }

    private static bool HasBody(HttpRequest request)
    {
        return request.ContentLength is not null || request.Headers.TransferEncoding.Count != 0;
    }

    private static bool IsJsonMediaType(string? contentType)
    {
        return MediaTypeHeaderValue.TryParse(input: contentType, out MediaTypeHeaderValue? parsed)
            && StringComparer.OrdinalIgnoreCase.Equals(x: parsed.MediaType, y: MediaTypeNames.Application.Json);
    }

    // Express routes ignore case and a trailing slash, and GitHub may too, so neither can skip the checks.
    private static bool IsGraphQLPost(string method, string path)
    {
        return HttpMethods.IsPost(method) && IsPath(path: path, expected: GRAPHQL_PATH);
    }

    private static bool IsHealthCheck(string method, string path)
    {
        return (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) && IsPath(path: path, expected: HEALTH_PATH);
    }

    private static bool IsPath(string path, string expected)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: path, y: expected)
            || StringComparer.OrdinalIgnoreCase.Equals(x: path, y: expected + "/");
    }

    private static Task WriteBlockedAsync(HttpContext context, string? reason, string? method, string? path)
    {
        return JsonResponseWriter.WriteAsync(
            context: context,
            statusCode: StatusCodes.Status403Forbidden,
            value: new BlockedResponse(Message: BLOCKED_MESSAGE, Reason: reason, Method: method, Path: path),
            jsonTypeInfo: AppJsonContext.Default.BlockedResponse
        );
    }

    [GeneratedRegex(
        pattern: @"^\s*(?<type>query|mutation|subscription)\s*(?<name>\w+)?",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GraphQLOperation();

    [DebuggerDisplay("{Bytes.Length} bytes, Operation: {Operation}")]
    private sealed record ParsedBody(
        ReadOnlyMemory<byte> Bytes,
        bool HasBody,
        JsonElement? Json,
        GraphQLRequest? GraphQL
    )
    {
        public string? Operation => DescribeOperation(this.GraphQL?.Query);
    }
}
