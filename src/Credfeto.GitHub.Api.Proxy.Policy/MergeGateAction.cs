namespace Credfeto.GitHub.Api.Proxy.Policy;

public enum MergeGateAction
{
    NotGated = 0,
    Block = 1,
    LookUpMergeState = 2,
}
