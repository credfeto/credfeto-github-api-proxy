using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using Credfeto.GitHub.Api.Proxy.Forwarding.LoggingExtensions;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// Runs before Kestrel starts listening, so a bad setting or credentials file stops the server instead of
// leaving it running with every request rejected.
public sealed class ProxyStartupService : IHostedService
{
    private const string CREDENTIALS_FILE_SETTING = "CREDENTIALS_FILE";

    private readonly IConfiguration _configuration;
    private readonly CredentialStore _credentialStore;
    private readonly ILogger<ProxyStartupService> _logger;
    private readonly ProxySettings _settings;

    public ProxyStartupService(
        IConfiguration configuration,
        ProxySettings settings,
        CredentialStore credentialStore,
        ILogger<ProxyStartupService> logger
    )
    {
        this._configuration = configuration;
        this._settings = settings;
        this._credentialStore = credentialStore;
        this._logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (this._settings.PublicScheme is null)
        {
            this._logger.TrustingForwardedProto();
        }
        else
        {
            this._logger.UsingPublicScheme(this._settings.PublicScheme);
        }

        CredentialsLoadResult result = await CredentialsLoader.LoadAsync(
            credentialsFile: this._configuration[CREDENTIALS_FILE_SETTING],
            cancellationToken: cancellationToken
        );

        if (!result.Succeeded)
        {
            throw new CredentialsLoadException(result.Message) { Error = result.Error };
        }

        this._credentialStore.Replace(result.Credentials);
        this._logger.CredentialsLoaded(result.Credentials.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
