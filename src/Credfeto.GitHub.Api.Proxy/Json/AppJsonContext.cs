using System.Text.Json.Serialization;
using Credfeto.GitHub.Api.Proxy.Models;

namespace Credfeto.GitHub.Api.Proxy.Json;

[JsonSerializable(typeof(PingResponse))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
public sealed partial class AppJsonContext : JsonSerializerContext;
