using System;
using System.Collections.Generic;
using System.Linq;
using NonBlocking;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public sealed class InMemoryExpiringCache<TValue> : IExpiringCache<TValue>
    where TValue : class
{
    private readonly ConcurrentDictionary<string, ExpiringEntry<TValue>> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _timeToLive;

    public InMemoryExpiringCache(TimeSpan timeToLive, TimeProvider timeProvider)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value: timeToLive, other: TimeSpan.Zero);

        this._timeToLive = timeToLive;
        this._timeProvider = timeProvider;
    }

    public TValue? Get(string key)
    {
        if (!this._entries.TryGetValue(key: key, out ExpiringEntry<TValue> entry))
        {
            return null;
        }

        if (!entry.HasExpired(this._timeProvider.GetUtcNow()))
        {
            return entry.Value;
        }

        // Removes only the entry that was read, so a concurrent Set of a fresh value is never discarded.
        this._entries.TryRemove(new KeyValuePair<string, ExpiringEntry<TValue>>(key: key, value: entry));

        return null;
    }

    public void Set(string key, TValue value)
    {
        this._entries[key] = new(Value: value, ExpiresAt: this._timeProvider.GetUtcNow() + this._timeToLive);
    }

    public void Remove(string key)
    {
        _ = this._entries.TryRemove(key: key, value: out _);
    }

    public void RemoveExpired()
    {
        DateTimeOffset now = this._timeProvider.GetUtcNow();

        foreach (
            KeyValuePair<string, ExpiringEntry<TValue>> pair in this._entries.Where(pair => pair.Value.HasExpired(now))
        )
        {
            this._entries.TryRemove(pair);
        }
    }
}
