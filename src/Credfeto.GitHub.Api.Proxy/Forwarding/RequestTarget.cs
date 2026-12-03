using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

[DebuggerDisplay("PathAndQuery={PathAndQuery}")]
public sealed record RequestTarget(string PathAndQuery, string Path);
