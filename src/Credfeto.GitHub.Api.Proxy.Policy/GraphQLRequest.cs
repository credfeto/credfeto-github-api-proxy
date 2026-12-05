using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using GraphQLParser.AST;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// A GraphQL request body, with its query parsed once so every policy step works from the same document.
[DebuggerDisplay("Query={Query}")]
public sealed class GraphQLRequest
{
    private const string QUERY_PROPERTY = "query";

    private GraphQLRequest(in JsonElement body, string? query, GraphQLDocument? document)
    {
        this.Body = body;
        this.Query = query;
        this.Document = document;
    }

    public JsonElement Body { get; }

    public string? Query { get; }

    // Null when there is no query or it does not parse, so each step applies its own substring fallback.
    internal GraphQLDocument? Document { get; }

    // Null exactly when Document is null. Collected on first use, so a request no mutation check reads never pays for it.
    internal IReadOnlyList<GraphQLField>? MutationRootFields
    {
        get => this.Document is null ? null : field ??= GraphQLMutationParser.CollectMutationRootFields(this.Document);
    }

    public static GraphQLRequest Parse(in JsonElement body)
    {
        string? query = GetQuery(body);

        return new(body: body, query: query, document: query is null ? null : GraphQLMutationParser.TryParse(query));
    }

    private static string? GetQuery(in JsonElement body)
    {
        return
            body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty(propertyName: QUERY_PROPERTY, out JsonElement query)
            && query.ValueKind == JsonValueKind.String
            ? query.GetString()
            : null;
    }
}
