using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static class CredentialsLoader
{
    private const string PROXY_TOKEN_PROPERTY = "proxyToken";

    private const string GITHUB_PAT_PROPERTY = "githubPat";

    private const string NO_CREDENTIALS_FILE_MESSAGE = "CREDENTIALS_FILE environment variable is required";

    private const string EMPTY_OR_INVALID_MESSAGE =
        "Credentials file must contain a non-empty JSON array of {proxyToken, githubPat} pairs with non-empty string values";

    // The colliding token is a real PAT, so the message must not include it.
    private const string TOKEN_COLLISION_MESSAGE =
        "Invalid credentials: a proxyToken matches a real GitHub PAT in the credentials list. Fake tokens must never equal real PATs.";

    public static async ValueTask<CredentialsLoadResult> LoadAsync(
        string? credentialsFile,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrEmpty(credentialsFile))
        {
            return CredentialsLoadResult.Failure(
                error: CredentialsError.NoCredentialsFile,
                message: NO_CREDENTIALS_FILE_MESSAGE
            );
        }

        string json;

        try
        {
            json = await File.ReadAllTextAsync(path: credentialsFile, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return CredentialsLoadResult.Failure(
                error: CredentialsError.FileUnreadable,
                message: $"Failed to read credentials file: {credentialsFile}: {exception.Message}"
            );
        }

        return Parse(json: json, source: credentialsFile);
    }

    public static CredentialsLoadResult Parse(string json, string source)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            // The parser's message can quote the file's content, which holds secrets.
            return CredentialsLoadResult.Failure(
                error: CredentialsError.FileInvalidJson,
                message: $"Credentials file is not valid JSON: {source}"
            );
        }

        using (document)
        {
            return Validate(document.RootElement);
        }
    }

    private static CredentialsLoadResult Validate(in JsonElement root)
    {
        IReadOnlyList<CredentialPair>? credentials = ReadPairs(root);

        if (credentials is null)
        {
            return CredentialsLoadResult.Failure(
                error: CredentialsError.EmptyOrInvalid,
                message: EMPTY_OR_INVALID_MESSAGE
            );
        }

        return HasTokenCollision(credentials)
            ? CredentialsLoadResult.Failure(error: CredentialsError.TokenCollision, message: TOKEN_COLLISION_MESSAGE)
            : CredentialsLoadResult.Success(credentials);
    }

    private static IReadOnlyList<CredentialPair>? ReadPairs(in JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
        {
            return null;
        }

        List<CredentialPair> pairs = [];

        foreach (JsonElement item in root.EnumerateArray())
        {
            CredentialPair? pair = ReadPair(item);

            if (pair is null)
            {
                return null;
            }

            pairs.Add(pair);
        }

        return pairs;
    }

    private static CredentialPair? ReadPair(in JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? proxyToken = GetNonEmptyString(item: item, propertyName: PROXY_TOKEN_PROPERTY);
        string? gitHubPat = GetNonEmptyString(item: item, propertyName: GITHUB_PAT_PROPERTY);

        return proxyToken is null || gitHubPat is null ? null : new(ProxyToken: proxyToken, GitHubPat: gitHubPat);
    }

    private static string? GetNonEmptyString(in JsonElement item, string propertyName)
    {
        return
            item.TryGetProperty(propertyName: propertyName, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 } text
            ? text
            : null;
    }

    private static bool HasTokenCollision(IReadOnlyList<CredentialPair> credentials)
    {
        HashSet<string> gitHubPats = new(
            collection: credentials.Select(credential => credential.GitHubPat),
            comparer: StringComparer.Ordinal
        );

        return credentials.Any(credential => gitHubPats.Contains(credential.ProxyToken));
    }

    private static bool IsUnreadable(Exception exception)
    {
        return exception
            is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or NotSupportedException
                or SecurityException;
    }
}
