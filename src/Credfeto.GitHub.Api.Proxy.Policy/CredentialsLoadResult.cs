using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("Error={Error}, Message={Message}")]
public readonly record struct CredentialsLoadResult(
    IReadOnlyList<CredentialPair> Credentials,
    CredentialsError Error,
    string? Message
)
{
    public bool Succeeded => this.Error == CredentialsError.None;

    public static CredentialsLoadResult Success(IReadOnlyList<CredentialPair> credentials)
    {
        return new(Credentials: credentials, Error: CredentialsError.None, Message: null);
    }

    public static CredentialsLoadResult Failure(CredentialsError error, string message)
    {
        return new(Credentials: [], Error: error, Message: message);
    }
}
