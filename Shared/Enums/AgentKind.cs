using System.Text.Json.Serialization;

namespace Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<AgentKind>))]
public enum AgentKind
{
    [JsonStringEnumMemberName("custom")]
    Custom = 0,

    [JsonStringEnumMemberName("cosmos")]
    Cosmos = 1,

    [JsonStringEnumMemberName("blob-storage")]
    BlobStorage = 2
}
