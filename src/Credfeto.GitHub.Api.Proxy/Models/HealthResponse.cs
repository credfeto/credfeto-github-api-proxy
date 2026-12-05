using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Models;

[DebuggerDisplay("Status={Status}")]
public readonly record struct HealthResponse(string Status);
