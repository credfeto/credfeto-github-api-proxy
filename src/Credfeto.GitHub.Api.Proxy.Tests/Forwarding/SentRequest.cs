using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

[DebuggerDisplay("{Method} {Uri}")]
internal sealed record SentRequest(
    string Method,
    string Uri,
    IReadOnlyDictionary<string, string> Headers,
    string? Body
);
