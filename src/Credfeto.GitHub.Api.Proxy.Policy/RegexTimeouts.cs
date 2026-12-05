namespace Credfeto.GitHub.Api.Proxy.Policy;

// Every policy regex shares one match timeout, so a crafted input can never stall a request for longer.
public static class RegexTimeouts
{
    public const int MATCH_TIMEOUT_MILLISECONDS = 1000;
}
