using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

public sealed class CredentialsLoaderTests : LoggingFolderCleanupTestBase
{
    private const string SOURCE = "/app/credentials.json";

    private const string EXAMPLE_FILE_NAME = "credentials.example.json";

    public CredentialsLoaderTests(ITestOutputHelper output)
        : base(output) { }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task LoadFailsWhenNoCredentialsFileIsGivenAsync(string? credentialsFile)
    {
        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: credentialsFile,
            cancellationToken: this.CancellationToken()
        );

        AssertFailure(result: result, expected: CredentialsError.NoCredentialsFile);
    }

    [Fact]
    public async Task LoadFailsWhenTheFileDoesNotExistAsync()
    {
        string credentialsFile = Path.Combine(path1: this.TempFolder, path2: "missing.json");

        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: credentialsFile,
            cancellationToken: this.CancellationToken()
        );

        AssertFailure(result: result, expected: CredentialsError.FileUnreadable);
        Assert.Contains(
            expectedSubstring: credentialsFile,
            actualString: result.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task LoadFailsWhenThePathIsNotAReadableFileAsync()
    {
        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: this.TempFolder,
            cancellationToken: this.CancellationToken()
        );

        AssertFailure(result: result, expected: CredentialsError.FileUnreadable);
        Assert.Contains(
            expectedSubstring: this.TempFolder,
            actualString: result.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task LoadFailsWhenThePathContainsANullCharacterAsync()
    {
        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: "credentials\0.json",
            cancellationToken: this.CancellationToken()
        );

        AssertFailure(result: result, expected: CredentialsError.FileUnreadable);
    }

    [Fact]
    public async Task LoadReturnsTheCredentialsInAValidFileAsync()
    {
        string credentialsFile = Path.Combine(path1: this.TempFolder, path2: "credentials.json");
        await File.WriteAllTextAsync(
            path: credentialsFile,
            contents: """[{"proxyToken":"fake-token-abc","githubPat":"ghp_realtoken123"}]""",
            cancellationToken: this.CancellationToken()
        );

        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: credentialsFile,
            cancellationToken: this.CancellationToken()
        );

        AssertCredentials(expected: [new(ProxyToken: "fake-token-abc", GitHubPat: "ghp_realtoken123")], result: result);
    }

    [Fact]
    public async Task TheExampleCredentialsFileIsValidAsync()
    {
        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: FindExampleCredentialsFile(),
            cancellationToken: this.CancellationToken()
        );

        Assert.True(condition: result.Succeeded, userMessage: result.Message);
    }

    [Fact]
    public void ParseFailsWhenTheContentIsNotJson()
    {
        CredentialsLoadResult result = CredentialsLoader.Parse(json: "not-valid-json{{{", source: SOURCE);

        AssertFailure(result: result, expected: CredentialsError.FileInvalidJson);
        Assert.Contains(
            expectedSubstring: SOURCE,
            actualString: result.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "not-valid-json",
            actualString: result.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"proxyToken":"a","githubPat":"b"}""")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("""[{"githubPat":"ghp_real"}]""")]
    [InlineData("""[{"proxyToken":"fake-token"}]""")]
    [InlineData("""[{"proxyToken":"","githubPat":"ghp_real"}]""")]
    [InlineData("""[{"proxyToken":"fake-token","githubPat":""}]""")]
    [InlineData("""[{"proxyToken":42,"githubPat":"ghp_real"}]""")]
    [InlineData("""[{"proxyToken":"fake-token","githubPat":null}]""")]
    [InlineData("[null]")]
    [InlineData("[[]]")]
    [InlineData("""["fake-token"]""")]
    [InlineData("""[{"proxyToken":"fake-token","githubPat":"ghp_real"},{"proxyToken":"other-token"}]""")]
    public static void ParseFailsWhenTheContentIsNotANonEmptyArrayOfPairs(string json)
    {
        CredentialsLoadResult result = CredentialsLoader.Parse(json: json, source: SOURCE);

        AssertFailure(result: result, expected: CredentialsError.EmptyOrInvalid);
    }

    [Theory]
    [InlineData("""[{"proxyToken":"same-token","githubPat":"same-token"}]""", "same-token")]
    [InlineData(
        """[{"proxyToken":"ghp_realB","githubPat":"ghp_realA"},{"proxyToken":"fake-tokenB","githubPat":"ghp_realB"}]""",
        "ghp_realB"
    )]
    public static void ParseFailsWhenAProxyTokenMatchesAGitHubPat(string json, string collidingToken)
    {
        CredentialsLoadResult result = CredentialsLoader.Parse(json: json, source: SOURCE);

        AssertFailure(result: result, expected: CredentialsError.TokenCollision);
        Assert.DoesNotContain(
            expectedSubstring: collidingToken,
            actualString: result.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void ParseReturnsASinglePair()
    {
        CredentialsLoadResult result = CredentialsLoader.Parse(
            json: """[{"proxyToken":"fake-token-abc","githubPat":"ghp_realtoken123"}]""",
            source: SOURCE
        );

        AssertCredentials(expected: [new(ProxyToken: "fake-token-abc", GitHubPat: "ghp_realtoken123")], result: result);
    }

    [Fact]
    public void ParseReturnsEveryPairInOrder()
    {
        CredentialsLoadResult result = CredentialsLoader.Parse(
            json: """
            [
              { "proxyToken": "fake-token-1", "githubPat": "ghp_real1" },
              { "proxyToken": "fake-token-2", "githubPat": "ghp_real2" }
            ]
            """,
            source: SOURCE
        );

        AssertCredentials(
            expected:
            [
                new(ProxyToken: "fake-token-1", GitHubPat: "ghp_real1"),
                new(ProxyToken: "fake-token-2", GitHubPat: "ghp_real2"),
            ],
            result: result
        );
    }

    private static void AssertFailure(in CredentialsLoadResult result, CredentialsError expected)
    {
        Assert.False(condition: result.Succeeded, userMessage: "Should fail");
        Assert.Equal(expected: expected, actual: result.Error);
        Assert.Empty(result.Credentials);
        Assert.False(condition: string.IsNullOrWhiteSpace(result.Message), userMessage: "Should give a message");
    }

    private static void AssertCredentials(IReadOnlyList<CredentialPair> expected, in CredentialsLoadResult result)
    {
        Assert.True(condition: result.Succeeded, userMessage: result.Message);
        Assert.Equal(expected: CredentialsError.None, actual: result.Error);
        Assert.Null(result.Message);
        Assert.Equal(expected: expected, actual: result.Credentials);
    }

    private static string FindExampleCredentialsFile()
    {
        for (
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
        {
            string candidate = Path.Combine(path1: directory.FullName, path2: EXAMPLE_FILE_NAME);

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            message: "Could not find the example credentials file",
            fileName: EXAMPLE_FILE_NAME
        );
    }
}
