using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("StatusCode={StatusCode}, Headers={Headers.Count}, Body={Body.Length}")]
public sealed record CachedResponse(
    int StatusCode,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Headers,
    ReadOnlyMemory<byte> Body
);
