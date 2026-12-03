using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static partial class ProxyAuthenticator
{
    private const string MISSING_HEADER_MESSAGE = "Authorization header required";

    private const string MALFORMED_HEADER_MESSAGE = "Malformed Authorization header";

    private const string INVALID_TOKEN_MESSAGE = "Invalid proxy token";

    private const string TOKEN_GROUP = "token";

    private const int TIMEOUT_MILLISECONDS = 1000;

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

        string presented = match.Groups[TOKEN_GROUP].Value.Trim();
        CredentialPair? credential = credentials.FirstOrDefault(candidate =>
            StringComparer.Ordinal.Equals(x: candidate.ProxyToken, y: presented)
        );

        return credential is null
            ? ProxyAuthentication.Reject(INVALID_TOKEN_MESSAGE)
            : ProxyAuthentication.Success(credential);
    }

    // \z rather than $, and an explicit line-terminator class rather than ., because .NET's $ also matches
    // before a trailing newline and its . matches \r and the Unicode line and paragraph separators,
    // unlike the JavaScript original.
    [GeneratedRegex(
        pattern: @"^(?:bearer|token)\s+(?<token>[^\n\r\p{Zl}\p{Zp}]+)\z",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: TIMEOUT_MILLISECONDS
    )]
    private static partial Regex SchemeAndToken();
}
