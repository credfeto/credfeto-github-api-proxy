using System.Diagnostics;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("MutationName={MutationName}, Reason={Reason}")]
internal sealed record GraphQLBlockRule(string MutationName, string Reason);
