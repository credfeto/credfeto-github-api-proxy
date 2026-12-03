using System;
using System.Collections.Generic;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class ResponseCacheTests : TestBase
{
    private const string KEY = "GET\0/repos/alice/myrepo\0\0caller\0https://proxy.example.com";

    private const string ETAG = "\"abc123\"";

    private static readonly TimeSpan ResponseTimeToLive = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan ETagTimeToLive = TimeSpan.FromHours(24);

    private readonly ResponseCache _cache;
    private readonly FakeTimeProvider _timeProvider;

    public ResponseCacheTests()
    {
        this._timeProvider = new();
        this._cache = new(
            etagStore: new InMemoryExpiringCache<ETagEntry>(
                timeToLive: ETagTimeToLive,
                timeProvider: this._timeProvider
            ),
            responseStore: new InMemoryExpiringCache<CachedResponse>(
                timeToLive: ResponseTimeToLive,
                timeProvider: this._timeProvider
            )
        );
    }

    [Fact]
    public void UnknownKeyIsAMissInBothStores()
    {
        Assert.Null(this._cache.GetCachedResponse(KEY));
        Assert.Null(this._cache.GetETagEntry(KEY));
    }

    [Fact]
    public void StoreWithETagPopulatesBothStores()
    {
        CachedResponse response = CreateResponse();

        this._cache.Store(key: KEY, response: response, etag: ETAG);

        Assert.Same(expected: response, actual: this._cache.GetCachedResponse(KEY));

        ETagEntry? entry = this._cache.GetETagEntry(KEY);
        Assert.NotNull(entry);
        Assert.Equal(expected: ETAG, actual: entry.ETag);
        Assert.Same(expected: response, actual: entry.Response);
    }

    [Fact]
    public void StoreWithoutETagPopulatesOnlyTheResponseStore()
    {
        CachedResponse response = CreateResponse();

        this._cache.Store(key: KEY, response: response, etag: null);

        Assert.Same(expected: response, actual: this._cache.GetCachedResponse(KEY));
        Assert.Null(this._cache.GetETagEntry(KEY));
    }

    [Fact]
    public void ETagEntryOutlivesTheCachedResponse()
    {
        CachedResponse response = CreateResponse();
        this._cache.Store(key: KEY, response: response, etag: ETAG);

        this._timeProvider.Advance(ResponseTimeToLive + TimeSpan.FromMilliseconds(1));

        Assert.Null(this._cache.GetCachedResponse(KEY));
        Assert.NotNull(this._cache.GetETagEntry(KEY));
    }

    private static CachedResponse CreateResponse()
    {
        return new(
            StatusCode: 200,
            Headers: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["etag"] = [ETAG],
                ["content-type"] = ["application/json"],
            },
            Body: "{\"id\":1}"u8.ToArray()
        );
    }
}
