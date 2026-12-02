using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

[DebuggerDisplay("Methods={Methods}, Pattern={Pattern}, Reason={Reason}")]
internal sealed record RestBlockRule(IReadOnlyList<string> Methods, Regex Pattern, string Reason)
{
    public bool Matches(string method, string pathAndQuery)
    {
        return this.Methods.Contains(value: method, comparer: StringComparer.OrdinalIgnoreCase)
            && this.Pattern.IsMatch(pathAndQuery);
    }
}
