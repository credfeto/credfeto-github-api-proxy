using System;
using System.Diagnostics;
using System.Globalization;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using Microsoft.Extensions.Configuration;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// PublicScheme is null when the scheme comes from a trusted X-Forwarded-Proto instead of being fixed.
[DebuggerDisplay("PublicScheme={PublicScheme}, CacheTimeToLive={CacheTimeToLive}")]
public sealed record ProxySettings(string? PublicScheme, TimeSpan CacheTimeToLive)
{
    public const string HTTP_SCHEME = "http";

    public const string HTTPS_SCHEME = "https";

    private const string PUBLIC_BASE_SCHEME_SETTING = "PUBLIC_BASE_SCHEME";

    private const string CACHE_TTL_SECONDS_SETTING = "CACHE_TTL_SECONDS";

    private const int DEFAULT_CACHE_TTL_SECONDS = 60;

    private const int MIN_CACHE_TTL_SECONDS = 1;

    private const int MAX_CACHE_TTL_SECONDS = 86_400;

    // A 304 revalidation costs no rate-limit quota, so ETags are kept for at least a day even with a short TTL.
    private static readonly TimeSpan MinETagTimeToLive = TimeSpan.FromDays(1);

    public TimeSpan ETagTimeToLive =>
        this.CacheTimeToLive > MinETagTimeToLive ? this.CacheTimeToLive : MinETagTimeToLive;

    public static ProxySettings FromConfiguration(IConfiguration configuration)
    {
        return new(
            PublicScheme: ParsePublicScheme(configuration[PUBLIC_BASE_SCHEME_SETTING]),
            CacheTimeToLive: ParseCacheTimeToLive(configuration[CACHE_TTL_SECONDS_SETTING])
        );
    }

    private static string? ParsePublicScheme(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (StringComparer.Ordinal.Equals(x: value, y: HTTP_SCHEME))
        {
            return HTTP_SCHEME;
        }

        if (StringComparer.Ordinal.Equals(x: value, y: HTTPS_SCHEME))
        {
            return HTTPS_SCHEME;
        }

        throw new InvalidPublicBaseSchemeException(
            $"Invalid {PUBLIC_BASE_SCHEME_SETTING}: \"{value}\" (expected \"{HTTP_SCHEME}\" or \"{HTTPS_SCHEME}\")"
        );
    }

    private static TimeSpan ParseCacheTimeToLive(string? value)
    {
        if (value is null)
        {
            return TimeSpan.FromSeconds(DEFAULT_CACHE_TTL_SECONDS);
        }

        if (
            int.TryParse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int seconds)
            && seconds is >= MIN_CACHE_TTL_SECONDS and <= MAX_CACHE_TTL_SECONDS
        )
        {
            return TimeSpan.FromSeconds(seconds);
        }

        throw new InvalidCacheTtlException($"Invalid {CACHE_TTL_SECONDS_SETTING}: \"{value}\"");
    }
}
