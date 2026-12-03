using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Models;

[DebuggerDisplay("Message={Message}")]
public readonly record struct MessageResponse(string Message);
