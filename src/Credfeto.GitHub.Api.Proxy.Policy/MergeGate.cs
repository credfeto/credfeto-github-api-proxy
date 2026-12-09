using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// GitHub honours an admin PAT's merge even when required reviews or checks are unmet, and the proxy cannot
// see which repositories enforce admins, so it allows only the merge states a non-admin caller could merge
// (as gh's isImmediatelyMergeable does) and fails closed on everything else.
// Auto-merge mutations are not gated: they schedule a merge for once the pull request is mergeable.
public static partial class MergeGate
{
    private const string MERGE_PULL_REQUEST_MUTATION = "mergePullRequest";

    private const string OWNER_GROUP = "owner";

    private const string REPO_GROUP = "repo";

    private const string NUMBER_GROUP = "number";

    private const string UNKNOWN_MERGE_STATE = "unknown";

    private const string UNDETERMINED_PULL_REQUEST_REASON =
        "Could not determine target pull request for mergePullRequest mutation; failing closed";

    private const string REPOSITORY_ID_MERGE_REASON =
        "PR merge via /repositories/:repository_id cannot be checked for mergeStateStatus; use /repos/:owner/:repo/pulls/:pull_number/merge instead. Failing closed";

    private const string MERGE_STATE_BY_NUMBER_QUERY =
        "query($owner:String!,$repo:String!,$number:Int!){repository(owner:$owner,name:$repo){pullRequest(number:$number){mergeStateStatus}}}";

    private const string MERGE_STATE_BY_ID_QUERY = "query($id:ID!){node(id:$id){... on PullRequest{mergeStateStatus}}}";

    private const string MERGE_STATE_STATUS_PROPERTY = "mergeStateStatus";

    private static readonly IReadOnlyList<string> MergePullRequestMutation = [MERGE_PULL_REQUEST_MUTATION];

    private static readonly IReadOnlySet<string> AllowedMergeStates = new[]
    {
        "CLEAN",
        "HAS_HOOKS",
        "UNSTABLE",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static BlockResult CheckMergeState(string? mergeStateStatus)
    {
        return IsMergeStateAllowed(mergeStateStatus)
            ? BlockResult.Allowed
            : BlockResult.Block(NotMergeableReason(mergeStateStatus));
    }

    public static MergeGateDecision CheckRest(string method, string path)
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(x: method, y: HttpMethod.Put.Method))
        {
            return MergeGateDecision.NotGated;
        }

        Match match = RestMergePath().Match(path);

        if (!match.Success)
        {
            // The merge-state lookup needs the owner and name, which the numeric repository id alias does not give.
            return RepositoryIdMergePath().IsMatch(path)
                ? MergeGateDecision.Block(REPOSITORY_ID_MERGE_REASON)
                : MergeGateDecision.NotGated;
        }

        // GraphQL's Int is 32-bit, so a larger number can never name a pull request GitHub would merge.
        return int.TryParse(
            s: match.Groups[NUMBER_GROUP].ValueSpan,
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out int number
        )
            ? MergeGateDecision.LookUp(
                BuildRestLookup(
                    owner: match.Groups[OWNER_GROUP].Value,
                    repo: match.Groups[REPO_GROUP].Value,
                    number: number
                )
            )
            : MergeGateDecision.Block(NotMergeableReason(null));
    }

    public static MergeGateDecision CheckGraphQL(GraphQLRequest request)
    {
        if (!IsGraphQLMergePullRequestMutation(request))
        {
            return MergeGateDecision.NotGated;
        }

        string? pullRequestId = MergePullRequestIdExtractor.Extract(request);

        return pullRequestId is null
            ? MergeGateDecision.Block(UNDETERMINED_PULL_REQUEST_REASON)
            : MergeGateDecision.LookUp(BuildGraphQLLookup(pullRequestId));
    }

    public static string? ParseMergeStateStatus(string responseBody)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(responseBody);

            return ParseMergeStateStatus(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ParseMergeStateStatus(in JsonElement response)
    {
        JsonElement? data = GetObject(element: response, propertyName: "data");
        JsonElement? pullRequest = GetObject(
            element: GetObject(element: data, propertyName: "repository"),
            propertyName: "pullRequest"
        );
        JsonElement? status = GetNonNull(element: pullRequest, propertyName: MERGE_STATE_STATUS_PROPERTY)
            ?? GetNonNull(
                element: GetObject(element: data, propertyName: "node"),
                propertyName: MERGE_STATE_STATUS_PROPERTY
            );

        return status?.ValueKind == JsonValueKind.String ? status.Value.GetString() : null;
    }

    private static bool IsMergeStateAllowed(string? mergeStateStatus)
    {
        return mergeStateStatus is not null && AllowedMergeStates.Contains(mergeStateStatus);
    }

    private static bool IsGraphQLMergePullRequestMutation(GraphQLRequest request)
    {
        return GraphQLBlocklist
            .ExtractMutationNames(request: request, candidateNames: MergePullRequestMutation)
            .Contains(value: MERGE_PULL_REQUEST_MUTATION, comparer: StringComparer.Ordinal);
    }

    private static string NotMergeableReason(string? mergeStateStatus)
    {
        return $"PR merge is not cleanly mergeable (mergeStateStatus: {mergeStateStatus ?? UNKNOWN_MERGE_STATE}); admin-bypass merges are blocked";
    }

    private static JsonElement? GetObject(JsonElement? element, string propertyName)
    {
        return GetNonNull(element: element, propertyName: propertyName) is { ValueKind: JsonValueKind.Object } value
            ? value
            : null;
    }

    private static JsonElement? GetNonNull(JsonElement? element, string propertyName)
    {
        return
            element is { ValueKind: JsonValueKind.Object } container
            && container.TryGetProperty(propertyName: propertyName, out JsonElement value)
            && value.ValueKind != JsonValueKind.Null
            ? value
            : null;
    }

    private static string BuildRestLookup(string owner, string repo, int number)
    {
        return BuildLookup(
            query: MERGE_STATE_BY_NUMBER_QUERY,
            variables: "\""
                + OWNER_GROUP
                + "\":"
                + JsonString(owner)
                + ",\""
                + REPO_GROUP
                + "\":"
                + JsonString(repo)
                + ",\""
                + NUMBER_GROUP
                + "\":"
                + number.ToString(CultureInfo.InvariantCulture)
        );
    }

    private static string BuildGraphQLLookup(string pullRequestId)
    {
        return BuildLookup(query: MERGE_STATE_BY_ID_QUERY, variables: "\"id\":" + JsonString(pullRequestId));
    }

    private static string BuildLookup(string query, string variables)
    {
        return "{\"query\":" + JsonString(query) + ",\"variables\":{" + variables + "}}";
    }

    private static string JsonString(string value)
    {
        return "\"" + JsonEncodedText.Encode(value).Value + "\"";
    }

    // \z rather than $ because .NET's $ also matches before a trailing newline. A trailing slash or a
    // query string still names the merge endpoint, so both are gated rather than forwarded unchecked.
    [GeneratedRegex(
        pattern: @"^/repos/(?<owner>[^/]+)/(?<repo>[^/]+)/pulls/(?<number>[0-9]+)/merge/?(?:\?|\z)",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex RestMergePath();

    [GeneratedRegex(
        pattern: @"^/repositories/[^/]+/pulls/[^/]+/merge/?(?:\?|\z)",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex RepositoryIdMergePath();
}
