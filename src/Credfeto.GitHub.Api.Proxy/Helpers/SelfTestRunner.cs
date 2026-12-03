using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Forwarding;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Credfeto.GitHub.Api.Proxy.Helpers;

public static class SelfTestRunner
{
    private const string SELF_TEST_SWITCH = "--self-test";
    private const int EXIT_SUCCESS = 0;
    private const int EXIT_FAILURE = 1;

    public static bool IsSelfTest(IReadOnlyList<string> args)
    {
        return args.Any(IsSelfTestSwitch);
    }

    // The switch has no value, so it must not reach the command-line configuration provider, which would
    // otherwise take the argument after it as its value
    public static IReadOnlyList<string> ServerArguments(IReadOnlyList<string> args)
    {
        return [.. args.Where(static arg => !IsSelfTestSwitch(arg))];
    }

    public static async ValueTask<int> RunAsync(
        Func<WebApplication> appFactory,
        TextWriter errorWriter,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await VerifyAsync(appFactory);

            return EXIT_SUCCESS;
        }
        catch (Exception exception)
        {
            string message = $"Self-test failed: {Describe(exception)}";

            await errorWriter.WriteLineAsync(buffer: message.AsMemory(), cancellationToken: cancellationToken);

            return EXIT_FAILURE;
        }
    }

    private static bool IsSelfTestSwitch(string arg)
    {
        return StringComparer.Ordinal.Equals(x: arg, y: SELF_TEST_SWITCH);
    }

    // Never starts the app, so no port is bound and no outbound connection is made
    private static async ValueTask VerifyAsync(Func<WebApplication> appFactory)
    {
        await using WebApplication app = appFactory();

        LoadGlobalisation();
        LoadCryptography();

        _ = app.Services.GetRequiredService<IServer>();

        // Resolving the handler activates the whole forwarding graph, which trimming could otherwise break
        _ = app.Services.GetRequiredService<ProxyRequestHandler>();

        IEndpointRouteBuilder routes = app;
        _ = routes.DataSources.SelectMany(static dataSource => dataSource.Endpoints).Count();
    }

    // The image runs in invariant globalisation mode (no ICU), so only the invariant culture is exercised
    private static void LoadGlobalisation()
    {
        _ = CultureInfo.InvariantCulture.CompareInfo.Compare(
            string1: "self-test",
            string2: "SELF-TEST",
            options: CompareOptions.IgnoreCase
        );
    }

    // Hashing goes through the platform crypto library (OpenSSL on Linux), which TLS to GitHub also needs
    private static void LoadCryptography()
    {
        _ = SHA256.HashData("self-test"u8);
    }

    private static string Describe(Exception exception)
    {
        string chain = string.Join(separator: " ---> ", values: Chain(exception).Select(Summarise));

        return string.Join(separator: ' ', chain.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Summarise(Exception exception)
    {
        return $"{exception.GetType().FullName}: {exception.Message}";
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }
}
