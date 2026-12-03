using System.Net.Http;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class UpstreamClientTests : TestBase
{
    [Fact]
    public void CreatesAnInvoker()
    {
        using HttpMessageInvoker invoker = UpstreamClient.Create();

        Assert.NotNull(invoker);
    }
}
