using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Models;

[DebuggerDisplay("Message={Message}, Reason={Reason}")]
public readonly record struct BlockedResponse(string Message, string? Reason, string? Method, string? Path);
