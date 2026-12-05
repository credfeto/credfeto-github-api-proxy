using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Both stores hold the same CachedResponse for a key, so a key is counted once against the size limit.
// When storing a body would go over the limit, the keys stored longest ago are dropped from both stores first.
// A key stays counted until it is evicted or stored again, even after its entries expire: expired keys are
// always the oldest, so they are the first to go and the count never under-states what is held in memory.
public sealed class ResponseCache
{
    private readonly IExpiringCache<ETagEntry> _etagStore;
    private readonly Lock _lock = new();
    private readonly long _maxTotalBytes;
    private readonly LinkedList<string> _oldestFirst = [];
    private readonly IExpiringCache<CachedResponse> _responseStore;
    private readonly Dictionary<string, StoredKey> _stored = [with(StringComparer.Ordinal)];
    private long _totalBytes;

    public ResponseCache(
        IExpiringCache<ETagEntry> etagStore,
        IExpiringCache<CachedResponse> responseStore,
        long maxTotalBytes
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value: maxTotalBytes, other: 0);

        this._etagStore = etagStore;
        this._responseStore = responseStore;
        this._maxTotalBytes = maxTotalBytes;
    }

    public long TotalBytes
    {
        get
        {
            lock (this._lock)
            {
                return this._totalBytes;
            }
        }
    }

    public ETagEntry? GetETagEntry(string key)
    {
        return this._etagStore.Get(key);
    }

    public CachedResponse? GetCachedResponse(string key)
    {
        return this._responseStore.Get(key);
    }

    public void Store(string key, CachedResponse response, string? etag)
    {
        // The key is counted as well as the body, so even empty bodies use up the limit and the number of keys
        // tracked here stays bounded.
        long size = response.Body.Length + (long)key.Length * sizeof(char);

        if (size > this._maxTotalBytes)
        {
            return;
        }

        lock (this._lock)
        {
            // Dropping the key's previous entries first also drops an ETag entry the new response does not
            // replace, so no response is held in memory without being counted.
            this.EvictLocked(key);

            while (this._totalBytes + size > this._maxTotalBytes && this._oldestFirst.First is { } oldest)
            {
                this.EvictLocked(oldest.Value);
            }

            if (etag is not null)
            {
                this._etagStore.Set(key: key, new(Response: response, ETag: etag));
            }

            this._responseStore.Set(key: key, value: response);

            this._stored[key] = new(Node: this._oldestFirst.AddLast(key), Size: size);
            this._totalBytes += size;
        }
    }

    private void EvictLocked(string key)
    {
        if (!this._stored.Remove(key: key, out StoredKey stored))
        {
            return;
        }

        this._oldestFirst.Remove(stored.Node);
        this._totalBytes -= stored.Size;
        this._etagStore.Remove(key);
        this._responseStore.Remove(key);
    }

    [DebuggerDisplay("Key={Node.Value}, Size={Size}")]
    private readonly record struct StoredKey(LinkedListNode<string> Node, long Size);
}
