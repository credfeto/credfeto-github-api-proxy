using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding.Exceptions;
using Credfeto.GitHub.Api.Proxy.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace Credfeto.GitHub.Api.Proxy;

public static class ServerRunner
{
    private const int EXIT_SUCCESS = 0;
    private const int EXIT_FAILURE = 1;

    public static async ValueTask<int> RunAsync(
        Func<WebApplication> appFactory,
        TextWriter errorWriter,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await RunUntilShutdownAsync(appFactory: appFactory, cancellationToken: cancellationToken);

            return EXIT_SUCCESS;
        }
        catch (Exception exception)
            when (FindCredentialsLoadFailure(exception) is { Error: not CredentialsError.None } credentialsFailure)
        {
            // Each credentials problem has its own exit code (the CredentialsError value), which the Docker
            // build's startup test checks. The message never contains a token, so one line is enough.
            string message = $"Failed to load credentials: {credentialsFailure.Message}";

            await errorWriter.WriteLineAsync(buffer: message.AsMemory(), cancellationToken: cancellationToken);

            return (int)credentialsFailure.Error;
        }
        catch (Exception exception)
        {
            // ToString() rather than Message so inner exceptions (the usual root cause) and their stack traces survive
            string message = $"Fatal error:{Environment.NewLine}{exception}";

            await errorWriter.WriteLineAsync(buffer: message.AsMemory(), cancellationToken: cancellationToken);

            return EXIT_FAILURE;
        }
    }

    // The host can report a hosted service's failure directly or wrapped (for example in an AggregateException
    // when services start concurrently), so the whole chain of inner exceptions is searched.
    private static CredentialsLoadException? FindCredentialsLoadFailure(Exception exception)
    {
        return exception switch
        {
            CredentialsLoadException credentialsFailure => credentialsFailure,
            AggregateException aggregate => aggregate
                .Flatten()
                .InnerExceptions.Select(FindCredentialsLoadFailure)
                .FirstOrDefault(static failure => failure is not null),
            { InnerException: { } inner } => FindCredentialsLoadFailure(inner),
            _ => null,
        };
    }

    private static async ValueTask RunUntilShutdownAsync(
        Func<WebApplication> appFactory,
        CancellationToken cancellationToken
    )
    {
        await using WebApplication app = appFactory();

        await app.StartAsync(cancellationToken);
        await app.WaitForShutdownAsync(cancellationToken);
    }
}
