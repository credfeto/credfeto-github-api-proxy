using System;
using System.ComponentModel;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;

[Description("Invalid CACHE_TTL_SECONDS")]
public sealed partial class InvalidCacheTtlException : Exception;
