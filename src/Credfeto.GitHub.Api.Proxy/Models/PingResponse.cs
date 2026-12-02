using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Models;

[DebuggerDisplay("Value={Value}")]
public readonly record struct PingResponse(string Value);
