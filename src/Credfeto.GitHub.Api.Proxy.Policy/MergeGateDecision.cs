using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("Action={Action}, Reason={Reason}")]
public readonly record struct MergeGateDecision(MergeGateAction Action, string? Reason, string? LookupRequestBody)
{
    public static MergeGateDecision NotGated { get; } =
        new(Action: MergeGateAction.NotGated, Reason: null, LookupRequestBody: null);

    public static MergeGateDecision Block(string reason)
    {
        return new(Action: MergeGateAction.Block, Reason: reason, LookupRequestBody: null);
    }

    public static MergeGateDecision LookUp(string lookupRequestBody)
    {
        return new(Action: MergeGateAction.LookUpMergeState, Reason: null, LookupRequestBody: lookupRequestBody);
    }
}
