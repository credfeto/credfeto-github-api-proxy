using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

// Lets a test wait for a background service to create its timer and then to read the clock, so time is never
// advanced before anything is waiting on it.
[DebuggerDisplay("Start={Start}")]
internal sealed class SignallingTimeProvider : FakeTimeProvider, IDisposable
{
    private readonly SemaphoreSlim _clockReads = new(initialCount: 0);
    private readonly SemaphoreSlim _timersCreated = new(initialCount: 0);
    private int _watching;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback: callback, state: state, dueTime: dueTime, period: period);
        this._timersCreated.Release();

        return timer;
    }

    public Task WaitForTimerCreatedAsync(CancellationToken cancellationToken)
    {
        return this._timersCreated.WaitAsync(cancellationToken);
    }

    public override DateTimeOffset GetUtcNow()
    {
        if (Volatile.Read(ref this._watching) != 0)
        {
            this._clockReads.Release();
        }

        return base.GetUtcNow();
    }

    public void WatchClockReads()
    {
        Volatile.Write(location: ref this._watching, value: 1);
    }

    public Task WaitForClockReadAsync(CancellationToken cancellationToken)
    {
        return this._clockReads.WaitAsync(cancellationToken);
    }

    public void Dispose()
    {
        this._clockReads.Dispose();
        this._timersCreated.Dispose();
    }
}
