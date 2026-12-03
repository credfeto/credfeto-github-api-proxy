using System.Collections.Generic;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Credfeto.GitHub.Api.Proxy.Policy;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class CredentialStoreTests : TestBase
{
    [Fact]
    public static void StartsEmpty()
    {
        Assert.Empty(new CredentialStore().Credentials);
    }

    [Fact]
    public static void ReplaceSwapsInTheNewList()
    {
        CredentialStore store = new();
        IReadOnlyList<CredentialPair> credentials = [new(ProxyToken: "proxy-token", GitHubPat: "github-pat")];

        store.Replace(credentials);

        Assert.Same(expected: credentials, actual: store.Credentials);
    }
}
