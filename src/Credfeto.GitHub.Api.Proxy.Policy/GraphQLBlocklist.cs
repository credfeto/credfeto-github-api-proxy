using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static partial class GraphQLBlocklist
{
    private const string BATCHED_REQUEST_REASON =
        "Batched/array GraphQL request bodies are not supported by this proxy";

    private const string QUERY_PROPERTY = "query";

    private const int TIMEOUT_MILLISECONDS = 1000;

    private static readonly IReadOnlyList<GraphQLBlockRule> Rules =
    [
        GitObjectRule("createCommitOnBranch"),
        GitObjectRule("createRef"),
        GitObjectRule("updateRef"),
        GitObjectRule("deleteRef"),
        new(
            MutationName: "mergeBranch",
            Reason: "GraphQL mutation 'mergeBranch' merges a branch directly without going through a pull request"
        ),
        new(
            MutationName: "updatePullRequestBranch",
            Reason: "GraphQL mutation 'updatePullRequestBranch' merges or rebases the base branch into a pull request branch (pushes commits)"
        ),
    ];

    private static readonly IReadOnlyList<string> BlockedMutationNames = [.. Rules.Select(rule => rule.MutationName)];

    public static BlockResult Check(in JsonElement body)
    {
        // GitHub does not document batched GraphQL requests, and an array has no single query to inspect,
        // so letting one through would mean letting its mutations through unchecked.
        if (body.ValueKind == JsonValueKind.Array)
        {
            return BlockResult.Block(BATCHED_REQUEST_REASON);
        }

        IReadOnlyList<string> names = ExtractMutations(body);
        GraphQLBlockRule? rule = Rules.FirstOrDefault(candidate =>
            names.Contains(value: candidate.MutationName, comparer: StringComparer.Ordinal)
        );

        return rule is null ? BlockResult.Allowed : BlockResult.Block(rule.Reason);
    }

    public static IReadOnlyList<string> ExtractMutations(in JsonElement body)
    {
        return ExtractMutationNames(body: body, candidateNames: BlockedMutationNames);
    }

    public static IReadOnlyList<string> ExtractMutationNames(in JsonElement body, IEnumerable<string> candidateNames)
    {
        string? query = GetQuery(body);

        if (query is null || !MutationKeyword().IsMatch(query))
        {
            return [];
        }

        IReadOnlyList<string> candidates = [.. candidateNames.Distinct(StringComparer.Ordinal)];
        IReadOnlySet<string>? rootFields = GraphQLMutationParser.ParseMutationRootFields(query);

        // GitHub's parser may still accept a document this one rejects, so an unparseable document
        // fails closed on any candidate name appearing anywhere in it.
        return rootFields is null
            ?
            [
                .. candidates.Where(candidate =>
                    query.Contains(value: candidate, comparisonType: StringComparison.Ordinal)
                ),
            ]
            : [.. candidates.Where(rootFields.Contains)];
    }

    internal static string? GetQuery(in JsonElement body)
    {
        return
            body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty(propertyName: QUERY_PROPERTY, out JsonElement query)
            && query.ValueKind == JsonValueKind.String
            ? query.GetString()
            : null;
    }

    private static GraphQLBlockRule GitObjectRule(string mutationName)
    {
        return new(
            MutationName: mutationName,
            Reason: $"GraphQL mutation '{mutationName}' creates or manipulates git objects"
        );
    }

    // ECMAScript semantics so \b uses ASCII word characters, as the JavaScript original did.
    [GeneratedRegex(
        pattern: @"\bmutation\b",
        options: RegexOptions.ECMAScript,
        matchTimeoutMilliseconds: TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MutationKeyword();
}
