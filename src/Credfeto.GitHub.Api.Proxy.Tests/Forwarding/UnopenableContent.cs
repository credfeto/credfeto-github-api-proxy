using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

// A response body whose stream cannot be opened because the connection dropped after the headers arrived;
// records whether the response that owns it was disposed.
[DebuggerDisplay("Disposed={Disposed}")]
internal sealed class UnopenableContent : HttpContent
{
    public bool Disposed { get; private set; }

    protected override Task<Stream> CreateContentReadStreamAsync()
    {
        return OpenFailedAsync();
    }

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken)
    {
        return OpenFailedAsync();
    }

    private static Task<Stream> OpenFailedAsync()
    {
        return Task.FromException<Stream>(new IOException("connection reset"));
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        return Task.FromException(new IOException("connection reset"));
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;

        return false;
    }

    protected override void Dispose(bool disposing)
    {
        this.Disposed = true;
        base.Dispose(disposing);
    }
}
