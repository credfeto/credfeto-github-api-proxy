namespace Credfeto.GitHub.Api.Proxy.Forwarding;

internal static class StreamBuffers
{
    // The same size Stream.CopyToAsync uses: below the large object heap threshold.
    public const int COPY_BUFFER_BYTES = 81920;
}
