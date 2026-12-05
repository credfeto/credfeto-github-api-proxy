using System.Collections.Generic;
using System.Threading;
using Credfeto.GitHub.Api.Proxy.Policy;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Empty until ProxyStartupService has loaded the credentials file, so no request is ever authenticated
// against a partially loaded list.
public sealed class CredentialStore
{
    private IReadOnlyList<CredentialPair> _credentials = [];

    public IReadOnlyList<CredentialPair> Credentials => Volatile.Read(ref this._credentials);

    public void Replace(IReadOnlyList<CredentialPair> credentials)
    {
        Volatile.Write(location: ref this._credentials, value: credentials);
    }
}
