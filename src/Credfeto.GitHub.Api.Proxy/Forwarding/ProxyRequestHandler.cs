using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Json;
using Credfeto.GitHub.Api.Proxy.Models;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Every request runs the same pipeline as the Node server: normalise the target, answer the health check,
// read the body, authenticate, apply the REST and GraphQL blocklists and merge gates, then forward.
public sealed partial class ProxyRequestHandler
{
    private const string GRAPHQL_PATH = "/graphql";

    private const string HEALTH_PATH = "/health";

    private const string JSON_MEDIA_TYPE = "application/json";

    private const string QUERY_PROPERTY = "query";

    private const string BLOCKED_MESSAGE = "Operation blocked by proxy policy";

    private const int TIMEOUT_MILLISECONDS = 1000;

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
            await WriteJsonAsync(context: context, statusCode: StatusCodes.Status200OK, value: Healthy);

            return null;
        }

        ParsedBody? body = await this.ReadBodyAsync(context: context, target: target);

        if (body is null)
        {
            return null;
        }

        await this.AuthorizeAndForwardAsync(context: context, target: target, body: body);

        return body.Operation;
    }

    private async Task AuthorizeAndForwardAsync(HttpContext context, RequestTarget target, ParsedBody body)
    {
        ProxyAuthentication authentication = ProxyAuthenticator.Authenticate(
            authorizationHeader: context.Request.Headers.Authorization,
            credentials: this._credentials.Credentials
        );

        if (authentication.Credential is null)
        {
            await WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status401Unauthorized,
                message: authentication.Failure ?? string.Empty
            );

            return;
        }

        ReadOnlyMemory<byte>? allowedBody = await this.ApplyPolicyAsync(
            context: context,
            target: target,
            body: body,
            credential: authentication.Credential
        );

        if (allowedBody is not { } forwardedBody)
        {
            return;
        }

        await this._forwarder.ForwardAsync(
            context: context,
            request: new(
                Target: target,
                Credential: authentication.Credential,
                Body: forwardedBody,
                HasBody: body.HasBody,
                Json: body.Json,
                GraphQLQuery: body.GraphQLQuery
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

        return body.Json is { } json && IsGraphQLPost(method: method, path: target.Path)
            ? await this.ApplyGraphQLPolicyAsync(context: context, body: body, json: json, credential: credential)
            : body.Bytes;
    }

    private async ValueTask<ReadOnlyMemory<byte>?> ApplyGraphQLPolicyAsync(
        HttpContext context,
        ParsedBody body,
        JsonElement json,
        CredentialPair credential
    )
    {
        BlockResult blocklist = GraphQLBlocklist.Check(json);
        BlockResult result = blocklist.Blocked
            ? blocklist
            : await this.ApplyMergeGateAsync(
                decision: MergeGate.CheckGraphQL(json),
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
        byte[]? bytes = await ReadBytesAsync(
            context: context,
            limit: isJsonMediaType ? this._limits.MaxJsonRequestBytes : this._limits.MaxRawRequestBytes
        );

        if (bytes is null)
        {
            await WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status413PayloadTooLarge,
                message: "Request body too large"
            );

            return null;
        }

        bool isGraphQLPost = IsGraphQLPost(method: context.Request.Method, path: target.Path);

        // A GraphQL POST is parsed whatever its content type, so mislabelling the body cannot skip the GraphQL
        // blocklist and merge gate.
        bool parseAsJson = (isJsonMediaType || isGraphQLPost) && bytes.Length != 0;

        if (!parseAsJson)
        {
            return new(
                Bytes: bytes,
                HasBody: HasBody(context.Request),
                Json: null,
                GraphQLQuery: null,
                Operation: null
            );
        }

        JsonElement? json = ParseJson(bytes);

        if (json is not { } element)
        {
            await WriteMessageAsync(
                context: context,
                statusCode: StatusCodes.Status400BadRequest,
                message: "Bad request: invalid JSON body"
            );

            return null;
        }

        string? graphQLQuery = isGraphQLPost ? GetGraphQLQuery(element) : null;

        return new(
            Bytes: bytes,
            HasBody: true,
            Json: element,
            GraphQLQuery: graphQLQuery,
            Operation: DescribeOperation(graphQLQuery)
        );
    }

    private static async ValueTask<byte[]?> ReadBytesAsync(HttpContext context, int limit)
    {
        if (context.Request.ContentLength > limit)
        {
            return null;
        }

        try
        {
            using MemoryStream buffer = new();
            byte[] chunk = new byte[81920];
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

            return buffer.ToArray();
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            // Kestrel's own request body limit fired first.
            return null;
        }
    }

    private static JsonElement? ParseJson(byte[] bytes)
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

    private static string? GetGraphQLQuery(in JsonElement body)
    {
        return
            body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty(propertyName: QUERY_PROPERTY, out JsonElement query)
            && query.ValueKind == JsonValueKind.String
            ? query.GetString()
            : null;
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
            && StringComparer.OrdinalIgnoreCase.Equals(x: parsed.MediaType, y: JSON_MEDIA_TYPE);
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

    private static Task WriteMessageAsync(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;

        return context.Response.WriteAsJsonAsync(
            value: new MessageResponse(message),
            jsonTypeInfo: AppJsonContext.Default.MessageResponse,
            cancellationToken: context.RequestAborted
        );
    }

    private static Task WriteBlockedAsync(HttpContext context, string? reason, string? method, string? path)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;

        return context.Response.WriteAsJsonAsync(
            value: new BlockedResponse(Message: BLOCKED_MESSAGE, Reason: reason, Method: method, Path: path),
            jsonTypeInfo: AppJsonContext.Default.BlockedResponse,
            cancellationToken: context.RequestAborted
        );
    }

    private static Task WriteJsonAsync(HttpContext context, int statusCode, HealthResponse value)
    {
        context.Response.StatusCode = statusCode;

        return context.Response.WriteAsJsonAsync(
            value: value,
            jsonTypeInfo: AppJsonContext.Default.HealthResponse,
            cancellationToken: context.RequestAborted
        );
    }

    [GeneratedRegex(
        pattern: @"^\s*(?<type>query|mutation|subscription)\s*(?<name>\w+)?",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GraphQLOperation();

    [DebuggerDisplay("{Bytes.Length} bytes, Operation: {Operation}")]
    private sealed record ParsedBody(
        ReadOnlyMemory<byte> Bytes,
        bool HasBody,
        JsonElement? Json,
        string? GraphQLQuery,
        string? Operation
    );
}
