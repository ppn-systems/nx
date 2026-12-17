using System.Text.Json.Serialization;

namespace Nx.Contracts.Common.Discovery;

/// <summary>
/// AOT-safe source-generated JSON serializer context for <see cref="ServerDiscoveryDocument"/>.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ServerDiscoveryDocument))]
public sealed partial class ServerDiscoveryJsonContext : JsonSerializerContext
{
}
