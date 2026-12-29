using System.Text.Json.Serialization;

namespace Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<DeviceLoginStatus>))]
public enum DeviceLoginStatus
{
    [JsonStringEnumMemberName("pending")]
    Pending,

    [JsonStringEnumMemberName("approved")]
    Approved,

    [JsonStringEnumMemberName("expired")]
    Expired,

    [JsonStringEnumMemberName("invalid")]
    Invalid
}
