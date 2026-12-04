using System.Text.Json;
using System.Text.Json.Nodes;

namespace Credfeto.GitHub.Api.Proxy.Policy.Tests;

internal static class GraphQLRequests
{
    public static GraphQLRequest FromQuery(string query)
    {
        return FromQuery(query: query, operationName: null);
    }

    public static GraphQLRequest FromQuery(string query, string? operationName)
    {
        JsonObject body = new() { ["query"] = query };

        if (operationName is not null)
        {
            body["operationName"] = operationName;
        }

        return FromJson(body.ToJsonString());
    }

    public static GraphQLRequest FromQuery(string query, JsonObject variables)
    {
        JsonObject body = new() { ["query"] = query, ["variables"] = variables };

        return FromJson(body.ToJsonString());
    }

    public static GraphQLRequest FromJson(string json)
    {
        return GraphQLRequest.Parse(JsonElement.Parse(json));
    }
}
