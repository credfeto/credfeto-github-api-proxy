using System.Collections.Generic;
using System.Linq;
using FunFair.Test.Infrastructure.Mocks;

namespace Credfeto.GitHub.Api.Proxy.Tests.Forwarding;

internal static class CapturingLoggerExtensions
{
    public static IReadOnlyList<int> EventIds<T>(this CapturingLogger<T> logger)
    {
        return [.. logger.Entries.Select(static entry => entry.EventId.Id)];
    }
}
