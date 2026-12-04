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

    // A one-character key counts 2 bytes, so each small entry below uses 100 bytes and two fit under the limit.
    private const int SMALL_BODY_BYTES = 98;

    private const long SMALL_LIMIT_BYTES = 250;

    public ResponseCacheTests()
    {
        this._timeProvider = new();
        this._cache = this.CreateCache(maxTotalBytes: 1024 * 1024);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void RejectsALimitThatIsNotPositive(long maxTotalBytes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => this.CreateCache(maxTotalBytes));
    }

    [Fact]
    public void StoringPastTheLimitEvictsTheOldestEntryFromBothStores()
    {
        ResponseCache cache = this.CreateCache(SMALL_LIMIT_BYTES);
        CachedResponse first = CreateResponse(SMALL_BODY_BYTES);
        CachedResponse second = CreateResponse(SMALL_BODY_BYTES);
        CachedResponse third = CreateResponse(SMALL_BODY_BYTES);

        cache.Store(key: "a", response: first, etag: ETAG);
        cache.Store(key: "b", response: second, etag: ETAG);
        Assert.Equal(expected: 200, actual: cache.TotalBytes);

        cache.Store(key: "c", response: third, etag: ETAG);

        Assert.Null(cache.GetCachedResponse("a"));
        Assert.Null(cache.GetETagEntry("a"));
        Assert.Same(expected: second, actual: cache.GetCachedResponse("b"));
        Assert.Same(expected: third, actual: cache.GetCachedResponse("c"));
        Assert.Same(expected: third, actual: cache.GetETagEntry("c")?.Response);
        Assert.Equal(expected: 200, actual: cache.TotalBytes);
    }

    [Fact]
    public void StoringAKeyAgainMakesItTheNewestAndIsCountedOnce()
    {
        ResponseCache cache = this.CreateCache(SMALL_LIMIT_BYTES);
        CachedResponse replacement = CreateResponse(SMALL_BODY_BYTES);
        CachedResponse third = CreateResponse(SMALL_BODY_BYTES);

        cache.Store(key: "a", response: CreateResponse(SMALL_BODY_BYTES), etag: ETAG);
        cache.Store(key: "b", response: CreateResponse(SMALL_BODY_BYTES), etag: ETAG);
        cache.Store(key: "a", response: replacement, etag: ETAG);
        Assert.Equal(expected: 200, actual: cache.TotalBytes);

        cache.Store(key: "c", response: third, etag: ETAG);

        Assert.Same(expected: replacement, actual: cache.GetCachedResponse("a"));
        Assert.Null(cache.GetCachedResponse("b"));
        Assert.Same(expected: third, actual: cache.GetCachedResponse("c"));
        Assert.Equal(expected: 200, actual: cache.TotalBytes);
    }

    [Fact]
    public void StoringAKeyAgainWithoutAnETagDropsItsOldETagEntry()
    {
        CachedResponse replacement = CreateResponse();

        this._cache.Store(key: KEY, response: CreateResponse(), etag: ETAG);
        this._cache.Store(key: KEY, response: replacement, etag: null);

        Assert.Same(expected: replacement, actual: this._cache.GetCachedResponse(KEY));
        Assert.Null(this._cache.GetETagEntry(KEY));
    }

    [Fact]
    public void AnEntryLargerThanTheLimitIsNotStoredAndEvictsNothing()
    {
        ResponseCache cache = this.CreateCache(SMALL_LIMIT_BYTES);
        CachedResponse kept = CreateResponse(SMALL_BODY_BYTES);

        cache.Store(key: "a", response: kept, etag: ETAG);
        cache.Store(key: "b", response: CreateResponse((int)SMALL_LIMIT_BYTES), etag: ETAG);

        Assert.Same(expected: kept, actual: cache.GetCachedResponse("a"));
        Assert.Null(cache.GetCachedResponse("b"));
        Assert.Null(cache.GetETagEntry("b"));
        Assert.Equal(expected: 100, actual: cache.TotalBytes);
    }

    [Fact]
    public void AnEntryExactlyAtTheLimitIsStored()
    {
        ResponseCache cache = this.CreateCache(SMALL_LIMIT_BYTES);
        CachedResponse response = CreateResponse((int)SMALL_LIMIT_BYTES - 2);

        cache.Store(key: "a", response: response, etag: null);

        Assert.Same(expected: response, actual: cache.GetCachedResponse("a"));
        Assert.Equal(expected: SMALL_LIMIT_BYTES, actual: cache.TotalBytes);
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

    private ResponseCache CreateCache(long maxTotalBytes)
    {
        return new(
            etagStore: new InMemoryExpiringCache<ETagEntry>(
                timeToLive: ETagTimeToLive,
                timeProvider: this._timeProvider
            ),
            responseStore: new InMemoryExpiringCache<CachedResponse>(
                timeToLive: ResponseTimeToLive,
                timeProvider: this._timeProvider
            ),
            maxTotalBytes: maxTotalBytes
        );
    }

    private static CachedResponse CreateResponse(int bodyBytes)
    {
        return new(
            StatusCode: 200,
            Headers: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            Body: new byte[bodyBytes]
        );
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
