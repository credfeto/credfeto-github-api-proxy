using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests;

public sealed class ServerStartupTests : TestBase
{
    [Fact]
    public async Task RoutesEveryOtherPathThroughTheProxyAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        await using WebApplication app = builder.AddProxyServices().Build().MapProxyEndpoints();

        RouteEndpoint endpoint = Assert.Single(
            ((IEndpointRouteBuilder)app)
                .DataSources.SelectMany(static dataSource => dataSource.Endpoints)
                .OfType<RouteEndpoint>(),
            static endpoint => StringComparer.Ordinal.Equals(x: endpoint.RoutePattern.RawText, y: "/{**path}")
        );
        RequestDelegate requestDelegate = AssertReallyNotNull(endpoint.RequestDelegate);

        await using MemoryStream body = new();
        DefaultHttpContext context = new()
        {
            RequestServices = app.Services,
            Request = { Method = HttpMethods.Get, Path = "/health" },
            Response = { Body = body },
        };

        await requestDelegate(context);

        Assert.Equal(expected: StatusCodes.Status200OK, actual: context.Response.StatusCode);
        Assert.Equal(expected: """{"status":"ok"}""", actual: Encoding.UTF8.GetString(body.ToArray()));
    }
}
