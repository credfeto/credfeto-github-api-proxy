using System;
using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("ExpiresAt={ExpiresAt}")]
internal readonly record struct ExpiringEntry<TValue>(TValue Value, DateTimeOffset ExpiresAt)
    where TValue : class
{
    // Strictly after, so an entry read at exactly its expiry time is still served.
    public bool HasExpired(DateTimeOffset now)
    {
        return now > this.ExpiresAt;
    }
}
