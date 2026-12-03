using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("ETag={ETag}, StatusCode={Response.StatusCode}")]
public sealed record ETagEntry(CachedResponse Response, string ETag);
