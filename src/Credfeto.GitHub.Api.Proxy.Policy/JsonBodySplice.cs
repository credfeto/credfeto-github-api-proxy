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

    public delegate Edit? EditFinder(ReadOnlySpan<byte> json);

    // Applies the single edit, if any, that findEdit locates; JSON that cannot be read is passed through as is.
    public static ReadOnlyMemory<byte> ApplySingle(ReadOnlyMemory<byte> body, EditFinder findEdit)
    {
        try
        {
            return findEdit(body.Span) is { } edit ? Apply(body: body, edits: [edit]) : body;
        }
        catch (JsonException)
        {
            return body;
        }
    }

    // Replaces everything from start up to the end of the reader's current token, or of the value it just skipped.
    public static Edit ReplaceFrom(int start, in Utf8JsonReader reader, byte[] utf8Json)
    {
        return new(Start: start, Length: (int)reader.BytesConsumed - start, Utf8Json: utf8Json);
    }

    public static bool NameEquals(in Utf8JsonReader reader, string name)
    {
        try
        {
            return reader.ValueTextEquals(name);
        }
        catch (InvalidOperationException)
        {
            // Thrown when the name holds a lone UTF-16 surrogate escape, which can never match an ASCII name.
            return false;
        }
    }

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
