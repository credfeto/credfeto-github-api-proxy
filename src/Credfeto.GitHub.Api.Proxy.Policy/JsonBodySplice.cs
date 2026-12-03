using System;
using System.Diagnostics;
using System.Text.Json;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// Response bodies are edited by splicing replacement bytes over token ranges rather than re-serialising, so every
// other byte of the upstream response is preserved.
internal static class JsonBodySplice
{
    // The original parser imposes no practical nesting limit; the readers that use this never recurse, so none is needed.
    public static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = int.MaxValue };

    // Edits must be in ascending, non-overlapping order of Start.
    public static ReadOnlyMemory<byte> Apply(ReadOnlyMemory<byte> body, ReadOnlySpan<Edit> edits)
    {
        if (edits.IsEmpty)
        {
            return body;
        }

        int length = body.Length;

        foreach (Edit edit in edits)
        {
            length += edit.Utf8Json.Length - edit.Length;
        }

        ReadOnlySpan<byte> original = body.Span;
        byte[] result = new byte[length];
        int source = 0;
        int destination = 0;

        foreach (Edit edit in edits)
        {
            int unchanged = edit.Start - source;
            original.Slice(start: source, length: unchanged).CopyTo(result.AsSpan(destination));
            destination += unchanged;
            edit.Utf8Json.CopyTo(result.AsSpan(destination));
            destination += edit.Utf8Json.Length;
            source = edit.Start + edit.Length;
        }

        original[source..].CopyTo(result.AsSpan(destination));

        return result;
    }

    [DebuggerDisplay("Start={Start}, Length={Length}")]
    public readonly record struct Edit(int Start, int Length, byte[] Utf8Json);
}
