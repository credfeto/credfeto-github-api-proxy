using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using Credfeto.GitHub.Api.Proxy.Json;
using Credfeto.GitHub.Api.Proxy.Models;
using Microsoft.AspNetCore.Http;

namespace Credfeto.GitHub.Api.Proxy.Forwarding;

internal static class JsonResponseWriter
{
    public static Task WriteAsync<T>(HttpContext context, int statusCode, T value, JsonTypeInfo<T> jsonTypeInfo)
    {
        context.Response.StatusCode = statusCode;

        return context.Response.WriteAsJsonAsync(
            value: value,
            jsonTypeInfo: jsonTypeInfo,
            cancellationToken: context.RequestAborted
        );
    }

    public static Task WriteMessageAsync(HttpContext context, int statusCode, MessageResponse message)
    {
        return WriteAsync(
            context: context,
            statusCode: statusCode,
            value: message,
            jsonTypeInfo: AppJsonContext.Default.MessageResponse
        );
    }
}
