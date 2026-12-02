using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Endpoints;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

public sealed class PingEndpointsTests : TestBase
{
    [Fact]
    public async Task PingReturnsPongAsync()
    {
        await using WebApplication app = BuildApp();

        app.MapPingEndpoints();

        RouteEndpoint endpoint = Assert.Single(FindEndpoints(app: app, pattern: "/ping"));
        RequestDelegate requestDelegate = AssertReallyNotNull(endpoint.RequestDelegate);

        await using MemoryStream body = new();
        DefaultHttpContext context = new() { RequestServices = app.Services, Response = { Body = body } };
        context.Request.Method = HttpMethods.Get;

        await requestDelegate(context);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"value":"pong"}""", actual: Encoding.UTF8.GetString(body.ToArray()));
    }

    private static WebApplication BuildApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();

        return builder.AddProxyServices().Build();
    }

    private static IReadOnlyList<RouteEndpoint> FindEndpoints(IEndpointRouteBuilder app, string pattern)
    {
        return
        [
            .. app
                .DataSources.SelectMany(static dataSource => dataSource.Endpoints)
                .OfType<RouteEndpoint>()
                .Where(endpoint => StringComparer.Ordinal.Equals(x: endpoint.RoutePattern.RawText, y: pattern)),
        ];
    }
}
