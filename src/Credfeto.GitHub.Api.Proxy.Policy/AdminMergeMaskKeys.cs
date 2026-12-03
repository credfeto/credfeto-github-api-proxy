using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// viewerCanMergeAsAdmin tells a client it could bypass branch protection, so a true value is always reported as
// false. Aliasing renames the response key (`x: viewerCanMergeAsAdmin` answers under "x"), so every alias the
// query gives the field is masked as well as the field's own name.
internal static partial class AdminMergeMaskKeys
{
    public const string FIELD_NAME = "viewerCanMergeAsAdmin";

    private const string ALIAS_GROUP = "alias";

    public static readonly IReadOnlySet<string> FieldNameOnly = new[] { FIELD_NAME }.ToFrozenSet(
        StringComparer.Ordinal
    );

    public static IReadOnlySet<string> ForQuery(string? graphQLQuery)
    {
        // An alias can only be found next to the field's own name, so without it there is nothing to search for.
        if (graphQLQuery?.Contains(value: FIELD_NAME, comparisonType: StringComparison.Ordinal) != true)
        {
            return FieldNameOnly;
        }

        HashSet<string> keys = [with(StringComparer.Ordinal), FIELD_NAME];

        foreach (Match match in AliasedField().Matches(graphQLQuery))
        {
            keys.Add(match.Groups[ALIAS_GROUP].Value);
        }

        return keys;
    }

    // Allows any GraphQL ignored token (whitespace, line terminators, commas, the byte order mark and #-comments)
    // around the colon, so none of them can hide an alias. Matching the raw text rather than stripping comments
    // first means a '#' inside a string literal cannot swallow a real alias later on the same line, and checking
    // the rest in a lookahead means a match only ever consumes the alias name, so a false match starting inside a
    // string cannot run over a real alias. Matching inside a string or comment only adds a harmless extra key.
    // The atomic groups keep each attempt linear, but a crafted query can still be slow enough overall to hit the
    // timeout: the RegexMatchTimeoutException is deliberately left to propagate so the response is never sent
    // with an alias unmasked.
    [GeneratedRegex(
        pattern: @"(?<![A-Za-z0-9_])(?<alias>[A-Za-z0-9_]+)(?=(?>(?:[\s,﻿]|#[^\n\r]*)*):(?>(?:[\s,﻿]|#[^\n\r]*)*)viewerCanMergeAsAdmin(?![A-Za-z0-9_]))",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex AliasedField();
}
