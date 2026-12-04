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

    private static readonly IReadOnlyList<GraphQLBlockRule> Rules =
    [
        GitObjectRule("createCommitOnBranch"),
        GitObjectRule("createRef"),
        GitObjectRule("createLinkedBranch"),
        // Before updateRef: an unparseable document is matched by substring, and should name the batch mutation.
        GitObjectRule("updateRefs"),
        GitObjectRule("updateRef"),
        GitObjectRule("deleteRef"),
        GitObjectRule("revertPullRequest"),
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

    public static BlockResult Check(GraphQLRequest request)
    {
        // GitHub does not document batched GraphQL requests, and an array has no single query to inspect,
        // so letting one through would mean letting its mutations through unchecked.
        if (request.Body.ValueKind == JsonValueKind.Array)
        {
            return BlockResult.Block(BATCHED_REQUEST_REASON);
        }

        IReadOnlyList<string> names = ExtractMutations(request);
        GraphQLBlockRule? rule = Rules.FirstOrDefault(candidate =>
            names.Contains(value: candidate.MutationName, comparer: StringComparer.Ordinal)
        );

        return rule is null ? BlockResult.Allowed : BlockResult.Block(rule.Reason);
    }

    public static IReadOnlyList<string> ExtractMutations(GraphQLRequest request)
    {
        return ExtractMutationNames(request: request, candidateNames: BlockedMutationNames);
    }

    public static IReadOnlyList<string> ExtractMutationNames(GraphQLRequest request, IEnumerable<string> candidateNames)
    {
        string? query = request.Query;

        if (query is null || !MutationKeyword().IsMatch(query))
        {
            return [];
        }

        IReadOnlyList<string> candidates = [.. candidateNames.Distinct(StringComparer.Ordinal)];

        // GitHub's parser may still accept a document this one rejects, so an unparseable document
        // fails closed on any candidate name appearing anywhere in it.
        if (request.MutationRootFields is not { } rootFields)
        {
            return
            [
                .. candidates.Where(candidate =>
                    query.Contains(value: candidate, comparisonType: StringComparison.Ordinal)
                ),
            ];
        }

        // The real field name, never the alias: `x: updateRef(...)` still runs updateRef.
        HashSet<string> rootFieldNames =
        [
            with(StringComparer.Ordinal),
            .. rootFields.Select(field => field.Name.StringValue),
        ];

        return [.. candidates.Where(rootFieldNames.Contains)];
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
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MutationKeyword();
}
