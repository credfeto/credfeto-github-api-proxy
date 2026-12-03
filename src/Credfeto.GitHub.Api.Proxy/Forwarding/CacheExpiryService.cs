using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.Extensions.Hosting;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Expired entries are otherwise only dropped when their own key is read again, so keys that are never
// re-requested would grow the caches without bound.
public sealed class CacheExpiryService : BackgroundService
{
    private readonly InMemoryExpiringCache<ETagEntry> _etagCache;
    private readonly InMemoryExpiringCache<CachedResponse> _responseCache;
    private readonly ProxySettings _settings;
    private readonly TimeProvider _timeProvider;

    public CacheExpiryService(
        InMemoryExpiringCache<ETagEntry> etagCache,
        InMemoryExpiringCache<CachedResponse> responseCache,
        ProxySettings settings,
        TimeProvider timeProvider
    )
    {
        this._etagCache = etagCache;
        this._responseCache = responseCache;
        this._settings = settings;
        this._timeProvider = timeProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(period: this._settings.CacheTimeToLive, timeProvider: this._timeProvider);

        while (await WaitForNextTickAsync(timer: timer, stoppingToken: stoppingToken))
        {
            this._etagCache.RemoveExpired();
            this._responseCache.RemoveExpired();
        }
    }

    private static async ValueTask<bool> WaitForNextTickAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
