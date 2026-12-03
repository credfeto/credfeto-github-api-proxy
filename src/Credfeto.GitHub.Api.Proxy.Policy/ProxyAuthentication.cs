using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("Authenticated={Authenticated}, Failure={Failure}")]
public readonly record struct ProxyAuthentication(CredentialPair? Credential, string? Failure)
{
    public bool Authenticated => this.Credential is not null;

    public static ProxyAuthentication Success(CredentialPair credential)
    {
        return new(Credential: credential, Failure: null);
    }

    public static ProxyAuthentication Reject(string failure)
    {
        return new(Credential: null, Failure: failure);
    }
}
