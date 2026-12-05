using System;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class InMemoryExpiringCacheTests : TestBase
{
    private const string KEY = "GET\0/repos/alice/myrepo\0\0caller\0https://proxy.example.com";

    private static readonly TimeSpan TimeToLive = TimeSpan.FromSeconds(1);

    private readonly FakeTimeProvider _timeProvider;
    private readonly InMemoryExpiringCache<string> _cache;

    public InMemoryExpiringCacheTests()
    {
        this._timeProvider = new();
        this._cache = new(timeToLive: TimeToLive, timeProvider: this._timeProvider);
    }

    [Fact]
    public void UnknownKeyIsAMiss()
    {
        Assert.Null(this._cache.Get(KEY));
    }

    [Fact]
    public void StoredValueIsReturned()
    {
        this._cache.Set(key: KEY, value: "value");

        Assert.Equal(expected: "value", actual: this._cache.Get(KEY));
    }

    [Fact]
    public void SetReplacesTheExistingValue()
    {
        this._cache.Set(key: KEY, value: "first");
        this._cache.Set(key: KEY, value: "second");

        Assert.Equal(expected: "second", actual: this._cache.Get(KEY));
    }

    [Fact]
    public void RemoveDropsOnlyThatKey()
    {
        this._cache.Set(key: "a", value: "first");
        this._cache.Set(key: "b", value: "second");

        this._cache.Remove("a");
        this._cache.Remove("missing");

        Assert.Null(this._cache.Get("a"));
        Assert.Equal(expected: "second", actual: this._cache.Get("b"));
    }

    [Fact]
    public void KeysAreIndependentAndCaseSensitive()
    {
        this._cache.Set(key: "a", value: "lower");
        this._cache.Set(key: "A", value: "upper");

        Assert.Equal(expected: "lower", actual: this._cache.Get("a"));
        Assert.Equal(expected: "upper", actual: this._cache.Get("A"));
        Assert.Null(this._cache.Get("b"));
    }

    [Fact]
    public void ValueIsReturnedBeforeTheTimeToLiveElapses()
    {
        this._cache.Set(key: KEY, value: "value");
        this._timeProvider.Advance(TimeToLive - TimeSpan.FromMilliseconds(1));

        Assert.Equal(expected: "value", actual: this._cache.Get(KEY));
    }

    [Fact]
    public void ValueIsReturnedExactlyWhenTheTimeToLiveElapses()
    {
        this._cache.Set(key: KEY, value: "value");
        this._timeProvider.Advance(TimeToLive);

        Assert.Equal(expected: "value", actual: this._cache.Get(KEY));
    }

    [Fact]
    public void ValueExpiresAfterTheTimeToLive()
    {
        this._cache.Set(key: KEY, value: "value");
        this._timeProvider.Advance(TimeToLive + TimeSpan.FromMilliseconds(1));

        Assert.Null(this._cache.Get(KEY));
    }

    [Fact]
    public void ExpiredValueStaysGoneAfterItIsRead()
    {
        this._cache.Set(key: KEY, value: "value");
        this._timeProvider.Advance(TimeToLive + TimeSpan.FromMilliseconds(1));

        Assert.Null(this._cache.Get(KEY));
        Assert.Null(this._cache.Get(KEY));
    }

    [Fact]
    public void SettingAgainAfterExpiryRestartsTheTimeToLive()
    {
        this._cache.Set(key: KEY, value: "first");
        this._timeProvider.Advance(TimeToLive + TimeSpan.FromMilliseconds(1));
        this._cache.Set(key: KEY, value: "second");

        Assert.Equal(expected: "second", actual: this._cache.Get(KEY));
    }

    [Fact]
    public void RemoveExpiredDropsOnlyExpiredValues()
    {
        this._cache.Set(key: "old", value: "old-value");
        this._timeProvider.Advance(TimeToLive - TimeSpan.FromMilliseconds(1));
        this._cache.Set(key: "new", value: "new-value");
        this._timeProvider.Advance(TimeSpan.FromMilliseconds(2));

        this._cache.RemoveExpired();

        Assert.Null(this._cache.Get("old"));
        Assert.Equal(expected: "new-value", actual: this._cache.Get("new"));
    }

    [Fact]
    public void RemoveExpiredOnAnEmptyCacheDoesNothing()
    {
        this._cache.RemoveExpired();

        Assert.Null(this._cache.Get(KEY));
    }

    [Fact]
    public void ResponseTimeToLiveMatchesTheNodeDefault()
    {
        InMemoryExpiringCache<string> cache = new(
            timeToLive: TimeSpan.FromSeconds(60),
            timeProvider: this._timeProvider
        );
        cache.Set(key: KEY, value: "value");

        this._timeProvider.Advance(TimeSpan.FromMilliseconds(59_999));
        Assert.Equal(expected: "value", actual: cache.Get(KEY));

        this._timeProvider.Advance(TimeSpan.FromMilliseconds(2));
        Assert.Null(cache.Get(KEY));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveTimeToLiveIsRejected(int milliseconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new InMemoryExpiringCache<string>(
                timeToLive: TimeSpan.FromMilliseconds(milliseconds),
                timeProvider: this._timeProvider
            )
        );
    }
}
