using System;
using System.ComponentModel;
using Credfeto.GitHub.Api.Proxy.Policy;

namespace Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;

[Description("Failed to load credentials")]
public sealed partial class CredentialsLoadException : Exception
{
    // The reason the credentials could not be loaded; its value is the process exit code the server stops with.
    public CredentialsError Error { get; init; }
}
