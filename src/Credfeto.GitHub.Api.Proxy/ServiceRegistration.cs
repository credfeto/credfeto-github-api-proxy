using Credfeto.GitHub.Api.Proxy.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Credfeto.GitHub.Api.Proxy;

public static class ServiceRegistration
{
    public static WebApplicationBuilder AddProxyServices(this WebApplicationBuilder builder)
    {
        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(index: 0, item: AppJsonContext.Default)
        );

        return builder;
    }
}
