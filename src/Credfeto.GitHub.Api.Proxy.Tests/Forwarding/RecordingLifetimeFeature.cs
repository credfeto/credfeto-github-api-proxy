using System.Diagnostics;
using System.Threading;
using Microsoft.AspNetCore.Http.Features;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

[DebuggerDisplay("Aborted={Aborted}")]
internal sealed class RecordingLifetimeFeature : IHttpRequestLifetimeFeature
{
    public bool Aborted { get; private set; }

    public CancellationToken RequestAborted { get; set; }

    public void Abort()
    {
        this.Aborted = true;
    }
}
