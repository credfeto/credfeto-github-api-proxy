namespace Credfeto.GitHub.Api.Proxy.Policy;

// Each value is the process exit code the server uses when it cannot start for that reason.
public enum CredentialsError
{
    None = 0,
    NoCredentialsFile = 1,
    FileUnreadable = 2,
    FileInvalidJson = 3,
    EmptyOrInvalid = 4,
    TokenCollision = 5,
}
