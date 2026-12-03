using System;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Credfeto.GitHub.Api.Proxy.Policy;

// With GH_HOST pointing at the proxy, gh treats it as GitHub Enterprise Server and calls GET /meta before some
// subcommands, failing with "malformed version" unless installed_version holds a semantic version. That field
// only exists on GHES, so api.github.com never sends it and the proxy supplies one on the way out.
public static class MetaResponseTransform
{
    // gh only needs a syntactically valid, recent-enough version; raise this if gh stops accepting it.
    private const string SYNTHETIC_INSTALLED_VERSION = "3.30.0";

    private const string INSTALLED_VERSION_PROPERTY = "installed_version";

    private const string META_PATH = "/meta";

    private const string GET_METHOD = "GET";

    private const string META_PATH_WITH_QUERY = META_PATH + "?";

    private static readonly byte[] InstalledVersionValueUtf8 = Encoding.UTF8.GetBytes(
        "\"" + SYNTHETIC_INSTALLED_VERSION + "\""
    );

    private static readonly byte[] InstalledVersionPropertyUtf8 = Encoding.UTF8.GetBytes(
        "\"" + INSTALLED_VERSION_PROPERTY + "\":\"" + SYNTHETIC_INSTALLED_VERSION + "\""
    );

    private static readonly byte[] AdditionalInstalledVersionPropertyUtf8 = Encoding.UTF8.GetBytes(
        ",\"" + INSTALLED_VERSION_PROPERTY + "\":\"" + SYNTHETIC_INSTALLED_VERSION + "\""
    );

    // The original parser imposes no practical nesting limit; this reader never recurses, so none is needed here.
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = int.MaxValue };

    // Matches on the path alone, ignoring any query string, as the original did.
    public static bool AppliesTo(string method, string pathAndQuery)
    {
        return StringComparer.Ordinal.Equals(x: method, y: GET_METHOD)
            && (
                StringComparer.Ordinal.Equals(x: pathAndQuery, y: META_PATH)
                || pathAndQuery.StartsWith(value: META_PATH_WITH_QUERY, comparisonType: StringComparison.Ordinal)
            );
    }

    // The body is spliced rather than re-serialised, so every other byte of the upstream response is preserved.
    public static ReadOnlyMemory<byte> InjectInstalledVersion(ReadOnlyMemory<byte> body)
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
        Utf8JsonReader reader = new(jsonData: json, options: ReaderOptions);

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return null;
        }

        BodyEdit? edit = ReadRootObject(ref reader);

        // Reading past the root object throws if anything but whitespace follows it, so invalid JSON is passed
        // through as is; with only one value allowed, this read can never return another token.
        _ = reader.Read();

        return edit;
    }

    private static BodyEdit? ReadRootObject(ref Utf8JsonReader reader)
    {
        bool hasProperties = false;
        bool hasInstalledVersion = false;

        // Duplicate keys resolve to their last occurrence, so only the last installed_version decides the outcome.
        BodyEdit? replacement = null;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            hasProperties = true;
            bool isInstalledVersion = IsInstalledVersionName(in reader);
            reader.Read();

            int valueStart = (int)reader.TokenStartIndex;
            bool isNonEmptyString = reader.TokenType == JsonTokenType.String && !reader.ValueSpan.IsEmpty;
            reader.Skip();

            if (isInstalledVersion)
            {
                hasInstalledVersion = true;
                replacement = isNonEmptyString
                    ? null
                    : new BodyEdit(
                        Start: valueStart,
                        Length: (int)reader.BytesConsumed - valueStart,
                        Utf8Json: InstalledVersionValueUtf8
                    );
            }
        }

        if (hasInstalledVersion)
        {
            return replacement;
        }

        return new BodyEdit(
            Start: (int)reader.TokenStartIndex,
            Length: 0,
            Utf8Json: hasProperties ? AdditionalInstalledVersionPropertyUtf8 : InstalledVersionPropertyUtf8
        );
    }

    private static bool IsInstalledVersionName(in Utf8JsonReader reader)
    {
        try
        {
            return reader.ValueTextEquals(INSTALLED_VERSION_PROPERTY);
        }
        catch (InvalidOperationException)
        {
            // Thrown when the name holds a lone UTF-16 surrogate escape, which can never match this ASCII name.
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
        byte[] result = new byte[original.Length - change.Length + change.Utf8Json.Length];

        original[..change.Start].CopyTo(result);
        change.Utf8Json.CopyTo(result.AsSpan(change.Start));
        original[(change.Start + change.Length)..].CopyTo(result.AsSpan(change.Start + change.Utf8Json.Length));

        return result;
    }

    [DebuggerDisplay("Start={Start}, Length={Length}")]
    private readonly record struct BodyEdit(int Start, int Length, byte[] Utf8Json);
}
