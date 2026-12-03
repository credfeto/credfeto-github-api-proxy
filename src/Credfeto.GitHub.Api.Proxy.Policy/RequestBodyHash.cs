using System;
using System.Buffers;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;

namespace Credfeto.GitHub.Api.Proxy.Policy;

public static class RequestBodyHash
{
    // Guards against pathological nesting; anything deeper is hashed in its original key order.
    private const int MAX_SORT_DEPTH = 50;

    public static string Compute(ReadOnlySpan<byte> body)
    {
        return Convert.ToHexStringLower(SHA256.HashData(body));
    }

    // Keys are sorted so that bodies differing only in property order share a cache entry.
    public static string Compute(in JsonElement body)
    {
        ArrayBufferWriter<byte> buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            WriteSorted(writer: writer, element: body, depth: 0);
        }

        return Compute(buffer.WrittenSpan);
    }

    private static void WriteSorted(Utf8JsonWriter writer, in JsonElement element, int depth)
    {
        if (depth > MAX_SORT_DEPTH)
        {
            element.WriteTo(writer);

            return;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteSortedObject(writer: writer, element: element, depth: depth);

                break;
            case JsonValueKind.Array:
                WriteArray(writer: writer, element: element, depth: depth);

                break;
            default:
                element.WriteTo(writer);

                break;
        }
    }

    private static void WriteSortedObject(Utf8JsonWriter writer, in JsonElement element, int depth)
    {
        // A repeated property keeps its last value, as JSON.parse does.
        SortedDictionary<string, JsonElement> properties = [with(StringComparer.Ordinal)];

        foreach (JsonProperty property in element.EnumerateObject())
        {
            properties[property.Name] = property.Value;
        }

        writer.WriteStartObject();

        foreach ((string name, JsonElement value) in properties)
        {
            writer.WritePropertyName(name);
            WriteSorted(writer: writer, element: value, depth: depth + 1);
        }

        writer.WriteEndObject();
    }

    private static void WriteArray(Utf8JsonWriter writer, in JsonElement element, int depth)
    {
        writer.WriteStartArray();

        foreach (JsonElement item in element.EnumerateArray())
        {
            WriteSorted(writer: writer, element: item, depth: depth + 1);
        }

        writer.WriteEndArray();
    }
}
