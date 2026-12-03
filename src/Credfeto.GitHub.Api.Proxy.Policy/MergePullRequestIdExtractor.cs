using System;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Reads the argument actually bound to mergePullRequest's input:, never a same-named variables.input
// the call may not reference: trusting that by name would let a caller merge one PR while the gate
// inspects a cleanly-mergeable decoy. Anything that cannot be resolved unambiguously fails closed.
internal static partial class MergePullRequestIdExtractor
{
    private const string VARIABLES_PROPERTY = "variables";

    private const string PULL_REQUEST_ID_PROPERTY = "pullRequestId";

    private const string ARGUMENT_GROUP = "argument";

    private const string VALUE_GROUP = "value";

    private const string BLOCK_STRING_DELIMITER = "\"\"\"";

    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    // The JavaScript original's \s also matches the byte order mark, which .NET's does not.
    private const string WHITESPACE = @"[\s﻿]*";

    public static string? Extract(in JsonElement body)
    {
        string? query = GraphQLBlocklist.GetQuery(body);

        if (query is null || MergePullRequestCall().Count(query) != 1)
        {
            return null;
        }

        Match argument = MergePullRequestArgumentStart().Match(query);

        if (!argument.Success)
        {
            return null;
        }

        string value = argument.Groups[ARGUMENT_GROUP].Value;

        return value[0] == '$'
            ? ReadVariablePullRequestId(body: body, variableName: value[1..])
            : ReadInlinePullRequestId(query: query, openIndex: argument.Index + argument.Length - 1);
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

    private static string? ReadInlinePullRequestId(string query, int openIndex)
    {
        int? closeIndex = FindMatchingBrace(query: query, openIndex: openIndex);

        return closeIndex is null
            ? null
            : ReadTopLevelPullRequestId(query: query, start: openIndex + 1, end: closeIndex.Value - 1);
    }

    // Comments and strings are lexically opaque to GraphQL, but a plain regex has no concept of either,
    // so a } or a decoy field inside one could truncate or impersonate syntax GitHub's parser reads differently.
    private static int? SkipNoise(string query, int index)
    {
        if (query[index] == '#')
        {
            int newline = query.AsSpan(index).IndexOf('\n');

            return newline == -1 ? query.Length : index + newline + 1;
        }

        if (query.AsSpan(index).StartsWith(value: BLOCK_STRING_DELIMITER, comparisonType: StringComparison.Ordinal))
        {
            int end = query.IndexOf(
                value: BLOCK_STRING_DELIMITER,
                startIndex: index + BLOCK_STRING_DELIMITER.Length,
                comparisonType: StringComparison.Ordinal
            );

            return end == -1 ? query.Length : end + BLOCK_STRING_DELIMITER.Length;
        }

        return query[index] == '"' ? SkipString(query: query, index: index) : null;
    }

    private static int SkipString(string query, int index)
    {
        int position = index + 1;

        while (position < query.Length && query[position] != '"')
        {
            position += query[position] == '\\' ? 2 : 1;
        }

        return Math.Min(val1: position + 1, val2: query.Length);
    }

    private static int? FindMatchingBrace(string query, int openIndex)
    {
        int depth = 0;
        int index = openIndex;

        while (index < query.Length)
        {
            int? skip = SkipNoise(query: query, index: index);

            if (skip is not null)
            {
                index = skip.Value;

                continue;
            }

            depth += BraceDelta(query[index]);

            if (depth == 0)
            {
                return index + 1;
            }

            ++index;
        }

        return null;
    }

    // Only a field directly inside the input object counts, never one nested in an inner object,
    // where a decoy is not the input GitHub's parser reads.
    private static string? ReadTopLevelPullRequestId(string query, int start, int end)
    {
        int depth = 0;
        int index = start;

        while (index < end)
        {
            int? skip = SkipNoise(query: query, index: index);

            if (skip is not null)
            {
                index = skip.Value;

                continue;
            }

            int delta = BraceDelta(query[index]);

            if (delta == 0 && depth == 0)
            {
                Match field = PullRequestIdField().Match(input: query, beginning: index, length: end - index);

                if (field.Success)
                {
                    return field.Groups[VALUE_GROUP].Value;
                }
            }

            depth += delta;
            ++index;
        }

        return null;
    }

    private static int BraceDelta(char character)
    {
        return character switch
        {
            '{' => 1,
            '}' => -1,
            _ => 0,
        };
    }

    [GeneratedRegex(
        pattern: "mergePullRequest" + WHITESPACE + @"\(",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MergePullRequestCall();

    [GeneratedRegex(
        pattern: "mergePullRequest"
            + WHITESPACE
            + @"\("
            + WHITESPACE
            + "input"
            + WHITESPACE
            + ":"
            + WHITESPACE
            + @"(?<argument>\$[A-Za-z_][A-Za-z0-9_]*|\{)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MergePullRequestArgumentStart();

    // With Match(input, beginning, length) the ^ anchors at beginning and the match cannot run past
    // the end of the input object, as with the JavaScript original's slice.
    [GeneratedRegex(
        pattern: "^pullRequestId" + WHITESPACE + ":" + WHITESPACE + "\"(?<value>[^\"]*)\"",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex PullRequestIdField();
}
