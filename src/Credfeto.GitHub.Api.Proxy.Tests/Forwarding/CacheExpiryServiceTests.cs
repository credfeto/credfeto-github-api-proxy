using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Policy;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class CacheExpiryServiceTests : TestBase
{
    private const string KEY = "GET /repos/alice/myrepo";

    private static readonly TimeSpan TimeToLive = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task RemovesExpiredEntriesOnEachTickAsync()
    {
        using SignallingTimeProvider timeProvider = new();
        InMemoryExpiringCache<ETagEntry> etagCache = new(timeToLive: TimeToLive, timeProvider: timeProvider);
        InMemoryExpiringCache<CachedResponse> responseCache = new(timeToLive: TimeToLive, timeProvider: timeProvider);
        CachedResponse response = new(
            StatusCode: 200,
            Headers: new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
            Body: "{}"u8.ToArray()
        );
        etagCache.Set(key: KEY, value: new(Response: response, ETag: "\"abc\""));
        responseCache.Set(key: KEY, value: response);

        using CacheExpiryService service = new(
            etagCache: etagCache,
            responseCache: responseCache,
            settings: new(PublicScheme: null, CacheTimeToLive: TimeToLive),
            timeProvider: timeProvider
        );

        await service.StartAsync(this.CancellationToken());
        await timeProvider.WaitForTimerCreatedAsync(this.CancellationToken());

        timeProvider.WatchClockReads();
        timeProvider.Advance(TimeToLive + TimeSpan.FromSeconds(1));

        // Each cache's sweep reads the clock once; a read through Get would remove an expired entry by itself, so
        // the sweeps are observed through the clock rather than through the caches' contents.
        await timeProvider.WaitForClockReadAsync(this.CancellationToken());
        await timeProvider.WaitForClockReadAsync(this.CancellationToken());

        await service.StopAsync(this.CancellationToken());

        Assert.True(condition: service.ExecuteTask?.IsCompletedSuccessfully, userMessage: "Stopped cleanly");
    }

    [Fact]
    public async Task StopsWithoutATickAsync()
    {
        using SignallingTimeProvider timeProvider = new();
        using CacheExpiryService service = new(
            etagCache: new(timeToLive: TimeToLive, timeProvider: timeProvider),
            responseCache: new(timeToLive: TimeToLive, timeProvider: timeProvider),
            settings: new(PublicScheme: null, CacheTimeToLive: TimeToLive),
            timeProvider: timeProvider
        );

        await service.StartAsync(this.CancellationToken());
        await timeProvider.WaitForTimerCreatedAsync(this.CancellationToken());
        await service.StopAsync(this.CancellationToken());

        Assert.True(condition: service.ExecuteTask?.IsCompletedSuccessfully, userMessage: "Stopped cleanly");
    }
}
