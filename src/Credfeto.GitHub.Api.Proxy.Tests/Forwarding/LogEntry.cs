using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

[DebuggerDisplay("{Level} {EventId}: {Message}")]
internal sealed record LogEntry(LogLevel Level, int EventId, string Message);
