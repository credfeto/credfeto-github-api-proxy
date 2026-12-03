namespace Credfeto.GitHub.Api.Proxy.Policy;

public static class ResponseCacheKey
{
    // NUL cannot appear in a method, URL, hex hash, caller id or origin, so no two
    // different component lists can join to the same key.
    private const char SEPARATOR = '\0';

    public static string Build(string method, string url, string bodyHash, string callerId, string proxyOrigin)
    {
        return string.Join(separator: SEPARATOR, method, url, bodyHash, callerId, proxyOrigin);
    }
}
