using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// A POST that GitHub answers with a 5xx (issue #53: createPullRequest failing with an opaque 500) is logged
// with the request and response so a recurrence leaves enough evidence to find the cause. Headers that carry
// credentials or session state are redacted in both directions.
public static class UpstreamDiagnostics
{
    private const string REDACTED = "[REDACTED]";

    private static readonly IReadOnlySet<string> SensitiveHeaders = new HashSet<string>(
        collection:
        [
            HeaderNames.Authorization,
            HeaderNames.ProxyAuthorization,
            HeaderNames.Cookie,
            HeaderNames.SetCookie,
        ],
        comparer: StringComparer.OrdinalIgnoreCase
    );

    public static string Describe(
        string method,
        string path,
        IReadOnlyDictionary<string, IReadOnlyList<string>> requestHeaders,
        string? requestBody,
        int statusCode,
        IReadOnlyDictionary<string, IReadOnlyList<string>> responseHeaders,
        ReadOnlySpan<byte> responseBody
    )
    {
        ArrayBufferWriter<byte> buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            writer.WriteStartObject("request");
            writer.WriteString(propertyName: "method", value: method);
            writer.WriteString(propertyName: "path", value: path);
            WriteHeaders(writer: writer, headers: requestHeaders);
            WriteOptionalString(writer: writer, propertyName: "body", value: requestBody);
            writer.WriteEndObject();

            writer.WriteStartObject("response");
            writer.WriteNumber(propertyName: "statusCode", value: statusCode);
            WriteHeaders(writer: writer, headers: responseHeaders);
            writer.WriteString(propertyName: "body", value: Encoding.UTF8.GetString(responseBody));
            writer.WriteEndObject();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteOptionalString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(propertyName: propertyName, value: value);
        }
    }

    private static void WriteHeaders(Utf8JsonWriter writer, IReadOnlyDictionary<string, IReadOnlyList<string>> headers)
    {
        writer.WriteStartObject("headers");

        foreach ((string name, IReadOnlyList<string> values) in headers)
        {
            if (SensitiveHeaders.Contains(name))
            {
                writer.WriteString(propertyName: name, value: REDACTED);
            }
            else
            {
                WriteHeaderValues(writer: writer, name: name, values: values);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteHeaderValues(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
    {
        if (values.Count == 1)
        {
            writer.WriteString(propertyName: name, value: values[0]);

            return;
        }

        writer.WriteStartArray(name);

        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }
}
