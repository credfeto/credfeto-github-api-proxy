using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static partial class ProxyAuthenticator
{
    private const string MISSING_HEADER_MESSAGE = "Authorization header required";

    private const string MALFORMED_HEADER_MESSAGE = "Malformed Authorization header";

    private const string INVALID_TOKEN_MESSAGE = "Invalid proxy token";

    private const string TOKEN_GROUP = "token";

    public static ProxyAuthentication Authenticate(
        string? authorizationHeader,
        IReadOnlyList<CredentialPair> credentials
    )
    {
        if (string.IsNullOrEmpty(authorizationHeader))
        {
            return ProxyAuthentication.Reject(MISSING_HEADER_MESSAGE);
        }

        Match match = SchemeAndToken().Match(authorizationHeader);

        if (!match.Success)
        {
            return ProxyAuthentication.Reject(MALFORMED_HEADER_MESSAGE);
        }

        CredentialPair? credential = FindCredential(
            presented: Encoding.UTF8.GetBytes(match.Groups[TOKEN_GROUP].Value.Trim()),
            credentials: credentials
        );

        return credential is null
            ? ProxyAuthentication.Reject(INVALID_TOKEN_MESSAGE)
            : ProxyAuthentication.Success(credential);
    }

    // Every credential is compared, in constant time and without stopping at a match, so the response time does
    // not reveal how much of a guessed token was right or which credential it matched. The first match wins.
    private static CredentialPair? FindCredential(byte[] presented, IReadOnlyList<CredentialPair> credentials)
    {
        CredentialPair? match = null;

        foreach (CredentialPair candidate in credentials)
        {
            bool equal = CryptographicOperations.FixedTimeEquals(
                left: presented,
                right: Encoding.UTF8.GetBytes(candidate.ProxyToken)
            );

            if (equal && match is null)
            {
                match = candidate;
            }
        }

        return match;
    }

    // \z rather than $, and an explicit line-terminator class rather than ., because .NET's $ also matches
    // before a trailing newline and its . matches \r and the Unicode line and paragraph separators,
    // unlike the JavaScript original.
    [GeneratedRegex(
        pattern: @"^(?:bearer|token)\s+(?<token>[^\n\r\p{Zl}\p{Zp}]+)\z",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: RegexTimeouts.MATCH_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex SchemeAndToken();
}
