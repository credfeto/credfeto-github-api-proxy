using Credfeto.GitHub.Api.Proxy.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Credfeto.GitHub.Api.Proxy.Endpoints;

public static class PingEndpoints
{
    private static readonly PingResponse Pong = new("pong");

    public static void MapPingEndpoints(this IEndpointRouteBuilder app)
    {
        _ = app.MapGet(pattern: "/ping", handler: static () => Pong)
            .WithName("Ping")
            .Produces<PingResponse>()
            .AllowAnonymous();
    }
}
