using System.Net;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

public sealed class ForwardedSchemeTests : TestBase
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("169.254.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")]
    public static void TrustsLocalHops(string address)
    {
        Assert.True(condition: ForwardedScheme.IsTrustedHop(IPAddress.Parse(address)), userMessage: address);
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("169.253.1.1")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("2001:db8::1")]
    [InlineData("::ffff:8.8.8.8")]
    public static void DoesNotTrustPublicHops(string address)
    {
        Assert.False(condition: ForwardedScheme.IsTrustedHop(IPAddress.Parse(address)), userMessage: address);
    }

    [Fact]
    public static void ConfiguredSchemeWins()
    {
        Assert.Equal(
            expected: ProxySettings.HTTP_SCHEME,
            actual: ForwardedScheme.Resolve(
                publicScheme: ProxySettings.HTTP_SCHEME,
                remoteAddress: IPAddress.Loopback,
                forwardedProto: ProxySettings.HTTPS_SCHEME
            )
        );
    }

    [Theory]
    [InlineData("https", "https")]
    [InlineData(" https , http", "https")]
    [InlineData("http", "http")]
    [InlineData("HTTPS", "http")]
    [InlineData(null, "http")]
    public static void HonoursForwardedProtoFromATrustedHop(string? forwardedProto, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: ForwardedScheme.Resolve(
                publicScheme: null,
                remoteAddress: IPAddress.Loopback,
                forwardedProto: forwardedProto
            )
        );
    }

    [Fact]
    public static void IgnoresForwardedProtoFromAnUntrustedHop()
    {
        Assert.Equal(
            expected: ProxySettings.HTTP_SCHEME,
            actual: ForwardedScheme.Resolve(
                publicScheme: null,
                remoteAddress: IPAddress.Parse("8.8.8.8"),
                forwardedProto: ProxySettings.HTTPS_SCHEME
            )
        );
    }

    [Fact]
    public static void IgnoresForwardedProtoWithoutARemoteAddress()
    {
        Assert.Equal(
            expected: ProxySettings.HTTP_SCHEME,
            actual: ForwardedScheme.Resolve(
                publicScheme: null,
                remoteAddress: null,
                forwardedProto: ProxySettings.HTTPS_SCHEME
            )
        );
    }
}
