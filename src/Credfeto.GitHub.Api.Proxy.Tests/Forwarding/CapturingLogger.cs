using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

[DebuggerDisplay("Entries={Entries.Count}")]
internal sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries => [.. this._entries];

    public IReadOnlyList<int> EventIds => [.. this._entries.Select(static entry => entry.EventId)];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        this._entries.Enqueue(new(Level: logLevel, EventId: eventId.Id, Message: formatter(state, exception)));
    }
}
