using System;
using System.ComponentModel;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;

[Description("Failed to load credentials")]
public sealed partial class CredentialsLoadException : Exception;
