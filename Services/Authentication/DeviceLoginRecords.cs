using System.Text.Json.Serialization;

namespace Services.Authentication;

public sealed class DeviceLoginSession
{
    [JsonPropertyName("id")]
    public required string Id
    {
        get; init;
    }

    public required string UserId
    {
        get; init;
    }

    public required string DeviceSecretHash
    {
        get; init;
    }

    public required string TokenHash
    {
        get; init;
    }

    public required DateTimeOffset ExpiresAt
    {
        get; init;
    }

    public DateTimeOffset? ApprovedAt
    {
        get; set;
    }

    [JsonPropertyName("ttl")]
    public int TimeToLiveSeconds
    {
        get; init;
    }

    [JsonIgnore]
    public string? ETag
    {
        get; set;
    }
}

public sealed class LoginToken
{
    [JsonPropertyName("id")]
    public required string Id
    {
        get; init;
    }

    [JsonPropertyName("userId")]
    public required string UserId
    {
        get; init;
    }

    public required DateTimeOffset ExpiresAt
    {
        get; init;
    }

    [JsonPropertyName("ttl")]
    public int TimeToLiveSeconds
    {
        get; init;
    }
}

public sealed class AccountUser
{
    [JsonPropertyName("id")]
    public required string Id
    {
        get; init;
    }

    public required string Email
    {
        get; init;
    }
}
