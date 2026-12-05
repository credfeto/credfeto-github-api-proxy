using System.Collections.Generic;
using Credfeto.GitHub.Api.Proxy.Endpoints;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Credfeto.GitHub.Api.Proxy;

public static class ServerStartup
{
    public static WebApplication BuildApp(IReadOnlyList<string> args)
    {
        string[] commandLine = [.. args];
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(commandLine);

        builder.Configuration.Sources.Clear();
        _ = builder
            .Configuration.SetBasePath(builder.Environment.ContentRootPath)
            .AddJsonFile(path: "appsettings.json", optional: false, reloadOnChange: false)
            .AddJsonFile(path: "appsettings-local.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables()
            .AddCommandLine(commandLine);

        ConfigureLogging(builder);

        _ = builder.WebHost.ConfigureKestrel(builder.Configuration);

        _ = builder.AddProxyServices();

        return builder.Build().MapProxyEndpoints();
    }

    public static WebApplication MapProxyEndpoints(this WebApplication app)
    {
        app.MapPingEndpoints();

        // The catch-all also matches "/", which gh's token scope check requests on every auth login and status.
        _ = app.Map(pattern: "/{**path}", requestDelegate: static context =>
            context.RequestServices.GetRequiredService<ProxyRequestHandler>().HandleAsync(context)
        );

        return app;
    }

    private static void ConfigureLogging(WebApplicationBuilder builder)
    {
        _ = builder
            .Logging.ClearProviders()
            .AddSerilog(logger: LoggingConfig.CreateConfiguration().CreateLogger(), dispose: true);
    }
}
