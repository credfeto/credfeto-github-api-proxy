using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("Blocked={Blocked}, Reason={Reason}")]
public readonly record struct BlockResult(bool Blocked, string? Reason)
{
    public static BlockResult Allowed { get; } = new(Blocked: false, Reason: null);

    public static BlockResult Block(string reason)
    {
        return new(Blocked: true, Reason: reason);
    }
}
