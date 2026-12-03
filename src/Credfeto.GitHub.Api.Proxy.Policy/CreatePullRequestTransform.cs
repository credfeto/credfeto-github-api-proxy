using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// With GH_HOST pointing at the proxy, gh cannot match its github.com git remotes to the configured host, so it
// omits headRepositoryId from createPullRequest and GitHub rejects the mutation with "Head repository can't be
// blank". A missing or null headRepositoryId is defaulted to repositoryId: a same-repository PR, not a fork.
public static class CreatePullRequestTransform
{
    private const string MUTATION_KEYWORD = "mutation";

    private const string CREATE_PULL_REQUEST_FIELD = "createPullRequest";

    private const string QUERY_PROPERTY = "query";

    private const string VARIABLES_PROPERTY = "variables";

    private const string INPUT_PROPERTY = "input";

    private const string REPOSITORY_ID_PROPERTY = "repositoryId";

    private const string HEAD_REPOSITORY_ID_PROPERTY = "headRepositoryId";

    private const char BYTE_ORDER_MARK = (char)0xFEFF;

    private const char NEXT_LINE = (char)0x0085;

    private static readonly byte[] HeadRepositoryIdPropertyPrefixUtf8 = Encoding.UTF8.GetBytes(
        ",\"" + HEAD_REPOSITORY_ID_PROPERTY + "\":"
    );

    // The original parser imposes no practical nesting limit; this reader never recurses, so none is needed here.
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = int.MaxValue };

    // The body is spliced rather than re-serialised, so every other byte of the request is preserved.
    public static ReadOnlyMemory<byte> FillHeadRepositoryId(ReadOnlyMemory<byte> body)
    {
        try
        {
            return Splice(body: body, edit: FindEdit(body.Span));
        }
        catch (JsonException)
        {
            return body;
        }
    }

    private static BodyEdit? FindEdit(ReadOnlySpan<byte> json)
    {
        EnsureSingleValue(json);

        if (!IsCreatePullRequestMutation(json))
        {
            return null;
        }

        PropertyValue? variables = ScanObject(json: json, start: 0, name: VARIABLES_PROPERTY).Value;

        if (variables is not { TokenType: JsonTokenType.StartObject } variablesObject)
        {
            return null;
        }

        PropertyValue? input = ScanObject(json: json, start: variablesObject.Start, name: INPUT_PROPERTY).Value;

        return input is { TokenType: JsonTokenType.StartObject } inputObject
            ? FindInputEdit(json: json, inputStart: inputObject.Start)
            : null;
    }

    private static BodyEdit? FindInputEdit(ReadOnlySpan<byte> json, int inputStart)
    {
        ObjectScan headRepositoryId = ScanObject(json: json, start: inputStart, name: HEAD_REPOSITORY_ID_PROPERTY);

        if (headRepositoryId.Value is { TokenType: not JsonTokenType.Null })
        {
            return null;
        }

        PropertyValue? repositoryId = ScanObject(json: json, start: inputStart, name: REPOSITORY_ID_PROPERTY).Value;

        if (repositoryId is not { TokenType: JsonTokenType.String } repositoryIdString)
        {
            return null;
        }

        // Copied as raw JSON so any escapes in the id reach GitHub exactly as the client sent them.
        byte[] repositoryIdJson = json.Slice(start: repositoryIdString.Start, length: repositoryIdString.Length)
            .ToArray();

        return headRepositoryId.Value is { } nullHeadRepositoryId
            ? new BodyEdit(
                Start: nullHeadRepositoryId.Start,
                Length: nullHeadRepositoryId.Length,
                Utf8Json: repositoryIdJson
            )
            : new BodyEdit(
                Start: headRepositoryId.End,
                Length: 0,
                Utf8Json: [.. HeadRepositoryIdPropertyPrefixUtf8, .. repositoryIdJson]
            );
    }

    private static bool IsCreatePullRequestMutation(ReadOnlySpan<byte> json)
    {
        PropertyValue? queryValue = ScanObject(json: json, start: 0, name: QUERY_PROPERTY).Value;

        if (queryValue is not { TokenType: JsonTokenType.String } queryString)
        {
            return false;
        }

        string? query = ReadString(json: json, start: queryString.Start);

        return query is not null
            && TrimJavaScriptWhitespaceStart(query)
                .StartsWith(value: MUTATION_KEYWORD, comparisonType: StringComparison.Ordinal)
            && query.Contains(value: CREATE_PULL_REQUEST_FIELD, comparisonType: StringComparison.Ordinal);
    }

    private static ReadOnlySpan<char> TrimJavaScriptWhitespaceStart(string text)
    {
        int start = 0;

        while (start < text.Length && IsJavaScriptWhitespace(text[start]))
        {
            ++start;
        }

        return text.AsSpan(start);
    }

    // JavaScript's trimStart removes the same characters as char.IsWhiteSpace, except that it also removes the
    // byte order mark and keeps U+0085.
    private static bool IsJavaScriptWhitespace(char character)
    {
        return character == BYTE_ORDER_MARK || character != NEXT_LINE && char.IsWhiteSpace(character);
    }

    private static string? ReadString(ReadOnlySpan<byte> json, int start)
    {
        Utf8JsonReader reader = new(jsonData: json[start..], options: ReaderOptions);
        reader.Read();

        try
        {
            return reader.GetString();
        }
        catch (InvalidOperationException)
        {
            // Thrown when the string holds a lone UTF-16 surrogate escape; such a query is passed through untouched.
            return null;
        }
    }

    // Reading past the single top-level value throws if anything but whitespace follows it, so invalid JSON is
    // passed through as is.
    private static void EnsureSingleValue(ReadOnlySpan<byte> json)
    {
        Utf8JsonReader reader = new(jsonData: json, options: ReaderOptions);
        reader.Read();
        reader.Skip();
        _ = reader.Read();
    }

    // Duplicate keys resolve to their last occurrence, as they do for the JSON parsers either side of the proxy.
    private static ObjectScan ScanObject(ReadOnlySpan<byte> json, int start, string name)
    {
        Utf8JsonReader reader = new(jsonData: json[start..], options: ReaderOptions);

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return new ObjectScan(Value: null, End: start);
        }

        PropertyValue? value = null;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isMatch = IsPropertyName(reader: in reader, name: name);
            reader.Read();

            int valueStart = (int)reader.TokenStartIndex;
            JsonTokenType tokenType = reader.TokenType;
            reader.Skip();

            if (isMatch)
            {
                value = new PropertyValue(
                    Start: start + valueStart,
                    Length: (int)reader.BytesConsumed - valueStart,
                    TokenType: tokenType
                );
            }
        }

        return new ObjectScan(Value: value, End: start + (int)reader.TokenStartIndex);
    }

    private static bool IsPropertyName(in Utf8JsonReader reader, string name)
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

    private static ReadOnlyMemory<byte> Splice(ReadOnlyMemory<byte> body, BodyEdit? edit)
    {
        if (edit is not { } change)
        {
            return body;
        }

        ReadOnlySpan<byte> original = body.Span;

        byte[] result =
        [
            .. original[..change.Start],
            .. change.Utf8Json,
            .. original[(change.Start + change.Length)..],
        ];

        return result;
    }

    [DebuggerDisplay("Start={Start}, Length={Length}, TokenType={TokenType}")]
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct PropertyValue(int Start, int Length, JsonTokenType TokenType);

    [DebuggerDisplay("End={End}")]
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct ObjectScan(PropertyValue? Value, int End);

    [DebuggerDisplay("Start={Start}, Length={Length}")]
    private readonly record struct BodyEdit(int Start, int Length, byte[] Utf8Json);
}
