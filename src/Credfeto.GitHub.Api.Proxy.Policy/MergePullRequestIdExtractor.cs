using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using GraphQLParser.AST;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Reads the argument actually bound to mergePullRequest's input:, never a same-named variables.input
// the call may not reference: trusting that by name would let a caller merge one PR while the gate
// inspects a cleanly-mergeable decoy. The document is parsed rather than pattern-matched, so a comment,
// a string or an insignificant comma cannot make the gate read a different call from the one GitHub runs.
// Anything that cannot be resolved unambiguously fails closed.
internal static class MergePullRequestIdExtractor
{
    private const string MERGE_PULL_REQUEST_FIELD = "mergePullRequest";

    private const string INPUT_ARGUMENT = "input";

    private const string VARIABLES_PROPERTY = "variables";

    private const string PULL_REQUEST_ID_PROPERTY = "pullRequestId";

    public static string? Extract(in JsonElement body)
    {
        string? query = GraphQLBlocklist.GetQuery(body);

        if (query is null)
        {
            return null;
        }

        IReadOnlyList<GraphQLField>? fields = GraphQLMutationParser.ParseMutationRootFieldNodes(query);

        if (fields is null)
        {
            return null;
        }

        // The real field name, never the alias: `x: mergePullRequest(...)` still merges.
        GraphQLField? merge = SingleOrDefault(
            fields.Where(field => StringComparer.Ordinal.Equals(x: field.Name.StringValue, y: MERGE_PULL_REQUEST_FIELD))
        );

        GraphQLValue? input = SingleOrDefault(
            merge
                ?.Arguments?.Items.Where(argument =>
                    StringComparer.Ordinal.Equals(x: argument.Name.StringValue, y: INPUT_ARGUMENT)
                )
                .Select(argument => argument.Value)
                ?? []
        );

        return input switch
        {
            GraphQLVariable variable => ReadVariablePullRequestId(body: body, variableName: variable.Name.StringValue),
            GraphQLObjectValue inline => ReadInlinePullRequestId(inline),
            _ => null,
        };
    }

    private static string? ReadVariablePullRequestId(in JsonElement body, string variableName)
    {
        return
            body.TryGetProperty(propertyName: VARIABLES_PROPERTY, out JsonElement variables)
            && variables.ValueKind == JsonValueKind.Object
            && variables.TryGetProperty(propertyName: variableName, out JsonElement input)
            && input.ValueKind == JsonValueKind.Object
            && input.TryGetProperty(propertyName: PULL_REQUEST_ID_PROPERTY, out JsonElement pullRequestId)
            && pullRequestId.ValueKind == JsonValueKind.String
            ? pullRequestId.GetString()
            : null;
    }

    // Only a field directly inside the input object counts, never one nested in an inner object,
    // and a repeated field is ambiguous, so it fails closed.
    private static string? ReadInlinePullRequestId(GraphQLObjectValue input)
    {
        GraphQLValue? pullRequestId = SingleOrDefault(
            input
                .Fields?.Where(field =>
                    StringComparer.Ordinal.Equals(x: field.Name.StringValue, y: PULL_REQUEST_ID_PROPERTY)
                )
                .Select(field => field.Value)
                ?? []
        );

        return pullRequestId is GraphQLStringValue value ? value.Value.ToString() : null;
    }

    private static T? SingleOrDefault<T>(IEnumerable<T> candidates)
        where T : class
    {
        List<T> matches = [.. candidates.Take(2)];

        return matches.Count == 1 ? matches[0] : null;
    }
}
