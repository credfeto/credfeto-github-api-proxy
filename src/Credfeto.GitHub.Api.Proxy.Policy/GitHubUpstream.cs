using System;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static class GitHubUpstream
{
    internal const string API_HOST = "api.github.com";

    private const string UPLOADS_HOST = "uploads.github.com";

    private const string UPLOADS_PATH_PREFIX = "/uploads";

    public static string SelectHost(string path)
    {
        return path.StartsWith(value: UPLOADS_PATH_PREFIX, comparisonType: StringComparison.Ordinal)
            ? UPLOADS_HOST
            : API_HOST;
    }
}
