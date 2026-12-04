namespace Credfeto.GitHub.Api.Proxy.Policy;

public interface IExpiringCache<TValue>
    where TValue : class
{
    TValue? Get(string key);

    void Set(string key, TValue value);

    void Remove(string key);
}
