namespace Credfeto.GitHub.Api.Proxy.Policy;

public sealed class ResponseCache
{
    private readonly IExpiringCache<ETagEntry> _etagStore;
    private readonly IExpiringCache<CachedResponse> _responseStore;

    public ResponseCache(IExpiringCache<ETagEntry> etagStore, IExpiringCache<CachedResponse> responseStore)
    {
        this._etagStore = etagStore;
        this._responseStore = responseStore;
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
        if (etag is not null)
        {
            this._etagStore.Set(key: key, new(Response: response, ETag: etag));
        }

        this._responseStore.Set(key: key, value: response);
    }
}
