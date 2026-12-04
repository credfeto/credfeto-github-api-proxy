using System;
using System.Diagnostics;
using System.Globalization;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using Microsoft.Extensions.Configuration;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// PublicScheme is null when the scheme comes from a trusted X-Forwarded-Proto instead of being fixed.
[DebuggerDisplay("PublicScheme={PublicScheme}, CacheTimeToLive={CacheTimeToLive}, CacheMaxBytes={CacheMaxBytes}")]
public sealed record ProxySettings(string? PublicScheme, TimeSpan CacheTimeToLive)
{
    public const long BYTES_PER_MEGABYTE = 1024 * 1024;

    public const int DEFAULT_CACHE_MAX_MEGABYTES = 256;

    private const long DEFAULT_CACHE_MAX_BYTES = DEFAULT_CACHE_MAX_MEGABYTES * BYTES_PER_MEGABYTE;

    private const string CACHE_MAX_MEGABYTES_SETTING = "CACHE_MAX_MEGABYTES";

    private const int MIN_CACHE_MAX_MEGABYTES = 1;

    private const int MAX_CACHE_MAX_MEGABYTES = 65_536;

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

    // The most response cache memory, counted from the stored bodies; the oldest entries are evicted past it.
    public long CacheMaxBytes { get; init; } = DEFAULT_CACHE_MAX_BYTES;

    public static ProxySettings FromConfiguration(IConfiguration configuration)
    {
        return new(
            PublicScheme: ParsePublicScheme(configuration[PUBLIC_BASE_SCHEME_SETTING]),
            CacheTimeToLive: ParseCacheTimeToLive(configuration[CACHE_TTL_SECONDS_SETTING])
        )
        {
            CacheMaxBytes = ParseCacheMaxBytes(configuration[CACHE_MAX_MEGABYTES_SETTING]),
        };
    }

    private static long ParseCacheMaxBytes(string? value)
    {
        if (value is null)
        {
            return DEFAULT_CACHE_MAX_BYTES;
        }

        return
            TryParseBoundedInt(value: value, min: MIN_CACHE_MAX_MEGABYTES, max: MAX_CACHE_MAX_MEGABYTES)
                is { } megabytes
            ? megabytes * BYTES_PER_MEGABYTE
            : throw new InvalidCacheMaxMegabytesException($"Invalid {CACHE_MAX_MEGABYTES_SETTING}: \"{value}\"");
    }

    // Digits only, so a sign, whitespace or thousands separator is rejected rather than silently accepted.
    private static int? TryParseBoundedInt(string value, int min, int max)
    {
        return
            int.TryParse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int parsed)
            && parsed >= min
            && parsed <= max
            ? parsed
            : null;
    }

    private static string? ParsePublicScheme(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (
            StringComparer.Ordinal.Equals(x: value, y: HTTP_SCHEME)
            || StringComparer.Ordinal.Equals(x: value, y: HTTPS_SCHEME)
        )
        {
            return value;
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

        return TryParseBoundedInt(value: value, min: MIN_CACHE_TTL_SECONDS, max: MAX_CACHE_TTL_SECONDS) is { } seconds
            ? TimeSpan.FromSeconds(seconds)
            : throw new InvalidCacheTtlException($"Invalid {CACHE_TTL_SECONDS_SETTING}: \"{value}\"");
    }
}
