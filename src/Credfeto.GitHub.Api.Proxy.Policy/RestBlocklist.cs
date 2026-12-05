using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Patterns use \z rather than $ because .NET's $ also matches before a trailing newline,
// whereas the JavaScript originals only match at the very end of the input.
public static partial class RestBlocklist
{
    private const RegexOptions OPTIONS =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    private static readonly IReadOnlyList<RestBlockRule> Rules =
    [
        new(
            Methods: [HttpMethod.Post.Method],
            Pattern: GitBlobs(),
            Reason: "Creating git blobs is a commit-building operation"
        ),
        new(
            Methods: [HttpMethod.Post.Method],
            Pattern: GitTrees(),
            Reason: "Creating git trees is a commit-building operation"
        ),
        new(
            Methods: [HttpMethod.Post.Method],
            Pattern: GitCommits(),
            Reason: "Creating git commits is a direct commit operation"
        ),
        new(
            Methods: [HttpMethod.Post.Method, HttpMethod.Patch.Method, HttpMethod.Delete.Method],
            Pattern: GitRefs(),
            Reason: "Mutating git refs advances or deletes branches/tags"
        ),
        new(
            Methods: [HttpMethod.Put.Method],
            Pattern: Contents(),
            Reason: "PUT /contents creates or updates a file (commits to the repo)"
        ),
        new(
            Methods: [HttpMethod.Delete.Method],
            Pattern: Contents(),
            Reason: "DELETE /contents deletes a file (commits to the repo)"
        ),
        new(
            Methods: [HttpMethod.Post.Method],
            Pattern: GitReceivePack(),
            Reason: "git-receive-pack is the server side of git push"
        ),
        new(
            Methods: [HttpMethod.Get.Method],
            Pattern: ReceivePackAdvertisement(),
            Reason: "info/refs?service=git-receive-pack is the advertisement phase of git push"
        ),
        new(
            Methods: [HttpMethod.Post.Method],
            Pattern: Merges(),
            Reason: "POST /merges merges a branch directly without going through a pull request"
        ),
        new(
            Methods: [HttpMethod.Post.Method],
            Pattern: MergeUpstream(),
            Reason: "merge-upstream syncs a fork with its upstream without a pull request or review"
        ),
        new(
            Methods: [HttpMethod.Put.Method],
            Pattern: UpdateBranch(),
            Reason: "PUT /pulls/:pull_number/update-branch merges or rebases the base branch into the pull request branch (pushes commits)"
        ),
    ];

    public static BlockResult Check(string method, string pathAndQuery)
    {
        RestBlockRule? rule = Rules.FirstOrDefault(candidate =>
            candidate.Matches(method: method, pathAndQuery: pathAndQuery)
        );

        return rule is null ? BlockResult.Allowed : BlockResult.Block(rule.Reason);
    }

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/git/blobs(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GitBlobs();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/git/trees(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GitTrees();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/git/commits(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GitCommits();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/git/refs(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GitRefs();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/contents/.+",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex Contents();

    [GeneratedRegex(
        pattern: @"/git-receive-pack(?:\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex GitReceivePack();

    [GeneratedRegex(
        pattern: @"/info/refs.*service=git-receive-pack",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex ReceivePackAdvertisement();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/merges(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex Merges();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/merge-upstream(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex MergeUpstream();

    [GeneratedRegex(
        pattern: @"^/(?:repos/[^/]+/[^/]+|repositories/[^/]+)/pulls/[^/]+/update-branch(?:/|\?|\z)",
        options: OPTIONS,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex UpdateBranch();
}
