using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

// A body whose connection drops, or whose limit fires, before any of it arrives.
[DebuggerDisplay("FailingReadStream: {_exception.Message}")]
internal sealed class FailingReadStream : Stream
{
    private readonly Exception _exception;

    public FailingReadStream()
        : this(new IOException("connection reset")) { }

    public FailingReadStream(Exception exception)
    {
        this._exception = exception;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        throw this._exception;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromException<int>(this._exception);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }
}
