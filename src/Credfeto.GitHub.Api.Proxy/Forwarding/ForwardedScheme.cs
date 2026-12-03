using System;
using System.Net;
using System.Net.Sockets;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

// TLS is normally terminated by a reverse proxy in front of this server, so the socket is always plain http.
// Without a configured scheme, X-Forwarded-Proto is honoured only from loopback, link-local and unique-local
// hops (as Express's "trust proxy" did), so an arbitrary client cannot choose the scheme URLs are rewritten to.
public static class ForwardedScheme
{
    private const char VALUE_SEPARATOR = ',';

    public static string Resolve(string? publicScheme, IPAddress? remoteAddress, string? forwardedProto)
    {
        if (publicScheme is not null)
        {
            return publicScheme;
        }

        return
            remoteAddress is not null
            && IsTrustedHop(remoteAddress)
            && StringComparer.Ordinal.Equals(x: FirstValue(forwardedProto), y: ProxySettings.HTTPS_SCHEME)
            ? ProxySettings.HTTPS_SCHEME
            : ProxySettings.HTTP_SCHEME;
    }

    public static bool IsTrustedHop(IPAddress address)
    {
        IPAddress candidate = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        return candidate.AddressFamily == AddressFamily.InterNetwork
            ? IsTrustedIPv4(candidate.GetAddressBytes())
            : IsTrustedIPv6(candidate);
    }

    private static bool IsTrustedIPv4(byte[] bytes)
    {
        return bytes[0] switch
        {
            // 127.0.0.0/8 loopback and 10.0.0.0/8 unique-local
            127 or 10 => true,

            // 169.254.0.0/16 link-local
            169 => bytes[1] == 254,

            // 172.16.0.0/12 unique-local
            172 => (bytes[1] & 0xF0) == 16,

            // 192.168.0.0/16 unique-local
            192 => bytes[1] == 168,
            _ => false,
        };
    }

    private static bool IsTrustedIPv6(IPAddress address)
    {
        return IPAddress.IPv6Loopback.Equals(address) || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
    }

    private static string? FirstValue(string? header)
    {
        if (header is null)
        {
            return null;
        }

        int separator = header.IndexOf(VALUE_SEPARATOR, StringComparison.Ordinal);

        return (separator < 0 ? header : header[..separator]).Trim();
    }
}
