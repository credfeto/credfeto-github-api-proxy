using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Both values are secrets, so neither the debugger display nor the record's generated ToString may show them.
[DebuggerDisplay(nameof(CredentialPair))]
public sealed record CredentialPair(string ProxyToken, string GitHubPat)
{
    public string UpstreamAuthorization => $"token {this.GitHubPat}";

    public override string ToString()
    {
        return nameof(CredentialPair);
    }
}
