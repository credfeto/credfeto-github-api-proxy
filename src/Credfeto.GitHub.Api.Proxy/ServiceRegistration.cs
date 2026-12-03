using System;
using System.Net.Http;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Json;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Credfeto.GitHub.Api.Proxy;

public static class ServiceRegistration
{
    public static WebApplicationBuilder AddProxyServices(this WebApplicationBuilder builder)
    {
        _ = builder.Services.ConfigureHttpJsonOptions(static options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(index: 0, item: AppJsonContext.Default)
        );

        builder.Services.TryAddSingleton(TimeProvider.System);

        _ = builder
            .Services.AddSingleton(ForwardingLimits.Default)
            .AddSingleton(static services =>
                ProxySettings.FromConfiguration(services.GetRequiredService<IConfiguration>())
            )
            .AddSingleton(static services => new InMemoryExpiringCache<ETagEntry>(
                timeToLive: services.GetRequiredService<ProxySettings>().ETagTimeToLive,
                timeProvider: services.GetRequiredService<TimeProvider>()
            ))
            .AddSingleton(static services => new InMemoryExpiringCache<CachedResponse>(
                timeToLive: services.GetRequiredService<ProxySettings>().CacheTimeToLive,
                timeProvider: services.GetRequiredService<TimeProvider>()
            ))
            .AddSingleton(static services => new ResponseCache(
                etagStore: services.GetRequiredService<InMemoryExpiringCache<ETagEntry>>(),
                responseStore: services.GetRequiredService<InMemoryExpiringCache<CachedResponse>>()
            ))
            .AddSingleton<HttpMessageInvoker>(static services =>
                UpstreamClient.Create(services.GetRequiredService<TimeProvider>())
            )
            .AddSingleton<CredentialStore>()
            .AddSingleton<MergeStateLookup>()
            .AddSingleton<GitHubForwarder>()
            .AddSingleton<ProxyRequestHandler>()
            .AddHostedService<ProxyStartupService>()
            .AddHostedService<CacheExpiryService>();

        return builder;
    }
}
