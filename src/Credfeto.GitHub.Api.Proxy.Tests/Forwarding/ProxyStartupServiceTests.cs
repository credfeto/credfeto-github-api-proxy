using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using Credfeto.GitHub.Api.Proxy.Policy;
using FunFair.Test.Common;
using FunFair.Test.Infrastructure.Mocks;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class ProxyStartupServiceTests : TestBase
{
    private const int EVENT_TRUSTING_FORWARDED_PROTO = 3;
    private const int EVENT_USING_PUBLIC_SCHEME = 4;
    private const int EVENT_CREDENTIALS_LOADED = 5;

    private readonly CredentialStore _credentialStore = new();
    private readonly CapturingLogger<ProxyStartupService> _logger = new();

    [Fact]
    public async Task LoadsTheCredentialsAndTrustsForwardedProtoWithoutAPublicSchemeAsync()
    {
        string credentialsFile = await this.WriteCredentialsFileAsync(
            """[{"proxyToken":"proxy-token","githubPat":"github-pat"}]"""
        );

        try
        {
            ProxyStartupService service = this.CreateService(credentialsFile: credentialsFile, publicScheme: null);

            await service.StartAsync(this.CancellationToken());

            CredentialPair credential = Assert.Single(this._credentialStore.Credentials);
            Assert.Equal(expected: "proxy-token", actual: credential.ProxyToken);
            Assert.Equal(expected: "github-pat", actual: credential.GitHubPat);
            Assert.Equal(
                expected: [EVENT_TRUSTING_FORWARDED_PROTO, EVENT_CREDENTIALS_LOADED],
                actual: this._logger.EventIds()
            );
            Assert.DoesNotContain(
                expectedSubstring: "github-pat",
                actualString: string.Join(
                    separator: '\n',
                    values: this._logger.Entries.Select(static entry => entry.Message)
                ),
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            File.Delete(credentialsFile);
        }
    }

    [Fact]
    public async Task LogsTheConfiguredPublicSchemeAsync()
    {
        string credentialsFile = await this.WriteCredentialsFileAsync(
            """[{"proxyToken":"proxy-token","githubPat":"github-pat"}]"""
        );

        try
        {
            ProxyStartupService service = this.CreateService(
                credentialsFile: credentialsFile,
                publicScheme: Uri.UriSchemeHttps
            );

            await service.StartAsync(this.CancellationToken());

            Assert.Equal(
                expected: [EVENT_USING_PUBLIC_SCHEME, EVENT_CREDENTIALS_LOADED],
                actual: this._logger.EventIds()
            );
        }
        finally
        {
            File.Delete(credentialsFile);
        }
    }

    [Fact]
    public async Task StopsTheServerWhenNoCredentialsFileIsConfiguredAsync()
    {
        ProxyStartupService service = this.CreateService(credentialsFile: null, publicScheme: null);

        CredentialsLoadException exception = await Assert.ThrowsAsync<CredentialsLoadException>(() =>
            service.StartAsync(this.CancellationToken())
        );

        Assert.Equal(expected: "CREDENTIALS_FILE environment variable is required", actual: exception.Message);
        Assert.Equal(expected: CredentialsError.NoCredentialsFile, actual: exception.Error);
        Assert.Empty(this._credentialStore.Credentials);
    }

    [Fact]
    public async Task StopsTheServerWhenTheCredentialsFileIsInvalidAsync()
    {
        string credentialsFile = await this.WriteCredentialsFileAsync("[]");

        try
        {
            ProxyStartupService service = this.CreateService(credentialsFile: credentialsFile, publicScheme: null);

            CredentialsLoadException exception = await Assert.ThrowsAsync<CredentialsLoadException>(() =>
                service.StartAsync(this.CancellationToken())
            );

            Assert.Equal(expected: CredentialsError.EmptyOrInvalid, actual: exception.Error);
            Assert.Empty(this._credentialStore.Credentials);
        }
        finally
        {
            File.Delete(credentialsFile);
        }
    }

    [Fact]
    public async Task StopDoesNothingAsync()
    {
        ProxyStartupService service = this.CreateService(credentialsFile: null, publicScheme: null);

        await service.StopAsync(this.CancellationToken());

        Assert.Empty(this._logger.Entries);
    }

    private ProxyStartupService CreateService(string? credentialsFile, string? publicScheme)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(key: "CREDENTIALS_FILE", value: credentialsFile)])
            .Build();

        return new(
            configuration: configuration,
            settings: new(PublicScheme: publicScheme, CacheTimeToLive: TimeSpan.FromSeconds(60)),
            credentialStore: this._credentialStore,
            logger: this._logger
        );
    }

    private async Task<string> WriteCredentialsFileAsync(string content)
    {
        string path = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "credentials-" + Guid.NewGuid().ToString("N") + ".json"
        );
        await File.WriteAllTextAsync(path: path, contents: content, cancellationToken: this.CancellationToken());

        return path;
    }
}
