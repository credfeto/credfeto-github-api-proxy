using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using Credfeto.GitHub.Api.Proxy.Policy;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

public sealed class ServerRunnerTests : TestBase
{
    private const int EXIT_SUCCESS = 0;
    private const int EXIT_FAILURE = 1;

    [Fact]
    public async Task RunReturnsSuccessWhenServerStopsCleanlyAsync()
    {
        await using StringWriter errorWriter = new();

        int exitCode = await ServerRunner.RunAsync(
            appFactory: BuildSelfStoppingApp,
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: EXIT_SUCCESS, actual: exitCode);
        Assert.Empty(errorWriter.ToString());
    }

    [Fact]
    public async Task RunReturnsFailureAndReportsErrorWhenStartupThrowsAsync()
    {
        await using StringWriter errorWriter = new();

        int exitCode = await ServerRunner.RunAsync(
            appFactory: static () =>
                throw new InvalidOperationException(
                    message: "Startup failed for test",
                    innerException: new FormatException("Root cause for test")
                ),
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        string output = errorWriter.ToString();

        Assert.Equal(expected: EXIT_FAILURE, actual: exitCode);
        Assert.StartsWith(
            expectedStartString: "Fatal error:",
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "Startup failed for test",
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "System.FormatException: Root cause for test",
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(CredentialsError.NoCredentialsFile, 1)]
    [InlineData(CredentialsError.FileUnreadable, 2)]
    [InlineData(CredentialsError.FileInvalidJson, 3)]
    [InlineData(CredentialsError.EmptyOrInvalid, 4)]
    [InlineData(CredentialsError.TokenCollision, 5)]
    public async Task RunReturnsTheCredentialsExitCodeWithOneLineAsync(CredentialsError error, int expectedExitCode)
    {
        await using StringWriter errorWriter = new();

        int exitCode = await ServerRunner.RunAsync(
            appFactory: () => throw new CredentialsLoadException("Credentials problem for test") { Error = error },
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expectedExitCode, actual: exitCode);
        Assert.Equal(
            expected: "Failed to load credentials: Credentials problem for test" + Environment.NewLine,
            actual: errorWriter.ToString()
        );
    }

    [Fact]
    public async Task RunFindsACredentialsFailureWrappedInAnAggregateAsync()
    {
        await using StringWriter errorWriter = new();

        int exitCode = await ServerRunner.RunAsync(
            appFactory: static () =>
                throw new AggregateException(
                    new InvalidOperationException("Another service failed for test"),
                    new CredentialsLoadException("Wrapped for test") { Error = CredentialsError.TokenCollision }
                ),
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: (int)CredentialsError.TokenCollision, actual: exitCode);
        Assert.Equal(
            expected: "Failed to load credentials: Wrapped for test" + Environment.NewLine,
            actual: errorWriter.ToString()
        );
    }

    [Fact]
    public async Task RunFindsACredentialsFailureThatIsAnInnerExceptionAsync()
    {
        await using StringWriter errorWriter = new();

        int exitCode = await ServerRunner.RunAsync(
            appFactory: static () =>
                throw new InvalidOperationException(
                    message: "Host failed for test",
                    innerException: new CredentialsLoadException("Inner for test")
                    {
                        Error = CredentialsError.FileInvalidJson,
                    }
                ),
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: (int)CredentialsError.FileInvalidJson, actual: exitCode);
    }

    [Fact]
    public async Task RunTreatsACredentialsFailureWithNoReasonAsAFatalErrorAsync()
    {
        await using StringWriter errorWriter = new();

        int exitCode = await ServerRunner.RunAsync(
            appFactory: static () => throw new CredentialsLoadException("No reason for test"),
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: EXIT_FAILURE, actual: exitCode);
        Assert.StartsWith(
            expectedStartString: "Fatal error:",
            actualString: errorWriter.ToString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RunExitsWithTheUnreadableFileCodeWhenTheRealServerCannotReadItsCredentialsAsync()
    {
        await using StringWriter errorWriter = new();
        string missingFile = Path.Combine(path1: Path.GetTempPath(), path2: Guid.NewGuid().ToString("N") + ".json");

        int exitCode = await ServerRunner.RunAsync(
            appFactory: () =>
                ServerStartup.BuildApp([
                    $"--contentRoot={AppContext.BaseDirectory}",
                    $"--CREDENTIALS_FILE={missingFile}",
                ]),
            errorWriter: errorWriter,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: (int)CredentialsError.FileUnreadable, actual: exitCode);
        Assert.StartsWith(
            expectedStartString: "Failed to load credentials: Failed to read credentials file: ",
            actualString: errorWriter.ToString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    private static WebApplication BuildSelfStoppingApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();

        // Port 0 binds an ephemeral loopback port so the test never collides with a fixed port
        _ = builder.WebHost.UseKestrel(static options => options.Listen(address: IPAddress.Loopback, port: 0));

        WebApplication app = builder.Build();
        _ = app.Lifetime.ApplicationStarted.Register(app.Lifetime.StopApplication);

        return app;
    }
}
