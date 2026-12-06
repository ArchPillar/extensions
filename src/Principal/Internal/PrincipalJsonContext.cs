using System.Text.Json.Serialization;

namespace ArchPillar.Extensions.Principal.Internal;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SerializedPrincipal))]
internal sealed partial class PrincipalJsonContext : JsonSerializerContext
{
}
