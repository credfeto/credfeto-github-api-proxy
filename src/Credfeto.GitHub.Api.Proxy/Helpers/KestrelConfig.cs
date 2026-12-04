using System.Globalization;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Helpers.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;

namespace Credfeto.GitHub.Api.Proxy.Helpers;

public static class KestrelConfig
{
    public const int DEFAULT_PORT = 3000;

    private const string PORT_SETTING = "PORT";
    private const int MIN_PORT = 1;
    private const int MAX_PORT = 65535;

    public static IWebHostBuilder ConfigureKestrel(this IWebHostBuilder webHostBuilder, IConfiguration configuration)
    {
        int port = GetPort(configuration);

        return webHostBuilder.UseKestrel(options => ConfigureKestrelOptions(options: options, port: port));
    }

    // Same PORT setting and default as the Node server it replaces, so existing compose files keep working
    public static int GetPort(IConfiguration configuration)
    {
        string? value = configuration[PORT_SETTING];

        if (string.IsNullOrWhiteSpace(value))
        {
            return DEFAULT_PORT;
        }

        if (
            int.TryParse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int port)
            && port is >= MIN_PORT and <= MAX_PORT
        )
        {
            return port;
        }

        throw new InvalidPortException(
            $"{PORT_SETTING} must be a whole number between {MIN_PORT} and {MAX_PORT}, but was '{value}'"
        );
    }

    private static void ConfigureKestrelOptions(KestrelServerOptions options, int port)
    {
        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = ForwardingLimits.MAX_REQUEST_BODY_BYTES;

        // Other containers reach the proxy through the published port, so it listens on every interface
        options.ListenAnyIP(port: port, configure: ConfigureHttpEndpoint);
    }

    private static void ConfigureHttpEndpoint(ListenOptions listenOptions)
    {
        listenOptions.Protocols = HttpProtocols.Http1;
    }
}
