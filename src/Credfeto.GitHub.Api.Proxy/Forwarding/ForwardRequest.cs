using System;
using System.Diagnostics;
using System.Text.Json;
using Credfeto.GitHub.Api.Proxy.Policy;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

[DebuggerDisplay("Target={Target.PathAndQuery}, Body={Body.Length}")]
public sealed record ForwardRequest(
    RequestTarget Target,
    CredentialPair Credential,
    ReadOnlyMemory<byte> Body,
    bool HasBody,
    JsonElement? Json,
    GraphQLRequest? GraphQL
);
